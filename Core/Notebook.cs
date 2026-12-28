using System.Text.Json.Serialization;

namespace Assistant;

public enum Kind { Task, Note, Drawing, Category, Folder }
public record Dot(double X, double Y);
public record Stroke(string Color, double Width, List<Dot> Points);
public sealed record Subtask(string Title, bool Done = false);
public record Entry(Kind Kind, string Title)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid Revision { get; init; }
    public Guid[] Parents { get; init; } = [];
    public DateTimeOffset Modified { get; init; }
    public bool Deleted { get; init; }
    public Guid? CategoryId { get; init; }
    public Guid? FolderId { get; init; }
    public string? Color { get; init; }
    public string Body { get; init; } = "";
    public string Description { get; init; } = "";
    public Subtask[] Subtasks { get; init; } = [];
    [JsonIgnore] public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    [JsonIgnore] public bool HasDetails => HasDescription || Subtasks.Length > 0;
    [JsonIgnore] public string SubtaskProgress => Subtasks.Length == 0 ? "" : $"{Subtasks.Count(s => s.Done)}/{Subtasks.Length}";
    public Stroke[] Strokes { get; init; } = [];
    // For untimed tasks the calendar date is independent of the device time zone.
    public bool Untimed { get; init; }
    public DateTimeOffset Due { get; init; }
    public int DurationMinutes { get; init; } = 60;
    [JsonIgnore] public DateTime LocalEnd => Untimed ? Local.AddDays(1) : Due.AddMinutes(DurationMinutes).LocalDateTime;
    public int Reminder { get; init; } = -1;
    public bool Done { get; init; }
    [JsonIgnore] public DateTime Local => Untimed ? Due.Date : Due.LocalDateTime;
    [JsonIgnore] public DateTimeOffset? Alert =>
        Kind == Kind.Task && !Untimed && !Done && !Deleted && Reminder >= 0 ? Due.AddMinutes(-Reminder) : null;
}

public record Snapshot(int Format, Guid Device, Entry[] Entries)
{
    public static Snapshot Read(byte[] data)
    {
        return WorkspaceJson.Read<Snapshot>(data).Validate();
    }

    internal Snapshot Validate()
    {
        var s = this;
        if (s is not { Format: 1, Entries: not null } || s.Device == Guid.Empty ||
            s.Entries.Any(e => e?.Title == null || e.Body == null || e.Parents == null ||
                !Enum.IsDefined(e.Kind) || e.Id == Guid.Empty || e.Revision == Guid.Empty ||
                (e.Kind == Kind.Category ? !ValidColor(e.Color) : e.Color != null) ||
                (e.CategoryId != null && (e.Kind != Kind.Task || e.CategoryId == Guid.Empty)) ||
                (e.FolderId != null && (e.Kind != Kind.Note || e.FolderId == Guid.Empty)) ||
                e.Description == null || e.Subtasks == null ||
                e.Subtasks.Any(step => string.IsNullOrWhiteSpace(step?.Title)) ||
                (e.Kind != Kind.Task && (e.HasDetails || e.Untimed)) ||
                e.Strokes == null || e.Strokes.Any(l => l?.Points == null || l.Points.Count == 0 ||
                    l.Points.Any(p => p == null) || l.Width is <= 0 or > 100 ||
                    l.Color == null || !System.Text.RegularExpressions.Regex.IsMatch(l.Color, "^#[a-fA-F0-9]{6}$")) ||
                (e.Kind == Kind.Task && (e.Due.Year is < 1900 or > 9998 || e.DurationMinutes is < 1 or > 1500 || e.Reminder is < -1 or > 10080))))
            throw new InvalidDataException("Неизвестный формат или повреждённые записи.");
        return s;
    }

    public static bool ValidColor(string? color) => color?.Length == 7 && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);

    // Only descendant revisions replace a record. Concurrent edits remain visible separately.
    public static Entry[] Heads(IEnumerable<Entry> entries)
    {
        var result = new List<Entry>();
        foreach (var group in entries.GroupBy(e => e.Id))
        {
            var replaced = group.SelectMany(e => e.Parents).ToHashSet();
            result.AddRange(group.DistinctBy(e => e.Revision).Where(e => !replaced.Contains(e.Revision)));
        }
        return result.OrderByDescending(e => e.Modified).ThenBy(e => e.Revision).ToArray();
    }
}

public sealed class Notebook
{
    // Stable IDs let an unedited preset resolve on any device without seeding duplicate entries.
    static readonly Entry[] presets = [
        new(Kind.Category, "Работа") { Id = new("5c613603-7ef7-49fd-bebf-3c751cd454d6"), Color = "#7764E8" },
        new(Kind.Category, "Личное") { Id = new("e3e9b470-3ae1-45b5-b3bb-a075d0006026"), Color = "#EF7548" },
        new(Kind.Category, "Учёба") { Id = new("68aceb93-8381-4216-b6ac-d7a6dfab759e"), Color = "#3288DB" }
    ];
    readonly WorkspaceStore store;
    Snapshot current;
    public Guid Device => current.Device;
    public IEnumerable<Entry> Active => current.Entries.Where(x => !x.Deleted);
    public IEnumerable<Entry> Tasks => Active.Where(e => e.Kind == Kind.Task).OrderBy(e => e.Local.Date)
        .ThenBy(e => e.Untimed).ThenBy(e => e.Due).ThenBy(e => e.Title).ThenBy(e => e.Id);
    public IEnumerable<Entry> Groups(Kind kind) => Active.Where(e => e.Kind == kind)
        .Concat(kind == Kind.Category ? presets : [])
        .DistinctBy(e => e.Id).OrderBy(e => e.Title).ThenBy(e => e.Id);
    HashSet<Guid>? conflicts;
    public bool Conflict(Entry item) => (conflicts ??= Active.GroupBy(e => e.Id)
        .Where(g => g.Skip(1).Any()).Select(g => g.Key).ToHashSet()).Contains(item.Id);
    public byte[] Encode() => WorkspaceJson.Encode(current);
    internal Snapshot Current => current;
    public Snapshot PreviewMerge(IEnumerable<Entry> incoming) =>
        (current with { Entries = Snapshot.Heads(current.Entries.Concat(incoming)) }).Validate();
    public byte[] MergedSnapshot(IEnumerable<Entry> incoming) => WorkspaceJson.Encode(PreviewMerge(incoming));

    public Notebook(string folder)
    {
        store = new WorkspaceStore(folder);
        current = store.Load();
    }

    public Entry Save(Entry edit)
    {
        var next = edit with {
            Revision = Guid.NewGuid(), Modified = DateTimeOffset.UtcNow,
            Parents = edit.Revision == Guid.Empty ? [] : [..edit.Parents, edit.Revision]
        };
        Merge([next]);
        return next;
    }

    public bool Merge(IEnumerable<Entry> incoming)
    {
        var next = Snapshot.Heads(current.Entries.Concat(incoming));
        if (next.Select(x => x.Revision).SequenceEqual(current.Entries.Select(x => x.Revision))) return false;
        var updated = (current with { Entries = next }).Validate();
        store.Commit(updated);
        current = updated;
        conflicts = null;
        return true;
    }
}
