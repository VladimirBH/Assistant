using static Assistant.Ui;
using Avalonia.Controls.Documents;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Assistant;

public sealed class MarkdownPresenter : Decorator
{
    public static readonly StyledProperty<string> SourceProperty =
        AvaloniaProperty.Register<MarkdownPresenter, string>(nameof(Source), "");
    public string Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    public MarkdownPresenter() =>
        ActualThemeVariantChanged += (_, _) => Child = MarkdownPreview(Source ?? "");

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) Child = MarkdownPreview(Source ?? "");
    }

    static Control MarkdownPreview(string text)
    {
        var stack = new StackPanel { Spacing = 12 };
        void InlineText(Span parent, ContainerInline? content)
        {
            if (content == null) return;
            foreach (var node in content)
            {
                if (node is ContainerInline children)
                {
                    var span = new Span();
                    if (node is EmphasisInline em)
                    {
                        if (em.DelimiterCount > 1) span.FontWeight = FontWeight.Bold;
                        if (em.DelimiterCount != 2) span.FontStyle = FontStyle.Italic;
                    }
                    if (node is LinkInline) span.Foreground = ThemeBrush("AccentBrush");
                    InlineText(span, children);
                    parent.Inlines.Add(span);
                }
                else if (node is CodeInline code) parent.Inlines.Add(new Run(code.Content) { Background = ThemeBrush("TintBrush") });
                else parent.Inlines.Add(new Run(node is LineBreakInline ? "\n" : node.ToString() ?? ""));
            }
        }
        void Blocks(ContainerBlock blocks, string prefix = "")
        {
            int number = 1;
            foreach (var block in blocks)
            {
                if (block is ContainerBlock nested)
                {
                    var p = block is ListItemBlock ? blocks is ListBlock { IsOrdered: true } ? $"{number++}. " : "•  " :
                        block is QuoteBlock ? "│   " : prefix;
                    Blocks(nested, p);
                }
                else if (block is CodeBlock code) stack.Children.Add(Box(Wrap(code.Lines.ToString(), 14, "InkBrush"), "PanelBrush", 8, 12));
                else if (block is ThematicBreakBlock) stack.Children.Add(new Border { Background = ThemeBrush("LineBrush"), Height = 1 });
                else if (block is LeafBlock leaf)
                {
                    var t = Wrap("", block is HeadingBlock h ? Math.Max(17, 30 - h.Level * 3) : 15, "InkBrush");
                    if (block is HeadingBlock) t.FontWeight = FontWeight.SemiBold;
                    var span = new Span();
                    if (prefix.Length > 0) span.Inlines.Add(new Run(prefix));
                    InlineText(span, leaf.Inline);
                    t.Inlines!.Add(span);
                    stack.Children.Add(t);
                }
            }
        }
        Blocks(Markdown.Parse(text, new MarkdownPipelineBuilder().DisableHtml().Build()));
        return stack;
    }
}
