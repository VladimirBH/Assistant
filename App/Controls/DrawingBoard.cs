using static Assistant.Ui;
namespace Assistant;

public sealed class DrawingBoard : Control
{
    const double W = 1000, Ht = 800;
    IPointer? pointer;
    readonly List<Stroke> Lines = [];
    public static readonly StyledProperty<Stroke[]> StrokesProperty =
        AvaloniaProperty.Register<DrawingBoard, Stroke[]>(nameof(Strokes), []);
    public static readonly StyledProperty<string> ColorProperty =
        AvaloniaProperty.Register<DrawingBoard, string>(nameof(Color), Ink);
    public static readonly StyledProperty<bool> ErasingProperty =
        AvaloniaProperty.Register<DrawingBoard, bool>(nameof(Erasing));
    public Stroke[] Strokes { get => GetValue(StrokesProperty); set => SetValue(StrokesProperty, value); }
    public string Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public bool Erasing { get => GetValue(ErasingProperty); set => SetValue(ErasingProperty, value); }

    public DrawingBoard()
    {
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != StrokesProperty) return;
        var active = pointer;
        pointer = null;
        active?.Capture(null);
        Lines.Clear();
        Lines.AddRange(Strokes ?? []);
        InvalidateVisual();
    }

    double Scale => Math.Min(Bounds.Width / W, Bounds.Height / Ht);
    double X => (Bounds.Width - W * Scale) / 2;
    double Y => (Bounds.Height - Ht * Scale) / 2;
    Point Screen(Dot p) => new(X + p.X * Scale, Y + p.Y * Scale);
    Dot Logical(Point p) => new(Math.Clamp((p.X - X) / Scale, 0, W), Math.Clamp((p.Y - Y) / Scale, 0, Ht));

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        if (Scale <= 0) return;
        dc.FillRectangle(ThemeBrush("SurfaceBrush"), new Rect(X, Y, W * Scale, Ht * Scale));
        var grid = ThemeBrush("GridDotBrush");
        for (int i = 20; i < W; i += 32)
            for (int j = 20; j < Ht; j += 32)
                dc.DrawEllipse(grid, null, Screen(new(i, j)), 1, 1);
        foreach (var line in Lines)
        {
            var pen = new Pen(PenBrush(line.Color), line.Width * Scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var first = Screen(line.Points[0]);
            if (line.Points.Count == 1) dc.DrawEllipse(pen.Brush, null, first, pen.Thickness / 2, pen.Thickness / 2);
            else
            {
                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    ctx.BeginFigure(first, false);
                    for (int i = 1; i < line.Points.Count; i++) ctx.LineTo(Screen(line.Points[i]));
                    ctx.EndFigure(false);
                }
                dc.DrawGeometry(null, pen, geometry);
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (pointer != null || Scale <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var pos = e.GetPosition(this);
        if (!new Rect(X, Y, W * Scale, Ht * Scale).Contains(pos)) return;
        pointer = e.Pointer; pointer.Capture(this);
        if (!Erasing) Lines.Add(new Stroke(Color, 5, []));
        Add(e);
    }
    protected override void OnPointerMoved(PointerEventArgs e) { if (pointer == e.Pointer) Add(e); }
    void Add(PointerEventArgs e)
    {
        var p = Logical(e.GetPosition(this));
        if (Erasing)
        {
            var radius = 12 / Scale;
            Lines.RemoveAll(l => Hits(l.Points, p, radius));
        }
        else
        {
            var points = Lines[^1].Points;
            if (points.Count == 0 || p != points[^1]) points.Add(p);
        }
        InvalidateVisual(); e.Handled = true;
    }

    static bool Hits(List<Dot> pts, Dot p, double radius)
    {
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[Math.Max(i - 1, 0)]; var b = pts[i];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / Math.Max(.0001, dx * dx + dy * dy), 0, 1);
            if (Math.Pow(a.X + t * dx - p.X, 2) + Math.Pow(a.Y + t * dy - p.Y, 2) <= radius * radius) return true;
        }
        return false;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer != e.Pointer) return;
        Add(e); pointer.Capture(null); Finish();
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (pointer == e.Pointer) Finish();
    }
    void Finish()
    {
        if (pointer == null) return;
        pointer = null;
        if (!Lines.SequenceEqual(Strokes)) SetCurrentValue(StrokesProperty, Lines.ToArray());
    }
}
