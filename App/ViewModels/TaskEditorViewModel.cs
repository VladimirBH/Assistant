using System.Globalization;
using System.Collections.ObjectModel;

namespace Assistant.ViewModels;

public delegate TaskEditorViewModel CreateTaskEditor(Entry? task, DateTime? start, int minutes,
    DateTime day, Action<DateTime> saved);

// The editor owns separate drafts so that cancelling never mutates a stored revision.
public sealed class SubtaskDraft : ViewModelBase
{
    readonly Action changed;
    public string Title { get; set => Set(ref field, value ?? ""); }
    public bool Done
    {
        get;
        set
        {
            if (field == value) return;
            Set(ref field, value);
            changed();
        }
    }
    public ICommand Remove { get; }

    internal SubtaskDraft(Subtask source, Action changed, Action<SubtaskDraft> remove)
    {
        this.changed = changed;
        Title = source.Title;
        Done = source.Done;
        Remove = ReactiveCommand.Create(() => remove(this));
    }
}

public sealed class TaskEditorViewModel : ViewModelBase
{
    readonly WorkspaceSession host;
    readonly Entry? task;
    readonly Action<DateTime> saved;
    readonly int length;
    bool endEdited;
    string end;
    static readonly int[] values = [-1,0,5,15,30,60,1440];
    public string[] Reminders { get; } = ["Без напоминания", "В момент начала", "За 5 минут", "За 15 минут",
        "За 30 минут", "За час", "За сутки"];
    public GroupPickerViewModel Categories { get; }
    public bool Existing => task != null;
    public string Caption => Existing ? "Изменить задачу" : "Новая задача";
    public string Title { get; set => Set(ref field, value); }
    public string Description { get; set => Set(ref field, value ?? ""); }
    public string NewSubtask { get; set => Set(ref field, value ?? ""); } = "";
    public ObservableCollection<SubtaskDraft> Subtasks { get; } = [];
    public bool HasSubtasks => Subtasks.Count > 0;
    public string Progress => Subtasks.Count == 0 ? "" : $"{Subtasks.Count(x => x.Done)}/{Subtasks.Count}";
    public bool Details { get; set => Set(ref field, value); }
    public ICommand ShowDetails { get; }
    public ICommand ShowSchedule { get; }
    public ICommand AddSubtask { get; }
    public bool Untimed { get; set => Set(ref field, value); }
    public string Date { get; set => Set(ref field, value); }
    public string Start
    {
        get;
        set
        {
            Set(ref field, value);
            if (!endEdited && ParseTime(value, out var from))
                Set(ref end, from.AddMinutes(length).ToString("HH:mm"), nameof(End));
            Notify(nameof(Duration));
        }
    }
    public string End
    {
        get => end;
        set
        {
            if (value == end) return;
            endEdited = true;
            Set(ref end, value);
            Notify(nameof(Duration));
        }
    }
    public int Reminder { get; set => Set(ref field, value); }
    public bool Done { get; set => Set(ref field, value); }
    public string? Error { get; private set => Set(ref field, value); }
    public ICommand Save { get; }
    public ICommand Cancel => host.Dismiss;
    public ICommand Delete { get; }

    public TaskEditorViewModel(WorkspaceSession host, CreateGroupPicker picker, Entry? task, DateTime? startAt, int minutes, DateTime day, Action<DateTime> saved)
    {
        this.host = host;
        this.task = task;
        Categories = picker(Kind.Category, false, task?.CategoryId, () => { });
        this.saved = saved;
        var initial = startAt ?? task?.Local ?? day.AddHours(day == DateTime.Today ? Math.Min(23, DateTime.Now.Hour + 1) : 10);
        Untimed = task?.Untimed == true;
        if (Untimed) initial = initial.Date.AddHours(10);
        length = task?.DurationMinutes ?? minutes;
        Title = task?.Title ?? "";
        Description = task?.Description ?? "";
        ShowDetails = ReactiveCommand.Create(() => { Details = true; });
        ShowSchedule = ReactiveCommand.Create(() => { Details = false; });
        AddSubtask = ReactiveCommand.Create(AppendPending, this.WhenAnyValue(x => x.NewSubtask)
            .Select(text => !string.IsNullOrWhiteSpace(text)));
        foreach (var step in task?.Subtasks ?? []) Append(step);
        Date = initial.ToString("dd.MM.yyyy");
        Start = initial.ToString("HH:mm");
        end = (startAt == null && task != null && !Untimed ? task.LocalEnd : initial.AddMinutes(length)).ToString("HH:mm");
        Done = task?.Done == true;
        Reminder = Math.Max(0, Array.IndexOf(values, task?.Reminder ?? -1));
        Save = ReactiveCommand.Create(Submit);
        Delete = ReactiveCommand.Create(() => { if (task != null) host.AskDelete(task); });
    }

