global using Avalonia;
global using Avalonia.Controls;
global using Avalonia.Layout;
global using Avalonia.Media;
global using Avalonia.Input;
global using Avalonia.Threading;
global using H = Avalonia.Layout.HorizontalAlignment;
global using V = Avalonia.Layout.VerticalAlignment;

namespace Assistant;

internal static class Ui
{
    // Persisted stroke colours always use the light palette, including SVG export.
    internal const string Ink = "#25263C";
    internal static IBrush B(string hex) => Brush.Parse(hex);
    internal static IBrush ThemeBrush(string key)
    {
        var app = Application.Current!;
        return (IBrush)app.FindResource(app.ActualThemeVariant, key)!;
    }

    internal static IBrush PenBrush(string color) => color switch
    {
        Ink => ThemeBrush("InkBrush"),
        "#6151D6" => ThemeBrush("AccentBrush"),
        "#169986" => ThemeBrush("PenGreenBrush"),
        "#EC6159" => ThemeBrush("PenRedBrush"),
        "#F8B338" => ThemeBrush("PenGoldBrush"),
        _ => B(color)
    };

    internal static TextBlock T(string text, double size = 14, string color = "InkBrush", bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = ThemeBrush(color), FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = V.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
    internal static TextBlock Wrap(string text, double size = 14, string color = "MutedBrush")
    {
        var t = T(text, size, color);
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        t.LineHeight = size * 1.48;
        return t;
    }

    internal static Border Box(Control child, string bg = "SurfaceBrush", int radius = 14, double padding = 0, bool outline = false)
        => new() { Child = child, Background = ThemeBrush(bg), CornerRadius = new(radius), Padding = new(padding),
            BorderBrush = ThemeBrush("LineBrush"), BorderThickness = new(outline ? 1 : 0), ClipToBounds = true };

    internal static Control Icon(string id, string color = Ink, int size = 18)
    {
        string path = id switch
        {
            "widget" => "M3 4 H12 V13 H3 Z M16 4 H21 V9 H16 Z M16 13 H21 V20 H16 Z M3 17 H12 V20 H3 Z",
            "tasks" => "M3 6 L5 8 L8 4 M11 6 H21 M3 13 L5 15 L8 11 M11 13 H21 M4 20 H6 M11 20 H21",
            "folder" => "M3 6 Q3 4 5 4 H10 L13 7 H19 Q21 7 21 9 V18 Q21 20 19 20 H5 Q3 20 3 18 Z M3 10 H21",
            "calendar" => "M5 5 H19 Q21 5 21 7 V19 Q21 21 19 21 H5 Q3 21 3 19 V7 Q3 5 5 5 Z M3 10 H21 M8 3 V7 M16 3 V7 M8 14 H10 M14 14 H16 M8 17 H10",
            "notes" => "M6 3 H15 L20 8 V19 Q20 21 18 21 H6 Q4 21 4 19 V5 Q4 3 6 3 Z M14 3 V9 H20 M8 12 H16 M8 16 H14",
            "canvas" => "M12 4 H5 Q3 4 3 6 V19 Q3 21 5 21 H18 Q20 21 20 19 V12 M9 15 L10 11 L18 3 Q19 2 20 3 L21 4 Q22 5 21 6 L13 14 Z M16 5 L19 8",
            "settings" => "M3 7 H6 M10 7 H21 M3 17 H14 M18 17 H21 M6 7 A2 2 0 1 0 10 7 A2 2 0 1 0 6 7 M14 17 A2 2 0 1 0 18 17 A2 2 0 1 0 14 17",
            "cloud" => "M6 18 A4.5 4.5 0 0 1 6 9 A6.5 6.5 0 0 1 18.5 10 A4 4 0 0 1 18 18 Z",
            "sync" => "M4 10 A8 8 0 0 1 18 6 L20 9 M20 4 V9 H15 M20 14 A8 8 0 0 1 6 18 L4 15 M4 20 V15 H9",
            "left" => "M14 6 L8 12 L14 18", "right" => "M10 6 L16 12 L10 18",
            "plus" => "M12 4 V20 M4 12 H20", "close" => "M5 5 L19 19 M5 19 L19 5",
            "check" => "M4 12 L9 17 L20 6",
            "trash" => "M3 6 H21 M9 6 V3 H15 V6 M6 6 L7 21 H17 L18 6 M10 10 V17 M14 10 V17",
            "undo" => "M4 10 L9 5 M4 10 L9 15 M4 10 H14 Q21 10 20 16 Q19 20 14 20",
            "redo" => "M20 10 L15 5 M20 10 L15 15 M20 10 H10 Q3 10 4 16 Q5 20 10 20",
            "erase" => "M3 14 L14 3 L21 10 L10 21 H9 Z M7 10 L14 17 M10 21 H21",
            "export" => "M12 3 V15 M7 10 L12 15 L17 10 M4 15 V21 H20 V15",
            "import" => "M12 15 V3 M7 8 L12 3 L17 8 M4 15 V21 H20 V15",
            "view" => "M2 12 Q12 -2 22 12 Q12 26 2 12 Z M9 12 A3 3 0 1 0 15 12 A3 3 0 1 0 9 12",
            "bell" => "M4 17 H20 Q18 15 18 9 A6 6 0 0 0 6 9 Q6 15 4 17 M10 20 Q12 23 14 20",
            _ => "M12 2 Q13 11 22 12 Q13 13 12 22 Q11 13 2 12 Q11 11 12 2 Z"
        };
        return new Viewbox { Width = size, Height = size, Child = new Canvas {
            Width = 24, Height = 24, Children = {
                new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(path), Stroke = B(color),
                    StrokeThickness = 1.85, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
                    Fill = id == "star" ? B(color) : null }
            }
        }};
    }

}
