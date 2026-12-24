using static Assistant.Ui;
namespace Assistant.Views;

public partial class TimelineView : UserControl
{
    bool ready;

    public TimelineView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => RenderBoard();
        BoardScroll.ScrollChanged += (_, change) =>
        {
            // Android can report a temporary viewport before the bottom navigation is arranged.
            // Recenter only for width changes. Ordinary swipes must preserve their own offset.
            if (ready && change.ViewportDelta.X != 0 && DataContext is TimelineModel { Weekly: true } vm)
                BoardScroll.Offset = new(CenterDay(vm), BoardScroll.Offset.Y);
            Align();
        };
        ActualThemeVariantChanged += (_, _) =>
        {
            foreach (var label in Ruler.Children.OfType<TextBlock>()) label.Foreground = ThemeBrush("MutedBrush");
        };
    }

    void RenderBoard()
    {
        ready = false;
        BoardScroll.LayoutUpdated -= InitializeOffset;
        if (DataContext is not TimelineModel vm) { BoardScroll.Content = null; return; }
        Sheet.ColumnDefinitions = new(vm.Compact ? "48,*" : "64,*");
        Grid.SetColumn(DayHeader, vm.Weekly ? 1 : 0);
        Grid.SetColumnSpan(DayHeader, vm.Weekly ? 1 : 2);
        Days.HorizontalAlignment = vm.Weekly ? H.Left : H.Stretch;
        Days.Width = double.NaN;
        Ruler.Height = TimeBoard.FullHeight;
        Ruler.Children.Clear();
        for (int i = 0; i < 24; i++)
        {
            var label = T($"{i:00}:00", vm.Compact ? 11 : 12, "MutedBrush");
            Canvas.SetLeft(label, vm.Compact ? 6 : 12);
            Canvas.SetTop(label, i == 0 ? 2 : i * TimeBoard.Hour - 8);
            Ruler.Children.Add(label);
        }
        var board = new TimeBoard(vm.First, vm.Weekly ? 7 : 1, vm.Tasks, vm.Edit, vm.Categories) { Name = "TimeBoard" };
        if (vm.Weekly) board.SizeChanged += (_, e) => Days.Width = e.NewSize.Width;
        BoardScroll.HorizontalScrollBarVisibility = vm.Weekly ? Avalonia.Controls.Primitives.ScrollBarVisibility.Auto :
            Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        BoardScroll.Content = board;
        BoardScroll.LayoutUpdated += InitializeOffset;
    }

    void Align()
    {
        ((TranslateTransform)Ruler.RenderTransform!).Y = -BoardScroll.Offset.Y;
        ((TranslateTransform)Days.RenderTransform!).X = -BoardScroll.Offset.X;
        if (!ready || DataContext is not TimelineModel vm) return;
        vm.ScrollHour = BoardScroll.Offset.Y / TimeBoard.Hour;
        if (vm.Weekly) vm.WeekOffset = BoardScroll.Offset.X;
    }

    double CenterDay(TimelineModel vm)
    {
        var middle = ((vm.Selected - vm.First).Days + 0.5) * BoardScroll.Extent.Width / 7;
        return Math.Max(0, middle - BoardScroll.Viewport.Width / 2);
    }

    void InitializeOffset(object? sender, EventArgs e)
    {
        if (BoardScroll.Viewport.Width < 80 || BoardScroll.Viewport.Height <= 0 || BoardScroll.Extent.Height < TimeBoard.FullHeight - 1 ||
            BoardScroll.Content is not TimeBoard || DataContext is not TimelineModel vm) return;
        BoardScroll.LayoutUpdated -= InitializeOffset;
        var firstSlot = vm.Tasks.Where(x => x.Local.Date >= vm.First && x.Local.Date < vm.First.AddDays(vm.Weekly ? 7 : 1))
            .Select(x => x.Local.TimeOfDay.TotalHours).DefaultIfEmpty(9).Min();
        if (!vm.Weekly && vm.Tasks.Any(x => x.Local < vm.Selected && x.LocalEnd > vm.Selected)) firstSlot = 0;
        var y = vm.ScrollHour * TimeBoard.Hour ?? Math.Max(0, (firstSlot - 1) * TimeBoard.Hour - 12);
        BoardScroll.Offset = new(vm.Weekly ? vm.WeekOffset ?? CenterDay(vm) : 0, y);
        ready = true;
        Align();
    }
}
