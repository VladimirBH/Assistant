using Assistant;
using System.Net;
using System.Text;

internal static class CloudTests
{
    internal static void Run(string root, Action<bool,string> check)
    {
        foreach (var dav in new[] { false, true })
        {
            var name = dav ? "WebDAV" : "REST";
            var rest = new DiskStub();
            var web = new WebDavStub();
            var remote = dav ? web.Store : rest.Store;
            using var http = new HttpClient(dav ? web : rest);
            var connection = dav ? DiskConnection.WebDav("demo", "app-demo", WebDavStub.Path) : DiskConnection.OAuth("test");
            var directory = Path.Combine(root, name);
            var local = new Notebook(directory);
            var second = new Notebook(directory + "-remote");
            var old = local.Save(new Entry(Kind.Folder, "Статьи"));
            var next = local.Save(new Entry(Kind.Folder, "Проекты"));
            var note = local.Save(new Entry(Kind.Note, "Проект") { FolderId = old.Id, Body = "Ёлка" });
            local.Save(new Entry(Kind.Note, "Список") { FolderId = next.Id });
            var legacyPath = $"{local.Device:N}.json";
            var legacy = new Notebook(directory + "-legacy");
            var remoteOnly = legacy.Save(new Entry(Kind.Drawing, "Старый рисунок"));
            remote.Files[$"{legacy.Device:N}.json"] = legacy.Encode();
            remote.Folders.Add("");
            remote.Files[legacyPath] = local.Encode();
            var device = local.Device.ToString("N");
            var index = device + "/workspace.json";
            var source = $"{device}/notes/Статьи-{old.Id:N}.json";
            var target = $"{device}/notes/Проекты-{next.Id:N}.json";
            SyncReport Sync(Notebook book) => new CloudWorkspace(book == local ? directory : directory + "-remote")
                .Synchronize(connection.Create(http), book, () => true, () => { }, default).GetAwaiter().GetResult();
            void Reset() { remote.Reads.Clear(); remote.Writes.Clear(); }
            Sync(local);
            check(local.Active.Any(x => x.Revision == remoteOnly.Revision),
                name + " · импорт записей с другого устройства версии 0.8");
            var mirror = directory + "-mirror";
            Directory.CreateDirectory(Path.Combine(mirror, "notes"));
            foreach (var (path, data) in remote.Files.Where(pair => pair.Key.StartsWith(device + "/")))
                File.WriteAllBytes(Path.Combine(mirror, path[(device.Length + 1)..]), data);
            check(new Notebook(mirror).Encode().SequenceEqual(local.Encode()), name + " · облачный каталог читается локальным хранилищем");
            check(remote.Files.ContainsKey(legacyPath) && remote.Files.ContainsKey(index) && remote.Files.ContainsKey(target)
                && Encoding.UTF8.GetString(remote.Files[source]).Contains("Ёлка") && !Encoding.UTF8.GetString(remote.Files[index]).Contains("Ёлка"),
                name + " · структура папок и миграция старого снимка");
            Reset();
            check(Sync(local) == new SyncReport(0,0) && remote.Writes.Count + remote.Reads.Count == 0,
                name + " · повторный запуск без GET и PUT файлов");
            local.Save(new Entry(Kind.Task, "Созвон") { Due = new DateTimeOffset(2027, 2, 1, 0, 0, 0, TimeSpan.FromHours(12)), Untimed = true, Description = "Проверить повестку",
                Subtasks = [new("Забронировать зал", true), new("Отправить ссылку")] });
            Sync(local);
            check(remote.Writes.SequenceEqual([index]), name + " · изменение задачи обновляет только индекс");
            Reset();
            note = local.Save(note with { Body = "Исправлено" });
            Sync(local);
            check(remote.Writes.SequenceEqual([source + ".bak", source, index]) && !remote.Reads.Contains(target),
                name + " · при правке заметки нет обмена с соседней папкой");
            Reset();
            local.Save(note with { FolderId = next.Id });
            remote.FailPath = index;
            try { Sync(local); throw new Exception("Принята частичная публикация"); }
            catch (Exception e) when (e is InvalidDataException or HttpRequestException) { }
            remote.FailPath = null;
            Sync(second);
            var received = new Notebook(directory + "-remote").Tasks.Single();
            check(received.Untimed && received.Local == new DateTime(2027, 2, 1) && received.Alert == null,
                name + " · дата задачи без времени сохраняется при смене часового пояса");
            check(received.Description == "Проверить повестку" && received.SubtaskProgress == "1/2" &&
                received.Subtasks[1].Title == "Отправить ссылку", name + " · передача описания и состояния подзадач");
            check(second.Active.Single(x => x.Id == note.Id).FolderId == old.Id, name + " · прерванный перенос не теряет запись");
            Sync(local);
            Sync(second);
            check(second.Active.Single(x => x.Id == note.Id).FolderId == next.Id, name + " · повторное завершение переноса");
            Reset();
            Sync(second);
            check(remote.Writes.Count == 0, name + " · нет повторной отправки изменений");
            var newTask = second.Tasks.Single();
            var remoteTask = local.Tasks.Single();
            second.Save(newTask with { Done = true });
            Sync(second);
            Reset();
            check(Sync(second) == new SyncReport(0,0), name + " · офлайн-устройство со старой версией не скачивается повторно");
            local.Save(remoteTask with { Title = "Параллельная правка" });
            Sync(local);
            check(local.Conflict(remoteTask), name + " · параллельные версии сохранены в отдельных каталогах");
        }
    }
}
