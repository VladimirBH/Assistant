using static Assistant.Ui;

namespace Assistant;

public sealed class PenSwatch : Border
{
    public static readonly StyledProperty<string> PenColorProperty =
        AvaloniaProperty.Register<PenSwatch, string>(nameof(PenColor), Ink);
    public string PenColor { get => GetValue(PenColorProperty); set => SetValue(PenColorProperty, value); }

    public PenSwatch()
    {
        AttachedToVisualTree += (_, _) => Refresh();
        ActualThemeVariantChanged += (_, _) => Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PenColorProperty) Refresh();
    }

    void Refresh()
    {
        Background = PenBrush(PenColor ?? Ink);
        if (Child is Glyph glyph && Background is ISolidColorBrush brush)
        {
            var c = brush.Color;
            glyph.Foreground = c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 150 ? B(Ink) : Brushes.White;
        }
    }
}
