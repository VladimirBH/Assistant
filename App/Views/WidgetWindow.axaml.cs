namespace Assistant.Views;

public partial class WidgetWindow : Window
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(1) };
    public WidgetWindow()
    {
        InitializeComponent();
        timer.Tick += (_, _) => (DataContext as WidgetViewModel)?.Update();
        Opened += (_, _) => { (DataContext as WidgetViewModel)?.Update(); timer.Start(); };
        Closed += (_, _) => timer.Stop();
    }
}