    static bool ParseTime(string? value, out TimeOnly result) =>
        TimeOnly.TryParseExact(value?.Trim(), "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out result);

    public string Duration
    {
        get
        {
            if (!ParseTime(Start, out var from) || !ParseTime(End, out var to) || from == to) return "";
            var span = to - from;
            return (span.Hours > 0 ? $"{span.Hours} ч " : "") + (span.Minutes > 0 ? $"{span.Minutes} мин" : "") +
                (to < from ? "  ·  до следующего дня" : "");
        }
    }

    void Append(Subtask step)
    {
        Subtasks.Add(new SubtaskDraft(step, () => Notify(nameof(Progress)), row => {
            Subtasks.Remove(row);
            Notify(nameof(HasSubtasks), nameof(Progress));
        }));
        Notify(nameof(HasSubtasks), nameof(Progress));
    }

    void AppendPending()
    {
        if (string.IsNullOrWhiteSpace(NewSubtask)) return;
        Append(new Subtask(NewSubtask.Trim()));
        NewSubtask = "";
    }

    void Submit()
    {
        Error = null;
        if (Subtasks.Any(s => string.IsNullOrWhiteSpace(s.Title)))
        { Details = true; Error = "Введите название подзадачи или удалите пустую строку."; return; }
        AppendPending();
        if (string.IsNullOrWhiteSpace(Title)) { Error = "Введите название"; return; }
        if (!DateTime.TryParseExact(Date?.Trim(), "d.M.yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var local) || local.Year is < 1900 or > 9998)
        { Details = false; Error = "Проверьте дату, например 24.12.2026"; return; }
        var elapsed = 60;
        if (!Untimed && !TryInterval(ref local, out elapsed)) { Details = false; return; }
        var edit = (task ?? new Entry(Kind.Task, "")) with { Title = Title.Trim(), Untimed = Untimed,
            Due = Untimed ? new DateTimeOffset(local, TimeSpan.Zero) : new DateTimeOffset(local),
            Description = string.IsNullOrWhiteSpace(Description) ? "" : Description,
            Subtasks = Subtasks.Select(s => new Subtask(s.Title.Trim(), s.Done)).ToArray(),
            CategoryId = Categories.Selected.Id, DurationMinutes = elapsed,
            Reminder = Untimed ? -1 : values[Math.Clamp(Reminder, 0, values.Length - 1)], Done = Done };
        if (edit.Alert <= DateTimeOffset.Now && (task == null || task.Alert != edit.Alert))
        { Details = false; Error = "Время напоминания уже прошло. Выберите другое."; return; }
        try { host.Save(edit); saved(local); }
        catch (Exception ex) { Error = ex.Message; }
    }

    bool TryInterval(ref DateTime local, out int elapsed)
    {
        elapsed = 0;
        if (!ParseTime(Start, out var from)) { Error = "Проверьте время начала."; return false; }
        local += from.ToTimeSpan();
        if (TimeZoneInfo.Local.IsInvalidTime(local))
        { Error = "Это время пропускается при смене часового пояса."; return false; }
        if (!ParseTime(End, out var until) || until == TimeOnly.FromDateTime(local))
        { Error = "Укажите время окончания, отличное от начала."; return false; }
        var finish = local.Date + until.ToTimeSpan();
        if (finish < local) finish = finish.AddDays(1);
        if (TimeZoneInfo.Local.IsInvalidTime(finish))
        { Error = "Это время пропускается при смене часового пояса."; return false; }
        elapsed = (int)(new DateTimeOffset(finish) - new DateTimeOffset(local)).TotalMinutes;
        if (elapsed is < 1 or > 1500) { Error = "Проверьте длительность задачи."; return false; }
        return true;
    }
}
