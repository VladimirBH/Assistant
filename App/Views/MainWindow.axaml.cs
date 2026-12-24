namespace Assistant.Views;

public partial class MainWindow : Window
{
    WidgetWindow? widget;
    WorkspaceViewModel? model;
    public MainWindow()
    {
        InitializeComponent();
        Opened += (_, _) =>
        {
            if (Content is not Workspace { DataContext: WorkspaceViewModel vm }) return;
            model = vm;
            vm.Tasks.Widget.ShowRequested += ShowWidget;
            vm.Tasks.Widget.ActivateRequested += ActivateTask;
        };
        Closed += (_, _) =>
        {
            widget?.Close();
            if (model == null) return;
            model.Tasks.Widget.ShowRequested -= ShowWidget;
            model.Tasks.Widget.ActivateRequested -= ActivateTask;
            model = null;
        };
    }

    void ShowWidget()
    {
        if (widget == null)
        {
            widget = new WidgetWindow { DataContext = model!.Tasks.Widget };
            widget.Closed += (_, _) => widget = null;
            // Keep the widget visible when the main window is minimized.
            widget.Show();
        }
        if (widget.WindowState == WindowState.Minimized) widget.WindowState = WindowState.Normal;
        widget.Activate();
    }

    void ActivateTask(Guid? revision, bool add)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        model?.FromWidget(revision, add);
    }
}
