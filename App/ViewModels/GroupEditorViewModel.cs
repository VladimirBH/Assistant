namespace Assistant.ViewModels;

public record Swatch(IBrush Brush, bool Selected, ICommand Choose);

public sealed class GroupEditorViewModel : ViewModelBase
{
    static readonly string[] palette = ["#7764E8", "#3B82E7", "#179FAD", "#26A475", "#E6A02C", "#EF7548", "#E45571", "#C361CB"];
    public bool Category { get; }
    public string Caption { get; }
    public string Name { get; set => Set(ref field, value ?? ""); }
    public string Color
    {
        get;
        set
        {
            Set(ref field, value ?? "");
            Notify(nameof(Colors), nameof(Preview));
        }
    }
    public IBrush Preview => Snapshot.ValidColor(Color) ? Ui.B(Color) : Brushes.Transparent;
    public Swatch[] Colors => palette.Select(c => new Swatch(Ui.B(c),
        c.Equals(Color, StringComparison.OrdinalIgnoreCase), ReactiveCommand.Create(() => { Color = c; }))).ToArray();
    public string? Error { get; private set => Set(ref field, value); }
    public ICommand Save { get; }
    public ICommand Cancel { get; }

    public GroupEditorViewModel(WorkspaceSession host, Kind kind, Entry? item, Action<Entry> saved, Action cancel)
    {
        Category = kind == Kind.Category;
        Caption = !Category ? "Новая папка" : item == null ? "Новая категория" : "Изменить категорию";
        Name = item?.Title ?? "";
        Color = item?.Color ?? palette[0];
        Cancel = ReactiveCommand.Create(cancel);
        Save = ReactiveCommand.Create(() => {
            var title = Name.Trim();
            if (title.Length is < 1 or > 48 || title.Any(char.IsControl))
            { Error = "Введите название от 1 до 48 символов."; return; }
            var reserved = Category ? new[] { "Без категории", "Все категории" } : ["Без папки", "Все заметки"];
            if (reserved.Contains(title, StringComparer.OrdinalIgnoreCase) || host.Book.Groups(kind)
                .Any(e => e.Id != item?.Id && title.Equals(e.Title, StringComparison.OrdinalIgnoreCase)))
            { Error = "Такое название уже есть."; return; }
            if (Category && !Snapshot.ValidColor(Color.Trim()))
            { Error = "Укажите цвет в формате #RRGGBB."; return; }
            try
            {
                var group = host.Save((item ?? new Entry(kind, title)) with {
                    Title = title, Color = Category ? Color.Trim().ToUpperInvariant() : null });
                saved(group);
            }
            catch (Exception ex) { Error = ex.Message; }
        });
    }
}
