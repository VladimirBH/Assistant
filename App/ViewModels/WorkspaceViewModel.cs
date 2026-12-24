using System.Reactive.Concurrency;
using System.Reactive.Disposables;

namespace Assistant.ViewModels;

public enum Section { Tasks, Calendar, Notes, Drawings, Settings }

public sealed class WorkspaceViewModel : ViewModelBase, IDisposable
{
    readonly CompositeDisposable timers = new();
    public WorkspaceSession Session { get; }
    public TasksViewModel Tasks { get; }
    public CalendarViewModel Calendar { get; }
    public DocumentsViewModel Notes { get; }
    public DocumentsViewModel Drawings { get; }
    public SettingsViewModel Settings { get; }
    public Section Section { get; private set => Set(ref field, value); }
    public bool Compact
    {
        get;
        set
        {
            if (field == value) return;
            Set(ref field, value);
            Session.Compact = value;
            Tasks.Refresh();
            Calendar.Refresh();
            if (Current is DocumentsViewModel documents) documents.Resize();
        }
    }

    public ViewModelBase Current => Section switch
    {
        Section.Tasks => Tasks, Section.Calendar => Calendar, Section.Notes => Notes, Section.Drawings => Drawings, _ => Settings
    };
    public bool IsTasks => Section == Section.Tasks;
    public bool IsCalendar => Section == Section.Calendar;
    public bool IsNotes => Section == Section.Notes;
    public bool IsDrawings => Section == Section.Drawings;
    public bool IsSettings => Section == Section.Settings;
    public ICommand Dismiss => Session.Dismiss;
    public ICommand Navigate { get; }
    public ICommand SaveNow { get; }
    public ICommand Sync { get; }

    public WorkspaceViewModel(WorkspaceSession session, TasksViewModel tasks, CalendarViewModel calendar,
        DocumentsViewModel notes, DocumentsViewModel drawings, SettingsViewModel settings)
    {
        Session = session;
        Tasks = tasks;
        Calendar = calendar;
        Notes = notes;
        Drawings = drawings;
        Settings = settings;
        Session.Reload += Refresh;
        Navigate = ReactiveCommand.Create<Section>(Go);
        SaveNow = ReactiveCommand.Create(() => { if (Flush()) Session.Toast("Сохранено на устройстве"); });
        Sync = ReactiveCommand.CreateFromTask(async () => {
            if (Settings.Connected) await Settings.Synchronize(true);
            else Go(Section.Settings);
        });
    }

    public void Activate(IScheduler ui)
    {
        timers.Clear();
        timers.Add(Session.Edits.Throttle(TimeSpan.FromMilliseconds(650), ui).Subscribe(_ => Flush()));
        timers.Add(Session.Changes.Throttle(TimeSpan.FromSeconds(12), ui).Subscribe(_ => Settings.AutoSync()));
        timers.Add(Session.Messages.Throttle(TimeSpan.FromSeconds(5), ui).Subscribe(_ => Session.Toast(null)));
        timers.Add(Observable.Interval(TimeSpan.FromMinutes(3), ui).Subscribe(_ => Settings.AutoSync()));
        if (Session.Message != null) Session.Toast(Session.Message);
        Session.Schedule();
        Settings.AutoSync();
    }

    public bool Flush() => Session.Flush();

    public void Deactivate()
    {
        Settings.Cancel();
        Flush();
        timers.Clear();
    }

    public void Dispose()
    {
        Deactivate();
        Session.Reload -= Refresh;
        timers.Dispose();
    }

    void Refresh()
    {
        Tasks.Refresh();
        Calendar.Refresh();
        Session.ActiveDocuments?.RefreshAfterSync();
        if (Session.Dialog is TaskEditorViewModel editor) editor.Categories.Refresh();
    }

    public void FromWidget(Guid? revision, bool add)
    {
        if (Session.Dialog != null) return;
        Go(Section.Tasks);
        if (IsTasks) Tasks.OpenWidgetTask(revision, add);
    }

    public void Go(Section section)
    {
        if (!Flush()) return;
        Session.Dialog = null;
        Session.ActiveDocuments?.Close();
        Settings.ClearSecrets();
        Section = section;
        Session.ActiveDocuments = Current as DocumentsViewModel;
        Session.ActiveDocuments?.OpenList();
        if (IsTasks) Tasks.Refresh();
        if (IsCalendar) Calendar.Refresh();
        Notify(nameof(Current), nameof(IsTasks), nameof(IsCalendar), nameof(IsNotes), nameof(IsDrawings), nameof(IsSettings));
    }
}
