namespace Assistant.ViewModels;

public record GroupOption(Guid? Id, string Title, string? Color = null, bool All = false)
{
    public IBrush? Brush => Color == null ? null : Ui.B(Color);
    public bool Colored => Color != null;
    public static GroupOption From(Entry group) => new(group.Id, group.Title, group.Color);
}

public delegate GroupPickerViewModel CreateGroupPicker(Kind kind, bool filter, Guid? id, Action changed);
public delegate GroupEditorViewModel CreateGroupEditor(Kind kind, Entry? item, Action<Entry> saved, Action cancel);

public sealed class GroupPickerViewModel : ViewModelBase
{
    readonly WorkspaceSession host;
    readonly CreateGroupEditor editor;
    readonly Kind kind;
    readonly bool filter;
    readonly Action changed;
    bool refreshing;
    public bool Folder => kind == Kind.Folder;
    public string AddLabel => Folder ? "Новая папка" : "Новая категория";
    public bool Editable => !Folder && Selected.Id != null;
    public GroupOption[] Options { get; private set => Set(ref field, value); } = [];
    public GroupOption Selected
    {
        get;
        set
        {
            if (value == null || value == field || !Options.Contains(value)) return;
            Set(ref field, value);
            if (refreshing) return;
            Notify(nameof(Editable));
            changed();
        }
    } = null!;
    public ICommand Add { get; }
    public ICommand Edit { get; }

    public GroupPickerViewModel(WorkspaceSession host, CreateGroupEditor editor, Kind kind, bool filter,
        Guid? id, Action changed)
    {
        this.host = host;
        this.editor = editor;
        this.kind = kind;
        this.filter = filter;
        this.changed = changed;
        Add = ReactiveCommand.Create(() => Show(null));
        Edit = ReactiveCommand.Create(() => {
            if (host.Book.Groups(kind).FirstOrDefault(x => x.Id == Selected.Id) is { } group) Show(group);
        });
        Reload(id, filter && id == null);
    }

    internal void Reset() => Reload(null, filter);
    internal void Refresh() => Reload(Selected.Id, Selected.All);
    internal void Select(Guid? id) => Reload(id, false);

    void Reload(Guid? id, bool all)
    {
        var items = new List<GroupOption>();
        if (filter) items.Add(new(null, Folder ? "Все заметки" : "Все категории", All: true));
        items.Add(new(null, Folder ? "Без папки" : "Без категории"));
        items.AddRange(host.Book.Groups(kind).Select(GroupOption.From));
        var target = items.FirstOrDefault(x => x.Id == id && x.All == all) ?? items[0];
        refreshing = true;
        try
        {
            if (!Options.SequenceEqual(items)) Options = items.ToArray();
            // The ComboBox clears selection as ItemsSource is replaced.
            Selected = target;
        }
        finally { refreshing = false; }
        Notify(nameof(Selected), nameof(Editable));
    }

    void Show(Entry? group)
    {
        if (!host.Flush()) return;
        var previous = host.Dialog;
        host.Dialog = editor(kind, group, saved => {
            host.Dialog = previous;
            host.RefreshViews();
            Select(saved.Id);
            changed();
        }, () => host.Dialog = previous);
    }
}
