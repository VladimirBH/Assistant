namespace Assistant.ViewModels;

public enum CalendarMode { Month, Week, Day }

public sealed class CalendarViewModel : ViewModelBase
{
    readonly WorkspaceSession host;
    readonly CreateTaskEditor createEditor;
    readonly string ModeFile;
    Dictionary<Guid, GroupOption> categories = new();
    GroupOption? Category(Entry item) => categories.GetValueOrDefault(item.CategoryId ?? Guid.Empty);
    CalendarMode mode;
    DateTime day = DateTime.Today;
    public bool Compact => host.Compact;
    public string AddLabel => Compact ? "Задача" : "Новая задача";
    public bool Month => mode == CalendarMode.Month;
    public bool Week => mode == CalendarMode.Week;
    public bool Day => mode == CalendarMode.Day;
    public string Title { get; private set => Set(ref field, value); } = "";
    public object Period { get; private set => Set(ref field, value); } = null!;
    public ICommand Switch { get; }
    public ICommand Add { get; }
    public ICommand Today { get; }
    public ICommand Previous { get; }
    public ICommand Next { get; }
    public ICommand Select { get; }
    public ICommand EditInterval { get; }

    public CalendarViewModel(WorkspaceSession host, IPlatform platform, CreateTaskEditor createEditor)
    {
        this.host = host;
        this.createEditor = createEditor;
        ModeFile = Path.Combine(platform.Folder, "calendar-view");
        RestoreCalendar();
        Add = ReactiveCommand.Create(() => EditTask(null, null, 60));
        EditInterval = ReactiveCommand.Create<TimeSelection>(s => EditTask(s.Item, s.Start, s.Minutes));
        Switch = ReactiveCommand.Create<CalendarMode>(ChangeMode);
        Select = ReactiveCommand.Create<DateTime>(date => {
            day = date;
            if (Month) Refresh(); else ChangeMode(CalendarMode.Day);
        });
        Today = ReactiveCommand.Create(() => { day = DateTime.Today; Refresh(DateTime.Now); });
        Previous = ReactiveCommand.Create(() => Shift(-1));
        Next = ReactiveCommand.Create(() => Shift(1));
        Refresh();
    }

    static string Capital(string s) => char.ToUpper(s[0]) + s[1..];

