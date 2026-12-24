using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using System.Text;

namespace Assistant.Services;

public sealed class UserFiles(Func<TopLevel> topLevel) : IUserFiles
{
    public async Task CopyText(string text)
    {
        var clipboard = topLevel().Clipboard ?? throw new InvalidOperationException();
        await clipboard.SetTextAsync(text);
    }

    public async Task<Entry?> ImportNote()
    {
        var storage = topLevel().StorageProvider;
        var files = await storage.OpenFilePickerAsync(new() { Title = "Открыть Markdown", AllowMultiple = false,
            FileTypeFilter = [ new("Markdown") { Patterns = ["*.md", "*.markdown", "*.txt"], MimeTypes = ["text/*"] }, FilePickerFileTypes.All ] });
        if (files.Count == 0) return null;
        using var file = files[0];
        await using var stream = await file.OpenReadAsync();
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes);
        var body = DecodeNote(bytes.ToArray());
        return new Entry(Kind.Note, Path.GetFileNameWithoutExtension(file.Name)) { Body = body };
    }

    public static string DecodeNote(byte[] bytes)
    {
        // Respect BOMs, prefer UTF-8 and only fall back for legacy Russian text files.
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
        try { return reader.ReadToEnd(); }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetString(bytes);
        }
    }

    public async Task<bool> Export(Entry item)
    {
        bool note = item.Kind == Kind.Note;
        var ext = note ? "md" : "svg";
        var name = string.Concat(item.Title.Split(Path.GetInvalidFileNameChars()));
        using var target = await topLevel().StorageProvider.SaveFilePickerAsync(new() {
            Title = "Сохранить копию", SuggestedFileName = name + "." + ext, DefaultExtension = ext,
            FileTypeChoices = [ new(ext.ToUpperInvariant()) { Patterns = ["*." + ext], MimeTypes = [note ? "text/markdown" : "image/svg+xml"] } ]
        });
        if (target == null) return false;
        await using var stream = await target.OpenWriteAsync();
        if (stream.CanSeek) stream.SetLength(0);
        await using (var writer = new StreamWriter(stream)) await writer.WriteAsync(note ? item.Body : Svg(item.Strokes));
        return true;
    }

    internal static string Svg(IEnumerable<Stroke> strokes)
    {
        var output = new StringBuilder("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 1000 800\" fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\">\n");
        foreach (var stroke in strokes)
        {
            var points = string.Join(" ", stroke.Points.Select(p => FormattableString.Invariant($"{p.X:F2},{p.Y:F2}")));
            if (stroke.Points.Count == 1) points += " " + points;
            output.AppendLine(FormattableString.Invariant($"<polyline stroke=\"{stroke.Color}\" stroke-width=\"{stroke.Width}\" points=\"{points}\"/>"));
        }
        return output.Append("</svg>").ToString();
    }
}
