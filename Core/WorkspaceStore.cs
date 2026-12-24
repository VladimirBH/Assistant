namespace Assistant;

// The workspace index is committed last. Until then its generation IDs still
// select the previous version of each changed folder, even after a power loss.
internal sealed class WorkspaceStore
{
    internal sealed record Reference(Guid? FolderId, string Name, Guid Generation);
    internal sealed record Index(int Format, Guid Device, Entry[] Entries, Reference[]? NoteFiles);
    internal sealed record Notes(Guid Generation, Guid? FolderId, string Folder, Entry[] Entries);

    readonly string file, directory;
    Dictionary<Guid, Notes> loaded = new();

    internal WorkspaceStore(string root)
    {
        file = Path.Combine(root, "workspace.json");
        directory = Path.Combine(root, "notes");
        Directory.CreateDirectory(directory);
    }

    string PathFor(Guid? id, string name) => Path.Combine(directory, FileName(id, name));

    internal static string FileName(Guid? id, string name)
    {
        if (id == null) return "Без папки.json";
        // Never interpret user or remote folder names as paths.
        string label = string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').Take(40)).Trim();
        return $"{(label.Length == 0 ? "Папка" : label)}-{id:N}.json";
    }

    internal Snapshot Load()
    {
        if (!File.Exists(file))
        {
            if (File.Exists(file + ".bak") || Directory.EnumerateFiles(directory, "*.json").Any())
                throw new InvalidDataException("Нет файла workspace.json. Восстановите индекс из резервной копии.");
            var empty = new Snapshot(1, Guid.NewGuid(), []);
            Commit(empty);
            return empty;
        }

        byte[] source = File.ReadAllBytes(file);
        var index = WorkspaceJson.Read<Index>(source);
        if (index.Format == 1)
        {
            var legacy = Snapshot.Read(source);
            var backup = file + ".v1.bak";
            if (!File.Exists(backup)) File.Copy(file, backup);
            Commit(legacy);
            return legacy;
        }

        ValidateIndex(index, index.Device);
        var entries = new List<Entry>(index.Entries);
        foreach (var item in index.NoteFiles!)
        {
            var path = PathFor(item.FolderId, item.Name);
            var group = FindGeneration(path, item) ?? FindGeneration(path + ".bak", item)
                ?? throw new InvalidDataException($"Не удалось открыть папку «{item.Name}». Проверьте файлы в notes.");
            loaded.Add(item.FolderId ?? Guid.Empty, group);
            entries.AddRange(group.Entries);
        }
        var snapshot = new Snapshot(1, index.Device, entries.OrderByDescending(e => e.Modified)
            .ThenBy(e => e.Revision).ToArray()).Validate();
        return snapshot;
    }

    internal static void ValidateIndex(Index index, Guid device)
    {
        if (index.Format != 2 || index.Device != device || device == Guid.Empty || index.NoteFiles == null ||
            index.Entries == null || index.Entries.Any(e => e == null || e.Kind == Kind.Note) ||
            index.NoteFiles.Any(f => f?.Name == null || f.FolderId == Guid.Empty || f.Generation == Guid.Empty) ||
            index.NoteFiles.DistinctBy(f => f.FolderId).Count() != index.NoteFiles.Length ||
            index.Entries.Any(e => e.Kind == Kind.Folder && !e.Deleted && !index.NoteFiles.Any(f => f.FolderId == e.Id)))
            throw new InvalidDataException("Неизвестный или повреждённый индекс.");
        new Snapshot(1, device, index.Entries).Validate();
    }

    internal static bool Matches(Notes data, Reference reference) =>
        data.Generation == reference.Generation && data.FolderId == reference.FolderId &&
        data.Folder == reference.Name && data.Entries != null &&
        data.Entries.All(e => e?.Kind == Kind.Note && e.FolderId == data.FolderId);

    static Notes? FindGeneration(string path, Reference reference)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var data = WorkspaceJson.Read<Notes>(File.ReadAllBytes(path));
            if (Matches(data, reference)) return data;
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    static void Write(string path, object value)
    {
        using (var stream = File.Create(path + ".tmp"))
        {
            stream.Write(WorkspaceJson.EncodeLocal(value));
            stream.Flush(true);
        }
        if (File.Exists(path)) File.Replace(path + ".tmp", path, path + ".bak");
        else File.Move(path + ".tmp", path);
    }

    internal void Commit(Snapshot snapshot)
    {
        var next = new Dictionary<Guid, Notes>();
        var folders = snapshot.Entries.Where(e => e.Kind == Kind.Folder && !e.Deleted)
            .DistinctBy(e => e.Id).ToDictionary(e => e.Id, e => e.Title);
        var notes = snapshot.Entries.Where(e => e.Kind == Kind.Note).ToLookup(e => e.FolderId ?? Guid.Empty);
        foreach (var key in folders.Keys.Union(notes.Select(g => g.Key)).Union(loaded.Keys))
        {
            Guid? id = key == Guid.Empty ? null : key;
            var name = id == null ? "Без папки" : folders.GetValueOrDefault(key, "Без названия");
            var entries = notes[key].ToArray();
            if (loaded.TryGetValue(key, out var previous) && previous.Folder == name)
            {
                if (previous.Entries.Select(e => e.Revision).SequenceEqual(entries.Select(e => e.Revision)))
                {
                    next.Add(key, previous);
                    continue;
                }
                // Restore an interrupted write before replacing its only valid backup.
                var path = PathFor(id, name);
                var reference = new Reference(id, name, previous.Generation);
                if (FindGeneration(path, reference) == null)
                {
                    if (FindGeneration(path + ".bak", reference) == null)
                        throw new IOException($"Папка «{name}» изменена вне приложения.");
                    File.Copy(path + ".bak", path, true);
                }
            }
            var group = new Notes(Guid.NewGuid(), id, name, entries);
            Write(PathFor(id, name), group);
            next.Add(key, group);
        }
        var index = new Index(2, snapshot.Device, snapshot.Entries.Where(e => e.Kind != Kind.Note).ToArray(),
            next.Values.Select(g => new Reference(g.FolderId, g.Folder, g.Generation)).ToArray());
        Write(file, index);
        loaded = next;
    }
}
