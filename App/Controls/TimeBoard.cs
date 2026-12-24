using static Assistant.Ui;
using Avalonia.Interactivity;


namespace Assistant;

internal sealed class TimeBoard : Panel
{
    internal const double Hour = 76;
    internal const double FullHeight = Hour * 24;
    const double Unit = Hour / 60;
    const int MinMinutes = 15;

    sealed class Paper(Action<DrawingContext> draw) : Control
    {
        public override void Render(DrawingContext dc) => draw(dc);
    }
    readonly Paper paper, marker;
    readonly DateTime first;
    readonly int count;
    readonly ICommand edit;
    readonly List<(int Day, TimeBlock Slot, Control Card)> cards = [];
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(1) };
    readonly Border ghost = Box(T(""), "GhostBrush", 7, 4, true);
    IPointer? touch;
    IPointer? tracking;
    Point origin;
    Entry? moving;
    double grabMinute;
    bool dragging;

    internal TimeBoard(DateTime first, int count, Entry[] tasks, ICommand edit, IReadOnlyDictionary<Guid, GroupOption> categories)
    {
        this.first = first;
        this.count = count;
        this.edit = edit;
        Height = FullHeight;
        MinWidth = count == 7 ? 7 * 110 : 160;
        ClipToBounds = true;
        paper = new Paper(DrawRules) { IsHitTestVisible = false };
        Children.Add(paper);
        for (int i = 0; i < count; i++)
        {
            foreach (var slot in TimeGrid.Layout(tasks, first.AddDays(i), MinMinutes))
            {
                var card = new Views.TimeCard { DataContext = new TimeCardModel(slot, count == 1, edit,
                    categories.GetValueOrDefault(slot.Entry.CategoryId ?? Guid.Empty)) };
                Children.Add(card);
                cards.Add((i, slot, card));
            }
        }
        marker = new Paper(DrawNow) { IsHitTestVisible = false };
        Children.Add(marker);
        ApplyPalette();
        ActualThemeVariantChanged += (_, _) => ApplyPalette();
        ghost.IsHitTestVisible = ghost.IsVisible = false;
        Children.Add(ghost);
        timer.Tick += (_, _) => marker.InvalidateVisual();
        AttachedToVisualTree += (_, _) => timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
        AddHandler(PointerPressedEvent, Press, RoutingStrategies.Tunnel);
        // A short swipe still belongs to the ScrollViewer. Holding picks up a task or starts a range.
        Holding += (_, args) =>
        {
            if (args.HoldingState != HoldingState.Started || args.PointerType == PointerType.Mouse ||
                touch == null || tracking != null) return;
            Begin(touch, false);
            Preview(origin);
            args.Handled = true;
        };
        Tapped += (_, args) =>
        {
            if (args.Pointer.Type == PointerType.Mouse || CardAt(args.GetPosition(this)) != null) return;
            edit.Execute(new TimeSelection(null, SlotStart(args.GetPosition(this)), 60));
            args.Handled = true;
        };
    }

    void ApplyPalette()
    {
        Background = ThemeBrush("SurfaceBrush");
        ghost.Background = ThemeBrush("GhostBrush");
        ghost.BorderBrush = ThemeBrush("AccentBrush");
        paper.InvalidateVisual();
        marker.InvalidateVisual();
    }

    Rect Area(int day, TimeBlock slot, double width)
    {
        double laneWidth = width / count / slot.Lanes;
        double height = Math.Max(MinMinutes, slot.To - slot.From) * Unit - 2;
        return new Rect(width * day / count + slot.Lane * laneWidth + 2,
            Math.Min(slot.From * Unit + 1, FullHeight - height), Math.Max(1, laneWidth - 4), height);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        paper.Measure(availableSize);
        marker.Measure(availableSize);
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinWidth;
        foreach (var (index, slot, card) in cards) card.Measure(Area(index, slot, width).Size);
        ghost.Measure(new Size(width / count, FullHeight));
        return new Size(MinWidth, FullHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        paper.Arrange(new Rect(finalSize));
        marker.Arrange(new Rect(finalSize));
        foreach (var (index, slot, card) in cards) card.Arrange(Area(index, slot, finalSize.Width));
        if (ghost.IsVisible) ghost.Arrange(ghostBounds);
        return finalSize;
    }

    void DrawRules(DrawingContext dc)
    {
        var w = Bounds.Width / count;
        var rule = new Pen(ThemeBrush("LineBrush"));
        var half = new Pen(ThemeBrush("HalfHourBrush"), 1, new DashStyle([4, 5], 0));
        var now = DateTime.Now;
        for (int d = 0; d < count; d++)
        {
            var date = first.AddDays(d);
            if (date == now.Date || date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                dc.FillRectangle(ThemeBrush(date == now.Date ? "TodayBrush" : "WeekendBrush"), new(d * w, 0, w, FullHeight));
            if (d > 0) dc.DrawLine(rule, new(d * w, 0), new(d * w, FullHeight));
        }
        for (int i = 1; i < 96; i += 2)
        {
            var y = i * Hour / 4;
            for (int d = 0; d < count; d++)
                dc.DrawLine(rule, new(d * w, y), new(d * w + 6, y));
        }
        for (int i = 0; i < 48; i++)
        {
            var y = i * Hour / 2;
            dc.DrawLine(i % 2 == 0 ? rule : half, new(0, y), new(Bounds.Width, y));
        }
    }

    void DrawNow(DrawingContext dc)
    {
        var now = DateTime.Now;
        var w = Bounds.Width / count;
        var index = (now.Date - first).Days;
        if (index >= 0 && index < count)
        {
            var y = now.TimeOfDay.TotalMinutes * Unit;
            var color = ThemeBrush("NowBrush");
            dc.DrawLine(new Pen(color, 1.6), new(w * index, y), new(w * (index + 1), y));
            dc.DrawEllipse(color, null, new(index * w + 4, y), 4, 4);
        }
    }

    Entry? CardAt(Point p) => cards.FirstOrDefault(x => x.Card.Bounds.Contains(p)).Slot?.Entry;
    int Column(Point p) => Math.Clamp((int)(p.X * count / Bounds.Width), 0, count - 1);
    DateTime SlotStart(Point p) => first.AddDays(Column(p)).AddMinutes(Math.Clamp((int)(p.Y / Unit / 15) * 15, 0, 1425));
    Rect ghostBounds;

    void Press(object? sender, PointerPressedEventArgs e)
    {
        if (tracking != null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        origin = e.GetPosition(this);
        if (e.Pointer.Type != PointerType.Mouse)
        {
            touch = e.Pointer;
            return;
        }
        Begin(e.Pointer, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        e.Handled = true;
    }

    void Begin(IPointer pointer, bool forceNew)
    {
        moving = forceNew ? null : CardAt(origin);
        // Keep the offset from the true start, even on the next day's continuation.
        var date = first.AddDays(Column(origin));
        grabMinute = moving == null ? 0 : origin.Y / Unit - (moving.Local - date).TotalMinutes;
        tracking = pointer;
        pointer.Capture(this);
    }

    (DateTime Start, int Length) Range(Point p)
    {
        var date = first.AddDays(Column(p));
        if (moving != null)
        {
            var start = TimeGrid.MoveStart(date, p.Y / Unit, grabMinute, moving.Local.Date < first.AddDays(Column(origin)));
            return (start, moving.DurationMinutes);
        }
        var anchor = SlotStart(origin);
        return dragging ? TimeGrid.SelectRange(anchor, date, p.Y / Unit) : (anchor, 60);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (tracking != e.Pointer) return;
        e.PreventGestureRecognition();
        var p = e.GetPosition(this);
        if (!dragging && ((Vector)(p - origin)).Length < 5) return;
        dragging = true;
        Preview(p);
        e.Handled = true;
    }

    void Preview(Point p)
    {
        var (start, minutes) = Range(p);
        var end = start.AddMinutes(minutes);
        var width = Bounds.Width / count;
        var date = first.AddDays(Column(p));
        if (date < start.Date || date >= end) date = start.Date;
        var top = Math.Max(0, (start - date).TotalMinutes);
        var bottom = Math.Min(1440, (end - date).TotalMinutes);
        ghostBounds = new Rect((date - first).Days * width + 2, top * Unit,
            width - 4, Math.Max(21, (bottom - top) * Unit));
        var suffix = end.Date != start.Date ? " +1" : "";
        ghost.Child = T($"{start:HH:mm} – {end:HH:mm}{suffix}", 12, "TaskInkBrush", true);
        ghost.IsVisible = true;
        InvalidateArrange();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (touch == e.Pointer) touch = null;
        if (tracking != e.Pointer) return;
        e.PreventGestureRecognition();
        var pos = e.GetPosition(this);
        var range = Range(pos);
        var item = moving;
        bool openExisting = item != null && !dragging;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (!new Rect(Bounds.Size).Contains(pos)) return;
        edit.Execute(new TimeSelection(item, openExisting ? null : range.Start, range.Length));
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (tracking != e.Pointer) return;
        tracking = null;
        moving = null;
        ghost.IsVisible = dragging = false;
    }
}
