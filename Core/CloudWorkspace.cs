using static Assistant.WorkspaceStore;
using CloudIndex = Assistant.WorkspaceStore.Index;

namespace Assistant;

public sealed record SyncReport(int Downloaded, int Uploaded);

// One writer per device directory. Folder files are published before workspace.json.
// The cache contains metadata and revision IDs only, never titles of tasks or note bodies.
public sealed class CloudWorkspace
{
    sealed record Cached(string Tag, Guid[] Revisions, Reference[]? Folders);
    sealed record DeviceData(CloudIndex Index, Dictionary<Guid, Notes> Groups);
    readonly string? cachePath;
    readonly Dictionary<string, Cached> cache;
    readonly SemaphoreSlim gate = new(1, 1);

    public CloudWorkspace(string? localFolder = null)
    {
        if (localFolder != null) cachePath = Path.Combine(localFolder, "sync-state.json");
        cache = [];
        if (cachePath == null || !File.Exists(cachePath)) return;
        try
        {
            var records = WorkspaceJson.Read<Dictionary<string, Cached>>(File.ReadAllBytes(cachePath));
            if (records.Values.All(x => x?.Revisions != null && !string.IsNullOrEmpty(x.Tag))) cache = records;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException) { }
    }

    void SaveCache()
    {
        if (cachePath == null) return;
        try
        {
            File.WriteAllBytes(cachePath + ".tmp", WorkspaceJson.EncodeLocal(cache));
            File.Move(cachePath + ".tmp", cachePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public async Task<SyncReport> Synchronize(ISyncDisk disk, Notebook book, Func<bool> flush,
        Action refresh, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var exchange = new Exchange(disk, book.Current, cache, ct);
            await exchange.Read();
            ct.ThrowIfCancellationRequested();
            if (!flush()) throw new IOException();
            var merged = book.PreviewMerge(exchange.Incoming);
            await exchange.Publish(merged);
            ct.ThrowIfCancellationRequested();
            if (!flush()) throw new IOException();
            if (book.Merge(exchange.Incoming)) refresh();
            if (exchange.CacheChanged) SaveCache();
            return new(exchange.Downloaded, exchange.Uploaded);
        }
        finally { gate.Release(); }
    }

    sealed class Exchange(ISyncDisk disk, Snapshot local, Dictionary<string, Cached> cache, CancellationToken ct)
    {
        readonly Dictionary<Guid, Entry> known = local.Entries.ToDictionary(e => e.Revision);
        readonly HashSet<Guid> superseded = local.Entries.SelectMany(x => x.Parents).ToHashSet();
        readonly string mine = local.Device.ToString("N");
        DeviceData? previous;
        bool haveDirectory, haveNotes;
        public List<Entry> Incoming { get; } = [];
        public int Downloaded { get; private set; }
        public int Uploaded { get; private set; }
        public bool CacheChanged { get; private set; }

        async Task<byte[]> Get(string path)
        {
            Downloaded++;
            return await disk.Download(path, ct);
        }

        async Task Put(string path, object value)
        {
            await disk.Upload(path, WorkspaceJson.EncodeLocal(value), ct);
            Uploaded++;
        }

        static Guid[] Revisions(Entry[] entries) => entries.Select(x => x.Revision).ToArray();
        static bool Same(Entry[] a, Entry[] b) => a.Length == b.Length &&
            a.Select(x => x.Revision).SequenceEqual(b.Select(x => x.Revision));

        void Remember(string path, string? tag, Entry[] entries, Reference[]? folders = null)
        {
            if (string.IsNullOrEmpty(tag)) return;
            if (cache.TryGetValue(path, out var saved) && saved.Tag == tag &&
                (saved.Folders ?? []).SequenceEqual(folders ?? [])) return;
            var ids = Revisions(entries);
            cache[path] = new(tag, ids, folders);
            CacheChanged = true;
        }

        Entry[]? Recall(string path, string? tag)
        {
            if (string.IsNullOrEmpty(tag) || !cache.TryGetValue(path, out var saved) || saved.Tag != tag) return null;
            // Another device may stay offline for months. Its superseded revisions cannot affect
            // the merge. Our own files must be reconstructed in full for rollback copies.
            var own = path.StartsWith(mine + "/", StringComparison.Ordinal);
            if (saved.Revisions.Any(id => !known.ContainsKey(id) && (own || !superseded.Contains(id)))) return null;
            return saved.Revisions.Where(known.ContainsKey).Select(id => known[id]).ToArray();
        }

        static string NotePath(string root, Reference part) => root + "/notes/" + FileName(part.FolderId, part.Name);
        static RemoteItem? FileItem(IReadOnlyList<RemoteItem> files, string name) =>
            files.SingleOrDefault(x => !x.Directory && x.Name == name);

        public async Task Read()
        {
            var root = await disk.List("", ct);
            if (root == null)
            {
                await disk.CreateFolder("", ct);
                root = await disk.List("", ct) ?? throw new InvalidDataException("Папка на Диске не найдена.");
            }

            var migrated = new HashSet<Guid>();
            foreach (var dir in root.Where(x => x.Directory))
            {
                if (!Guid.TryParseExact(dir.Name, "N", out var id) || id == Guid.Empty || dir.Name != id.ToString("N")) continue;
                var files = await disk.List(dir.Name, ct) ?? throw new InvalidDataException("Каталог устройства недоступен.");
                if (id == local.Device)
                {
                    haveDirectory = true;
                    haveNotes = files.Any(x => x.Directory && x.Name == "notes");
                }
                // A failed first upload may leave an uncommitted notes directory.
                if (FileItem(files, "workspace.json") is not { } indexFile) continue;
                var device = await ReadDevice(dir.Name, id, indexFile);
                migrated.Add(id);
                Incoming.AddRange(device.Index.Entries);
                foreach (var group in device.Groups.Values) Incoming.AddRange(group.Entries);
                if (id == local.Device) previous = device;
            }

            foreach (var file in root.Where(x => !x.Directory))
            {
                if (file.Name.Length != 37 || !file.Name.EndsWith(".json", StringComparison.Ordinal) ||
                    !Guid.TryParseExact(file.Name[..32], "N", out var id) || migrated.Contains(id)) continue;
                var cached = Recall(file.Name, file.Tag);
                if (cached == null)
                {
                    var legacy = Snapshot.Read(await Get(file.Name));
                    if (legacy.Device != id) throw new InvalidDataException("Файл устройства повреждён.");
                    cached = legacy.Entries;
                    Remember(file.Name, file.Tag, cached);
                }
                Incoming.AddRange(cached);
            }
        }

        async Task<DeviceData> ReadDevice(string dir, Guid id, RemoteItem file)
        {
            var path = dir + "/workspace.json";
            var index = Recall(path, file.Tag) is { } entries && cache[path].Folders is { } parts
                ? new CloudIndex(2, id, entries, parts) : WorkspaceJson.Read<CloudIndex>(await Get(path));
            ValidateIndex(index, id);
            var groups = new Dictionary<Guid, Notes>();
            var notes = index.NoteFiles!.Length == 0 ? [] : await disk.List(dir + "/notes", ct)
                ?? throw new InvalidDataException("В облаке отсутствует папка notes.");
            foreach (var part in index.NoteFiles)
            {
                var name = FileName(part.FolderId, part.Name);
                var notePath = NotePath(dir, part);
                Notes? group = null;
                foreach (var suffix in new[] { "", ".bak" })
                {
                    var item = FileItem(notes, name + suffix);
                    if (item == null) continue;
                    var key = notePath + suffix;
                    var candidate = Recall(key, item.Tag) is { } saved && cache[key].Folders is [var reference] && reference == part
                        ? new Notes(part.Generation, part.FolderId, part.Name, saved)
                        : WorkspaceJson.Read<Notes>(await Get(key));
                    if (!Matches(candidate, part)) continue;
                    new Snapshot(1, id, candidate.Entries).Validate();
                    Remember(key, item.Tag, candidate.Entries, [part]);
                    group = candidate;
                    break;
                }
                groups.Add(part.FolderId ?? Guid.Empty, group ??
                    throw new InvalidDataException($"Не найдена версия папки «{part.Name}» из индекса Диска."));
            }
            Remember(path, file.Tag, index.Entries, index.NoteFiles);
            return new(index, groups);
        }

        public async Task Publish(Snapshot merged)
        {
            var folders = merged.Entries.Where(x => x.Kind == Kind.Folder && !x.Deleted)
                .DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.Title);
            var notes = merged.Entries.Where(x => x.Kind == Kind.Note).ToLookup(x => x.FolderId ?? Guid.Empty);
            var oldGroups = previous?.Groups ?? [];
            var next = new List<Reference>();
            var changed = new List<(Reference Part, Notes Data)>();
            foreach (var key in folders.Keys.Union(notes.Select(g => g.Key)).Union(oldGroups.Keys).Order())
            {
                Guid? id = key == Guid.Empty ? null : key;
                string name = id == null ? "Без папки" : folders.GetValueOrDefault(key, "Без названия");
                var items = notes[key].ToArray();
                var old = oldGroups.GetValueOrDefault(key);
                bool same = old != null && old.Folder == name && Same(old.Entries, items);
                var part = new Reference(id, name, same ? old!.Generation : Guid.NewGuid());
                next.Add(part);
                if (!same) changed.Add((part, new(part.Generation, id, name, items)));
            }
            var index = new CloudIndex(2, merged.Device, merged.Entries.Where(e => e.Kind != Kind.Note).ToArray(), next.ToArray());
            if (previous != null && changed.Count == 0 && Same(previous.Index.Entries, index.Entries)) return;
            if (!haveDirectory) await disk.CreateFolder(mine, ct);
            if (!haveNotes && changed.Count > 0) await disk.CreateFolder(mine + "/notes", ct);
            foreach (var (part, data) in changed)
            {
                var path = NotePath(mine, part);
                var old = oldGroups.GetValueOrDefault(part.FolderId ?? Guid.Empty);
                // Only changed folders need rollback copies. Never overwrite another device's files.
                if (old != null && old.Folder == part.Name) await Put(path + ".bak", old);
                await Put(path, data);
            }
            await Put(mine + "/workspace.json", index);
            // Capture server-issued validators, including WebDAV ETags, after successful commit.
            var list = await disk.List(mine, ct);
            if (list != null) Remember(mine + "/workspace.json", FileItem(list, "workspace.json")?.Tag,
                index.Entries, index.NoteFiles);
            if (changed.Count == 0) return;
            var files = await disk.List(mine + "/notes", ct);
            if (files == null) return;
            foreach (var (part, data) in changed)
                Remember(NotePath(mine, part), FileItem(files, FileName(part.FolderId, part.Name))?.Tag, data.Entries, [part]);
        }
    }
}
