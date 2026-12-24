using System.Reactive.Subjects;

namespace Assistant.ViewModels;

// Shared by the pages within one window. No page needs to resolve its parent.
public sealed class WorkspaceSession : ViewModelBase, IDisposable
{
    readonly IPlatform platform;
    readonly CreateConfirmation confirm;
    readonly Subject<bool> edits = new(), changes = new(), messages = new();
    bool disposed;
    internal IObservable<bool> Edits => edits;
    internal IObservable<bool> Changes => changes;
    internal IObservable<bool> Messages => messages;
    internal event Action? Reload;
    internal Notebook Book { get; }
    internal DocumentsViewModel? ActiveDocuments { get; set; }
    internal bool Compact { get; set; }
    public ViewModelBase? Dialog { get; internal set => Set(ref field, value); }
    public string? Message { get; private set => Set(ref field, value); }
    public ICommand Dismiss { get; }

    public WorkspaceSession(IPlatform platform, Notebook book, CreateConfirmation confirm)
    {
        this.platform = platform;
        this.confirm = confirm;
        Book = book;
        Dismiss = ReactiveCommand.Create(() => {
            if (Dialog is GroupEditorViewModel group) group.Cancel.Execute(null);
            else Dialog = null;
        });
    }

    internal void Toast(string? message)
    {
        if (disposed) return;
        Message = message;
        if (message != null) messages.OnNext(true);
    }

    internal void MarkDirty() => edits.OnNext(true);
    internal bool Flush() => ActiveDocuments?.Flush() ?? true;

    internal void Schedule()
    {
        try { platform.Schedule(Book.Tasks); }
        catch { Toast("Не удалось запланировать напоминания. Проверьте разрешения."); }
    }

    internal Entry Save(Entry edit)
    {
        var result = Book.Save(edit);
        if (result.Kind is Kind.Task or Kind.Category) Schedule();
        changes.OnNext(true);
        return result;
    }

    internal void RefreshViews() => Reload?.Invoke();

    internal void RefreshAfterSync()
    {
        Schedule();
        Reload?.Invoke();
        if (Dialog != null) Toast("Получены изменения с другого устройства.");
    }

    internal void AskDelete(Entry entry) => Dialog = confirm(entry.Title, () =>
    {
        try
        {
            Save(entry with { Deleted = true, Body = "", Description = "", Subtasks = [], Strokes = [] });
            Dialog = null;
            Reload?.Invoke();
        }
        catch (Exception ex) { Toast("Не удалось удалить запись. " + ex.Message); }
    }, Dismiss);

    public void Dispose()
    {
        disposed = true;
        edits.Dispose();
        changes.Dispose();
        messages.Dispose();
    }
}

public delegate ConfirmationViewModel CreateConfirmation(string title, Action delete, ICommand cancel);

public sealed class ConfirmationViewModel(string title, Action delete, ICommand cancel) : ViewModelBase
{
    public string Title => title;
    public ICommand Delete { get; } = ReactiveCommand.Create(delete);
    public ICommand Cancel => cancel;
}
