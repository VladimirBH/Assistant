namespace Assistant;

public partial class Workspace : UserControl
{
    public Workspace()
    {
        InitializeComponent();
        SizeChanged += (_, e) => { if (Model != null) Model.Compact = e.NewSize.Width < 930; };
        AttachedToVisualTree += (_, _) =>
        {
            top = TopLevel.GetTopLevel(this);
            top?.AddHandler(KeyDownEvent, OnShortcut, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            Model?.Activate(new System.Reactive.Concurrency.SynchronizationContextScheduler(
                SynchronizationContext.Current ?? new AvaloniaSynchronizationContext()));
        };
        DetachedFromVisualTree += (_, _) =>
        {
            top?.RemoveHandler(KeyDownEvent, OnShortcut);
            top = null;
            Model?.Deactivate();
        };
    }

    TopLevel? top;

    void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (Model is not { } vm) return;
        var command = e.Key switch
        {
            Key.Escape when vm.Session.Dialog != null => vm.Dismiss,
            Key.S when e.KeyModifiers.HasFlag(KeyModifiers.Control) => vm.SaveNow,
            _ => null
        };
        if (command?.CanExecute(null) != true) return;
        command.Execute(null);
        e.Handled = true;
    }

    WorkspaceViewModel? Model => DataContext as WorkspaceViewModel;
    public bool Flush() => Model?.Flush() ?? true;
}
