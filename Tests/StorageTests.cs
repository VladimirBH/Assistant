using Assistant;
using System.Text;
using System.Text.Json;

internal static class StorageTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        const string text = "Заметка о ёлке";
        check(Assistant.Services.UserFiles.DecodeNote(Encoding.UTF8.GetBytes(text)) == text &&
            Assistant.Services.UserFiles.DecodeNote(CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetBytes(text)) == text &&
            Assistant.Services.UserFiles.DecodeNote([.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(text)]) == text,
            "Импорт русского Markdown в UTF-8, Windows-1251 и UTF-16 с BOM");
        Directory.CreateDirectory(root);
        var index = Path.Combine(root, "workspace.json");
        var notes = Path.Combine(root, "notes");
        var device = Guid.NewGuid();
        var note = new Entry(Kind.Note, "Ёлка") { Body = "Съешь ещё этих мягких французских булок.\n## Зимой",
            Modified = DateTimeOffset.UtcNow, Revision = Guid.NewGuid() };
        var task = new Entry(Kind.Task, "Созвон") { Due = DateTimeOffset.Now.AddDays(1), Reminder = 0,
            Revision = Guid.NewGuid(), Modified = DateTimeOffset.UtcNow };
        var source = JsonSerializer.SerializeToUtf8Bytes(new Snapshot(1, device, [note, task]));
        File.WriteAllBytes(index, [.. Encoding.UTF8.Preamble, .. source]);
        var book = new Notebook(root);
        var inbox = Path.Combine(notes, "Без папки.json");
        check(book.Device == device && book.Tasks.Single().Reminder == 0 &&
            book.Active.Single(e => e.Kind == Kind.Note).Revision == note.Revision &&
            File.ReadAllBytes(index + ".v1.bak").AsSpan(3).SequenceEqual(source), "Миграция 0.7 с сохранением устройства, версий, напоминаний и копии");
        string Read(string path) => new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path));
        check(Read(inbox).Contains("Съешь ещё") && Read(inbox).Contains("Ёлка") &&
            Read(index).Contains("Созвон") && Read(index).Contains('\n') && !Read(index).Contains("Ёлка") &&
            !Read(inbox).Contains("DurationMinutes"), "JSON с отступами и кириллицей в UTF-8, без лишних полей");
        var work = book.Save(new Entry(Kind.Folder, "Работа"));
        var home = book.Save(new Entry(Kind.Folder, "Дом"));
        var category = book.Save(new Entry(Kind.Category, "Спорт") { Color = "#1CA0FF" });
        book.Save(task with { CategoryId = category.Id });
        var moved = book.Save(note with { FolderId = work.Id });
        var workFile = Directory.GetFiles(notes, "Работа-*.json").Single();
        var homeFile = Directory.GetFiles(notes, "Дом-*.json").Single();
        check(Read(workFile).Contains("Ёлка") && !Read(inbox).Contains("Ёлка") && !Read(homeFile).Contains("Ёлка"),
            "После переноса содержимое заметки находится только в файле целевой папки");
        var untouched = Read(workFile);
        book.Save(new Entry(Kind.Note, "Покупки") { FolderId = home.Id, Body = "Яблоки" });
        check(Read(homeFile).Contains("Яблоки") && Read(workFile) == untouched, "Редактирование не переписывает другие папки");
        var copy = new Notebook(Path.Combine(root, "replica"));
        var upload = book.MergedSnapshot([]);
        copy.Merge(Snapshot.Read(upload).Entries);
        var remote = new Notebook(Path.Combine(root, "replica"));
        check(Encoding.UTF8.GetString(upload).Contains("Спорт") && remote.Tasks.Single().CategoryId == category.Id &&
            remote.Groups(Kind.Category).Single(e => e.Id == category.Id).Color == category.Color && remote.Groups(Kind.Folder).Count() == 2 &&
            remote.Active.Single(e => e.Id == note.Id).FolderId == work.Id, "Перенос категорий, цветов, заметок и папок через снимок");
        var before = File.ReadAllBytes(index);
        book.Save(moved with { FolderId = home.Id });
        // Simulate interruption between replacing folder files and committing the index.
        File.WriteAllBytes(index, before);
        var recovered = new Notebook(root);
        var restored = recovered.Active.Single(e => e.Id == note.Id);
        check(restored.FolderId == work.Id && restored.Body == note.Body,
            "При прерванном переносе восстанавливается согласованная версия папок");
        recovered.Save(restored with { FolderId = home.Id });
        check(new Notebook(root).Active.Single(e => e.Id == note.Id).FolderId == home.Id,
            "Повторный перенос работает после прерванной записи");
        var clean = File.ReadAllBytes(index);
        File.WriteAllText(homeFile, "{}");
        bool rejected = false;
        try { _ = new Notebook(root); } catch (InvalidDataException) { rejected = true; }
        check(rejected && File.ReadAllBytes(index).SequenceEqual(clean), "Повреждённая папка не приводит к перезаписи базы");
    }
}
