namespace Assistant.ViewModels;

public record TaskDay(string Date, string Count, TaskLine[] Items);
public record TaskLine(string Title, string Time, bool Done, bool Alert, GroupOption? Category,
    bool HasDescription, string Progress, ICommand Edit, ICommand Toggle)
{
    public bool HasSubtasks => Progress.Length > 0;
    public bool HasDetails => HasDescription || HasSubtasks;
}

public sealed class TasksViewModel : ViewModelBase
{
    readonly WorkspaceSession host;
    readonly CreateTaskEditor createEditor;
    public GroupPickerViewModel Categories { get; }
    public bool Compact => host.Compact;
    public string AddLabel => Compact ? "Задача" : "Новая задача";
    public string[] States { get; } = ["Все дела", "Активные", "Выполненные"];
    public int State
    {
        get;
        set
        {
            if (value < 0 || value == field) return;
            Set(ref field, value);
            Filter();
        }
    }
    public TaskDay[] Days { get; private set => Set(ref field, value); } = [];
    public bool Empty => Days.Length == 0;
    public string EmptyTitle => host.Book.Tasks.Any() ? "Нет задач по этому фильтру" : "Список дел пока пуст";
    public string Summary { get; private set => Set(ref field, value); } = "";
    public ICommand Add { get; }
    public WidgetViewModel Widget { get; }

    public TasksViewModel(WorkspaceSession host, CreateTaskEditor createEditor, CreateGroupPicker picker, WidgetViewModel widget)
    {
        this.host = host;
        Widget = widget;
        this.createEditor = createEditor;
        Categories = picker(Kind.Category, true, null, Filter);
        Add = ReactiveCommand.Create(() => Edit(null));
        Filter();
    }

    internal void OpenWidgetTask(Guid? revision, bool add)
    {
        Categories.Reset();
        State = 0;
        Filter();
        if (add) Edit(null);
        else if (revision.HasValue && host.Book.Tasks.FirstOrDefault(e => e.Revision == revision) is { } task) Edit(task);
    }

    void Edit(Entry? task)
    {
        var editor = createEditor(task, null, 60, DateTime.Today, _ => {
            var result = (TaskEditorViewModel)host.Dialog!;
            if (!Categories.Selected.All && Categories.Selected.Id != result.Categories.Selected.Id)
                Categories.Reset();
            if ((State == 1 && result.Done) || (State == 2 && !result.Done)) State = 0;
            host.Dialog = null;
            Refresh();
        });
        if (task == null) editor.Categories.Select(Categories.Selected.Id);
        else editor.Details = task.HasDetails;
        host.Dialog = editor;
    }

    internal void Refresh()
    {
        Categories.Refresh();
        Notify(nameof(Compact), nameof(AddLabel));
        Filter();
    }

    static string DayTitle(DateTime day)
    {
        var date = day.ToString(day.Year == DateTime.Today.Year ? "d MMMM" : "d MMMM yyyy");
        var label = day == DateTime.Today ? "Сегодня" : day == DateTime.Today.AddDays(1) ? "Завтра" : day.ToString("dddd");
        return char.ToUpper(label[0]) + label[1..] + " · " + date;
    }

    void Filter()
    {
        var selected = Categories.Selected;
        var categories = Categories.Options.Where(x => x.Id.HasValue).ToDictionary(x => x.Id!.Value);
        var tasks = host.Book.Tasks.Where(t => selected.All || t.CategoryId == selected.Id).ToArray();
        Summary = $"Осталось {tasks.Count(t => !t.Done)} из {tasks.Length}";
        Days = tasks.Where(t => State == 0 || t.Done == (State == 2))
            .GroupBy(t => t.Local.Date).Select(day => new TaskDay(DayTitle(day.Key),
                $"{day.Count(x => x.Done)} / {day.Count()}", day.Select(t => new TaskLine(
                    t.Title + (host.Book.Conflict(t) ? " · Копия" : ""), CalendarViewModel.TimeLabel(t),
                    t.Done, t.Alert != null, categories.GetValueOrDefault(t.CategoryId ?? Guid.Empty),
                    t.HasDescription, t.SubtaskProgress, ReactiveCommand.Create(() => Edit(t)),
                    ReactiveCommand.Create(() => {
                        try { host.Save(t with { Done = !t.Done }); }
                        catch (Exception ex) { host.Toast(ex.Message); }
                        Filter();
                    }))).ToArray())).ToArray();
        Notify(nameof(Empty), nameof(EmptyTitle));
    }
}
