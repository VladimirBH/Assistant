using Assistant;
using Microsoft.Extensions.DependencyInjection;
using Assistant.Services;
using Assistant.ViewModels;
using System.Reactive.Concurrency;

internal static class ViewModelTests
{
    // No controls, window, storage picker, or real timers are needed for these scenarios.
    public static void Run(string folder, Action<bool, string> check)
    {
        var clock = new HistoricalScheduler();
        using var root = AssistantServices.Build(() => new Local(folder),
            services => services.AddScoped<IUserFiles, TestFiles>());
        using var scope = root.CreateScope();
        var provider = scope.ServiceProvider;
        var vm = provider.GetRequiredService<WorkspaceViewModel>();
        check(vm == provider.GetRequiredService<WorkspaceViewModel>() &&
            vm.Calendar == provider.GetRequiredService<CalendarViewModel>() &&
            vm.Settings == provider.GetRequiredService<SettingsViewModel>(),
            "В одном окне используются общие экземпляры ViewModel");
        check(vm.Notes != vm.Drawings && vm.Notes == provider.GetRequiredKeyedService<DocumentsViewModel>(Kind.Note) &&
            vm.Drawings == provider.GetRequiredKeyedService<DocumentsViewModel>(Kind.Drawing),
            "Заметки и холсты разрешаются по разным ключам");
        using (var other = root.CreateScope())
        {
            var next = other.ServiceProvider.GetRequiredService<WorkspaceViewModel>();
            check(vm != next && vm.Session != next.Session && vm.Settings != next.Settings &&
                vm.Calendar != next.Calendar && vm.Notes != next.Notes &&
                provider.GetRequiredService<IUserFiles>() != other.ServiceProvider.GetRequiredService<IUserFiles>(),
                "Каждое окно получает независимое состояние");
            check(provider.GetRequiredService<Notebook>() == other.ServiceProvider.GetRequiredService<Notebook>() &&
                provider.GetRequiredService<DiskSyncService>() == other.ServiceProvider.GetRequiredService<DiskSyncService>(),
                "Окна используют одно хранилище и сервис обмена");
            check(Enum.GetValues<YandexClient>().Select(k => provider.GetRequiredKeyedService<HttpClient>(k))
                .Distinct().Count() == 3, "REST, OAuth и WebDAV используют отдельные HTTP-клиенты");
        }
        bool blocked = false;
        try { root.GetRequiredService<WorkspaceViewModel>(); }
        catch (InvalidOperationException) { blocked = true; }
        check(blocked, "Контейнер запрещает получение ViewModel вне области окна");
        vm.Activate(clock);
        vm.Calendar.Add.Execute(null);
        var task = (TaskEditorViewModel)vm.Session.Dialog!;
        task.Start = "09:15";
        check(task.End == "10:15", "ViewModel автоматически пересчитывает окончание задачи");
        task.End = "11:30";
        task.Start = "09:30";
        check(task.End == "11:30" && task.Duration.Trim() == "2 ч", "Ручной выбор окончания сохраняется");
        task.Title = "Проверка";
        task.Save.Execute(null);
        check(vm.Session.Dialog == null && new Notebook(folder).Tasks.Single().DurationMinutes == 120,
            "Команда сохранения задачи без окна");

        vm.Calendar.Add.Execute(null);
        check(vm.Session.Dialog is TaskEditorViewModel { Title: "" } fresh && fresh != task,
            "Новая задача открывается в новом редакторе");
        vm.Dismiss.Execute(null);

        vm.Navigate.Execute(Section.Tasks);
        vm.Tasks.Days.Single().Items.Single().Edit.Execute(null);
        var detail = (TaskEditorViewModel)vm.Session.Dialog!;
        detail.Description = "Пояснение";
        detail.NewSubtask = "   ";
        check(!detail.AddSubtask.CanExecute(null), "Пробелы не создают новую подзадачу");
        detail.NewSubtask = "Пример";
        detail.AddSubtask.Execute(null);
        detail.Subtasks.Single().Title = " ";
        detail.Save.Execute(null);
        check(detail.Error != null && detail.Details && vm.Session.Dialog == detail,
            "При пустом названии подзадачи редактор открывает вкладку с ошибкой");
        detail.Subtasks.Single().Title = "Исправлено";
        detail.Subtasks.Single().Done = true;
        detail.Save.Execute(null);
        var updated = new Notebook(folder).Tasks.Single();
        check(updated.SubtaskProgress == "1/1" && !updated.Done,
            "Выполнение всех подзадач оставляет решение о закрытии задачи пользователю");
        vm.Tasks.Days.Single().Items.Single().Edit.Execute(null);
        detail = (TaskEditorViewModel)vm.Session.Dialog!;
        detail.Description = "";
        detail.Subtasks.Single().Remove.Execute(null);
        detail.Save.Execute(null);
        check(!new Notebook(folder).Tasks.Single().HasDetails && !vm.Tasks.Days.Single().Items.Single().HasDetails,
            "Очистка описания и удаление последней подзадачи скрывают оба индикатора");

        vm.Tasks.Days.Single().Items.Single().Edit.Execute(null);
        var flexible = (TaskEditorViewModel)vm.Session.Dialog!;
        flexible.Untimed = true;
        flexible.Start = "ошибка";
        flexible.End = "";
        flexible.Reminder = 1;
        flexible.Date = "31.02.2027";
        flexible.Save.Execute(null);
        check(flexible.Error != null && flexible.Untimed, "Для задачи без времени требуется корректная дата");
        flexible.Date = DateTime.Today.ToString("dd.MM.yyyy");
        flexible.Save.Execute(null);
        var noTime = new Notebook(folder).Tasks.Single();
        check(noTime.Untimed && noTime.Alert == null && noTime.Reminder == -1 && noTime.Local == DateTime.Today &&
            vm.Tasks.Days.Single().Items.Single().Time == "Без времени", "Скрытые часы и напоминание не участвуют в сохранении");
        check(!TimeGrid.Layout([noTime], DateTime.Today).Any() && noTime.LocalEnd == DateTime.Today.AddDays(1),
            "Задача без времени не занимает часы и действует до конца дня");
        var book = provider.GetRequiredService<Notebook>();
        var tonight = WidgetAgenda.Read(book, DateTime.Today.AddHours(23)).Single();
        check(tonight.Time == "Сегодня" && !tonight.Overdue && WidgetAgenda.Read(book, DateTime.Today.AddDays(1)).Single().Overdue,
            "Дело без времени становится просроченным только на следующий день");
        vm.Tasks.Days.Single().Items.Single().Edit.Execute(null);
        flexible = (TaskEditorViewModel)vm.Session.Dialog!;
        check(flexible.Untimed, "Повторное открытие задачи без времени");
        flexible.Untimed = false;
        flexible.Start = "00:00";
        flexible.End = "00:30";
        flexible.Save.Execute(null);
        check(!new Notebook(folder).Tasks.Single().Untimed && vm.Tasks.Days.Single().Items.Single().Time == "00:00–00:30",
            "Можно назначить время, включая полночь");

        var many = new Notebook(Path.Combine(folder, "widget"));
        var today = DateTime.Today;
        Entry Dated(string title, bool untimed, int day, bool done = false) => new(Kind.Task, title) {
            Revision = Guid.NewGuid(), Due = today.AddDays(day).AddHours(10), Untimed = untimed, Done = done };
        many.Merge(Enumerable.Range(0, 300).Select(i => Dated("Дело " + i, true, 0))
            .Append(Dated("Завершено", false, 0, true)));
        var rows = WidgetAgenda.Read(many, today.AddHours(11)).ToArray();
        check(rows.Length == 300 && rows[0].Heading == "Без времени · 300" && rows.Skip(1).All(r => r.Heading == null),
            "Длинный список не обрезается, пустая группа скрыта");
        many.Merge([Dated("Вчера", false, -1), Dated("Завтра", false, 1), Dated("С опозданием", true, -1)]);
        rows = WidgetAgenda.Read(many, today.AddHours(11)).ToArray();
        check(rows[0].Title == "Завтра" && rows[1].Title == "Вчера" && rows[1].Overdue &&
            rows[2].Heading == "Без времени · 301" && rows[^1].Title == "С опозданием" && rows[^1].Overdue,
            "Каждая группа показывает сначала ближайшие дела, потом просроченные");

        vm.Navigate.Execute(Section.Notes);
        vm.Notes.Create.Execute(null);
        var editor = vm.Notes.Editor!;
        editor.Title = "Черновик";
        editor.Body = "сначала";
        clock.AdvanceBy(TimeSpan.FromMilliseconds(500));
        editor.Body = "итог";
        clock.AdvanceBy(TimeSpan.FromMilliseconds(600));
        Entry Note() => new Notebook(folder).Active.Single(x => x.Kind == Kind.Note);
        check(Note().Body == "", "Новое изменение откладывает автосохранение");
        clock.AdvanceBy(TimeSpan.FromMilliseconds(50));
        check(Note().Body == "итог" && vm.Notes.Items.Single().Title == "Черновик",
            "Автосохранение через 650 мс обновляет список");
        vm.Notes.Search = "другое";
        check(vm.Notes.Items.Length == 0, "Реактивное обновление результатов поиска");
        vm.Notes.Search = "ИТОГ";
        check(vm.Notes.Items.Length == 1, "Поиск по тексту сохранённой заметки");

        vm.Navigate.Execute(Section.Drawings);
        editor.Body = "закрытый редактор";
        clock.AdvanceBy(TimeSpan.FromSeconds(1));
        check(Note().Body == "итог", "Закрытый редактор не перезаписывает данные");
        vm.Drawings.Create.Execute(null);
        var board = vm.Drawings.Editor!;
        board.Strokes = [new Stroke("#25263C", 5, [new Dot(10, 10)])];
        board.Undo.Execute(null);
        check(board.Strokes.Length == 0, "Отмена штриха во ViewModel");
        board.Redo.Execute(null);
        check(board.Strokes.Length == 1, "Возврат штриха во ViewModel");
        board.Delete.Execute(null);
        ((ConfirmationViewModel)vm.Session.Dialog!).Delete.Execute(null);
        check(!new Notebook(folder).Active.Any(x => x.Kind == Kind.Drawing), "Подтверждённое удаление холста");

        vm.Navigate.Execute(Section.Settings);
        vm.Settings.Token = "test";
        vm.Settings.ChooseDav.Execute(null);
        vm.Settings.Password = "test";
        vm.Navigate.Execute(Section.Calendar);
        check(vm.Settings.Password == "" && vm.Settings.Token == "", "Очистка полей ввода при смене способа входа и раздела");

        vm.Navigate.Execute(Section.Notes);
        var lastEditor = vm.Notes.Editor!;
        check(lastEditor != editor && lastEditor.Body == "итог", "Повторное открытие создаёт независимый редактор");
        lastEditor.Body = "перед закрытием";
        scope.Dispose();
        check(Note().Body == "перед закрытием", "Завершение области сохраняет правки до срабатывания таймера");
        var revision = Note().Revision;
        lastEditor.Body = "после закрытия";
        clock.AdvanceBy(TimeSpan.FromMinutes(4));
        check(Note().Revision == revision, "После закрытия таймеры и подписки больше не меняют записи");
    }

    sealed class TestFiles : IUserFiles
    {
        public Task<Entry?> ImportNote() => throw new NotSupportedException();
        public Task<bool> Export(Entry item) => throw new NotSupportedException();
        public Task CopyText(string text) => throw new NotSupportedException();
    }
}