    void RestoreCalendar()
    {
        try
        {
            if (File.Exists(ModeFile) && Enum.TryParse<CalendarMode>(File.ReadAllText(ModeFile), out var saved)
                && Enum.IsDefined(saved)) mode = saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    void ChangeMode(CalendarMode target)
    {
        if (target != mode)
        {
            mode = target;
            try { File.WriteAllText(ModeFile, mode.ToString()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { host.Toast("Не удалось запомнить вид календаря"); }
        }
        Refresh(reset: true);
    }

    internal static string TimeLabel(Entry e) => e.Untimed ? "Без времени" : $"{e.Local:HH:mm}–{e.LocalEnd:HH:mm}" +
        (e.LocalEnd.Date != e.Local.Date ? " +1" : "");


    void Shift(int direction)
    {
        var date = Month ? day.AddMonths(direction) : day.AddDays(direction * (Week ? 7 : 1));
        if (date.Year is < 1900 or > 9998) return;
        day = date;
        Refresh();
    }

    void EditTask(Entry? task, DateTime? start, int minutes) =>
        host.Dialog = createEditor(task, start, minutes, day, local => {
            var untimed = host.Dialog is TaskEditorViewModel { Untimed: true };
            host.Dialog = null;
            day = local.Date;
            Refresh(untimed ? null : local, reset: untimed);
        });

    public void Refresh(DateTime? focus = null, bool reset = false)
    {
        categories = host.Book.Groups(Kind.Category).ToDictionary(e => e.Id, GroupOption.From);
        Notify(nameof(Month), nameof(Week), nameof(Day), nameof(Compact), nameof(AddLabel));
        if (Month)
        {
            Title = Capital(day.ToString("MMMM yyyy"));
            Period = BuildMonth();
            return;
        }
        var monday = TimeGrid.Monday(day);
        var sunday = monday.AddDays(6);
        Title = Day ? day.ToString("d MMMM yyyy") :
            (monday.Month == sunday.Month ? $"{monday.Day}–{sunday:d MMMM}" : $"{monday:d MMM} – {sunday:d MMM}") +
            (Compact ? "" : $" {sunday.Year}");
        var last = reset ? null : Period as TimelineModel;
        var first = Week ? monday : day;
        var end = first.AddDays(Week ? 7 : 1);
        var tasks = host.Book.Tasks.ToLookup(t => t.Untimed);
        var untimed = tasks[true].Where(t => t.Local >= first && t.Local < end)
            .Select(t => Row(t, false) with { Time = t.Local.ToString("ddd, d MMM") }).ToArray();
        Period = new TimelineModel(first, day, Week, Compact, tasks[false].ToArray(), untimed, categories,
            Enumerable.Range(0, 7).Select(i => Cell(monday.AddDays(i), [])).ToArray(), EditInterval)
        {
            ScrollHour = focus.HasValue ? Math.Max(0, focus.Value.TimeOfDay.TotalHours - 1.5) : last?.ScrollHour,
            WeekOffset = focus.HasValue || last?.Compact != Compact ? null : last.WeekOffset
        };
    }

    DayCell Cell(DateTime date, Entry[] entries) => new(date, Capital(date.ToString("ddd")), date == day,
        date == DateTime.Today, date.Month != day.Month, Compact, Day && Compact, entries.Select(e => new MonthChip(e.Title, e.Done, Category(e))).ToArray(), Select);

    MonthModel BuildMonth()
    {
        var first = new DateTime(day.Year, day.Month, 1);
        var start = first.AddDays(-((int)first.DayOfWeek + 6) % 7);
        var weeks = (int)Math.Ceiling((first.AddMonths(1) - start).TotalDays / 7);
        var tasks = host.Book.Tasks.SelectMany(t => t.LocalEnd.Date > t.Local.Date && t.LocalEnd.TimeOfDay != TimeSpan.Zero
            ? new[] { (t.Local.Date, t), (t.LocalEnd.Date, t) } : [(t.Local.Date, t)]).ToLookup(x => x.Date, x => x.t);

        var cells = Enumerable.Range(0, weeks * 7).Select(i => start.AddDays(i))
            .Select(date => Cell(date, tasks[date].ToArray())).ToArray();
        var agenda = tasks[day].Select(t => Row(t, false)).ToArray();
        var upcoming = host.Book.Tasks.Where(t => !t.Done && t.Local.Date > day).Take(4).Select(t => Row(t, true)).ToArray();
        return new MonthModel(Compact, cells, day.ToString("d MMMM"),
            Capital(day.ToString("dddd")) + (day == DateTime.Today ? "  ·  Сегодня" : ""),
            $"{agenda.Count(t => t.Done)} / {agenda.Length}", agenda, upcoming, Add);
    }

    AgendaItem Row(Entry item, bool future)
    {
        var when = item.Local.Date < day ? $"Со вчера до {item.LocalEnd:HH:mm}" :
            (future ? item.Local.ToString("d MMM · ") : "") + TimeLabel(item);
        return new(item.Title, when + (host.Book.Conflict(item) ? " · Копия" : ""), item.Done, item.Alert != null, Category(item),
            ReactiveCommand.Create(() => EditTask(item, null, 60)),
            ReactiveCommand.Create(() => {
                try { host.Save(item with { Done = !item.Done }); }
                catch (Exception ex) { host.Toast(ex.Message); }
                Refresh();
            }));
    }
}

public record MonthChip(string Title, bool Done, GroupOption? Category);
public record DayCell(DateTime Date, string Label, bool Selected, bool Today, bool Muted, bool Compact,
    bool Vertical, MonthChip[] Entries, ICommand Select)
{
    public bool Weekend => Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
    public bool Dot => Compact && Entries.Length > 0;
    public bool Completed => Entries.All(e => e.Done);
    public IEnumerable<MonthChip> Chips => Entries.Take(2);
    public string More => Entries.Length > 2 ? $"+{Entries.Length - 2}" : "";
}
public record AgendaItem(string Title, string Time, bool Done, bool Alert, GroupOption? Category, ICommand Edit, ICommand Toggle);
public record MonthModel(bool Compact, DayCell[] Cells, string Day, string Weekday, string Progress,
    AgendaItem[] Agenda, AgendaItem[] Upcoming, ICommand Add)
{
    public bool Empty => Agenda.Length == 0;
    public bool HasUpcoming => Upcoming.Length > 0;
    public string[] Weekdays { get; } = ["Пн","Вт","Ср","Чт","Пт","Сб","Вс"];
}
public record TimelineModel(DateTime First, DateTime Selected, bool Weekly, bool Compact, Entry[] Tasks, AgendaItem[] Untimed,
    IReadOnlyDictionary<Guid, GroupOption> Categories, DayCell[] Days, ICommand Edit)
{
    public bool HasUntimed => Untimed.Length > 0;
    public double? ScrollHour { get; set; }
    public double? WeekOffset { get; set; }
    public string Hint => Compact ? "Нажмите для создания · Удерживайте для переноса"
        : "Выделите время или перетащите задачу. Shift + выделение создаёт задачу поверх другой.";
}

public record TimeSelection(Entry? Item, DateTime? Start, int Minutes);

public record TimeCardModel(TimeBlock Slot, bool SingleDay, ICommand Edit, GroupOption? Category)
{
    public bool Categorized => Category != null;
    public TimeSelection Selection => new(Slot.Entry, null, 60);
    public string Time => CalendarViewModel.TimeLabel(Slot.Entry);
    public string Description => $"{Time}  ·  {Slot.Entry.Title}" + (Category == null ? "" : " · " + Category.Title);
    public string DisplayTime => !SingleDay && Slot.Lanes > 1
        ? Slot.Entry.Local.ToString("HH:mm") : Time;
    public bool Short => Slot.To - Slot.From < 37;
    public bool Inline => Short && SingleDay;
}
