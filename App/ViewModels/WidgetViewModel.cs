namespace Assistant.ViewModels;

public record WidgetRow(WidgetItem Item, IBrush Brush, ICommand Complete, ICommand Edit);

public sealed class WidgetViewModel : ViewModelBase, IDisposable
{
    readonly WorkspaceSession host;
    readonly IDisposable changed;
    public WidgetRow[] Rows { get; private set => Set(ref field, value); } = [];
    public bool Empty => Rows.Length == 0;
    public bool Pinned { get; set => Set(ref field, value); } = true;
    public string Today => DateTime.Today.ToString("d MMMM");
    public ICommand Show { get; }
    public ICommand Open { get; }
    public ICommand Add { get; }
    internal event Action? ShowRequested;
    internal event Action<Guid?, bool>? ActivateRequested;

    public WidgetViewModel(WorkspaceSession host, IPlatform platform)
    {
        this.host = host;
        Show = ReactiveCommand.Create(() => {
            if (ShowRequested != null) { ShowRequested(); return; }
            try
            {
                if (!platform.RequestWidget()) host.Toast("Удерживайте главный экран и выберите «Виджеты» → Assistant.");
            }
            catch { host.Toast("Добавьте Assistant через меню виджетов главного экрана."); }
        });
        Open = ReactiveCommand.Create(() => ActivateRequested?.Invoke(null, false));
        Add = ReactiveCommand.Create(() => ActivateRequested?.Invoke(null, true));
        host.Reload += Update;
        changed = host.Changes.Subscribe(_ => Update());
        Update();
    }

    internal void Update()
    {
        // Android renders its own native collection without desktop commands.
        if (OperatingSystem.IsAndroid()) return;
        Rows = WidgetAgenda.Read(host.Book, DateTime.Now).Select(item => new WidgetRow(
            item, Ui.B(item.Color), ReactiveCommand.Create(() => Complete(item.Revision)),
            ReactiveCommand.Create(() => ActivateRequested?.Invoke(item.Revision, false)))).ToArray();
        Notify(nameof(Empty), nameof(Today));
    }

    void Complete(Guid revision)
    {
        var task = host.Book.Tasks.FirstOrDefault(e => e.Revision == revision);
        if (task == null || host.Dialog != null || !host.Flush()) { Open.Execute(null); return; }
        try { host.Save(task with { Done = true }); host.RefreshViews(); }
        catch (Exception ex) { host.Toast(ex.Message); Open.Execute(null); }
    }

    public void Dispose()
    {
        host.Reload -= Update;
        changed.Dispose();
    }
}
