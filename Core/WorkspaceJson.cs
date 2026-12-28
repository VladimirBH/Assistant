using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Assistant;

internal static class WorkspaceJson
{
    // Keep only fields relevant to this kind. Preserve explicit task defaults, including a zero-minute reminder.
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(info =>
        {
            if (info.Type != typeof(Entry)) return;
            foreach (var field in info.Properties)
            {
                field.ShouldSerialize = field.Name switch
                {
                    nameof(Entry.Body) => (o, _) => ((Entry)o).Kind == Kind.Note,
                    nameof(Entry.Description) => (o, _) => ((Entry)o).Kind == Kind.Task && ((Entry)o).HasDescription,
                    nameof(Entry.Subtasks) => (o, _) => ((Entry)o).Kind == Kind.Task && ((Entry)o).Subtasks.Length > 0,
                    nameof(Entry.Strokes) => (o, _) => ((Entry)o).Kind == Kind.Drawing,
                    nameof(Entry.Due) or nameof(Entry.DurationMinutes) or nameof(Entry.Reminder) or nameof(Entry.Done)
                        => (o, _) => ((Entry)o).Kind == Kind.Task,
                    nameof(Entry.FolderId) or nameof(Entry.CategoryId) or nameof(Entry.Color) => (_, v) => v != null,
                    nameof(Entry.Untimed) or nameof(Entry.Deleted) => (_, v) => v is true,
                    _ => field.ShouldSerialize
                };
            }
        })
    };

    static readonly JsonSerializerOptions LocalOptions = new(Options)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter<Kind>() }
    };

    internal static byte[] EncodeLocal<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, LocalOptions);
    internal static byte[] Encode<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    internal static T Read<T>(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
        return JsonSerializer.Deserialize<T>(bytes, LocalOptions) ?? throw new InvalidDataException("Пустой JSON.");
    }
}
