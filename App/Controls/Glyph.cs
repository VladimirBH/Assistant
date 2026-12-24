using static Assistant.Ui;
namespace Assistant;

public sealed class Glyph : ContentControl
{
    public static readonly StyledProperty<string> KindProperty = AvaloniaProperty.Register<Glyph, string>(nameof(Kind), "star");
    public static readonly StyledProperty<int> SizeProperty = AvaloniaProperty.Register<Glyph, int>(nameof(Size), 18);
    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public int Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    protected override Type StyleKeyOverride => typeof(ContentControl);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty || change.Property == SizeProperty || change.Property == ForegroundProperty)
            Content = Icon(Kind, (Foreground as ISolidColorBrush)?.Color.ToString() ?? Ink, Size);
    }
}
