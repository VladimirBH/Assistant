namespace Assistant.Views;

public partial class TaskEditorView : UserControl
{
    public TaskEditorView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is TaskEditorViewModel { Details: false }) TaskName.Focus();
        };
        NewSubtask.TextChanged += (_, _) =>
        {
            if (NewSubtask.Text == "")
                Dispatcher.UIThread.Post(() => SubtaskScroll.ScrollToEnd(), DispatcherPriority.Loaded);
        };
    }

    void OnSubtaskKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not TaskEditorViewModel vm) return;
        e.Handled = true;
        if (vm.AddSubtask.CanExecute(null)) vm.AddSubtask.Execute(null);
    }
}
