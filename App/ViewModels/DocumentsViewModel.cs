namespace Assistant.ViewModels;

public record DocumentItem(string Title, string Caption, bool Selected, ICommand Open);

public sealed class DocumentsViewModel : ViewModelBase, IDisposable
{
    readonly WorkspaceSession host;
    readonly CreateEditor createEditor;
    readonly IDisposable searchSubscription;
    readonly Kind kind;
    public GroupPickerViewModel? Folders { get; }
    public bool Notes => kind == Kind.Note;
    public bool Compact => host.Compact;
    public bool ShowList => !Compact || Editor == null;
    public bool ShowEmpty => !Compact && Editor == null;
    public string Heading => Notes ? "Заметки" : "Холсты";
    public string NewLabel => Notes ? "Новая заметка" : "Новый холст";
    public string Intro => Notes ? "Первая заметка" : "Чистый холст";
    public string StartLabel => Notes ? "Создать заметку" : "Начать рисовать";
    public string? EmptyMessage => Items.Length != 0 ? null : Search.Length > 0 ? "Ничего не найдено" :
        Notes ? "Здесь появятся ваши заметки" : "Здесь появятся ваши рисунки";
    public string Search { get; set => Set(ref field, value ?? ""); } = "";
    public DocumentItem[] Items { get; private set => Set(ref field, value); } = [];
    public EditorViewModel? Editor { get; private set => Set(ref field, value); }
    public ICommand Create { get; }
    public ICommand Import { get; }
    public ICommand Back { get; }

    public DocumentsViewModel(WorkspaceSession host, IUserFiles files, CreateEditor createEditor, CreateGroupPicker picker, Kind kind)
    {
        this.host = host;
        this.kind = kind;
        this.createEditor = createEditor;
        if (Notes) Folders = picker(Kind.Folder, true, null, ChangeFolder);
        searchSubscription = this.WhenAnyValue(x => x.Search).DistinctUntilChanged().Subscribe(_ => Filter());
        Create = ReactiveCommand.Create(() => {
            try
            {
                if (!Flush()) return;
                Search = "";
                Open(host.Save(new Entry(kind, Notes ? "Без названия" : NewLabel) { FolderId = Folders?.Selected.Id }));
            }
            catch (Exception ex) { host.Toast(ex.Message); }
        });
        Import = ReactiveCommand.CreateFromTask(async () => {
            try
            {
                if (await files.ImportNote() is { } entry && host.ActiveDocuments == this && Flush())
                {
                    Search = "";
                    Open(host.Save(entry with { FolderId = Folders?.Selected.Id }));
                }
            }
            catch { host.Toast("Не удалось импортировать файл"); }
        });
        Back = ReactiveCommand.Create(() => { if (Flush()) OpenList(); });
    }

    IEnumerable<Entry> Active => host.Book.Active.Where(e => e.Kind == kind &&
        (Folders == null || Folders.Selected.All || e.FolderId == Folders.Selected.Id));

    void ChangeFolder()
    {
        if (!Flush()) { Folders!.Reset(); Filter(); return; }
        Search = "";
        OpenList();
    }

    internal void Moved(Guid? id)
    {
        if (!Folders!.Selected.All) Folders.Select(id);
        Search = "";
        Filter();
    }

    public void OpenList()
    {
        Folders?.Refresh();
        Open(Compact ? null : Active.FirstOrDefault());
    }
    public void Close()
    {
        Editor?.Dispose();
        Editor = null;
        Search = "";
        Items = [];
    }

    public void Dispose()
    {
        searchSubscription.Dispose();
        Editor?.Dispose();
    }
    public bool Flush() => Editor?.Flush() ?? true;

    public void Resize()
    {
        if (Editor == null && !Compact) OpenList();
        Editor?.Resize();
        Notify(nameof(Compact), nameof(ShowList), nameof(ShowEmpty));
    }

    public void RefreshAfterSync()
    {
        Folders?.Refresh();
        if (Editor is { } editor && Active.Any(e => e.Revision == editor.Entry.Revision))
        {
            editor.Folders?.Refresh();
            Filter();
        }
        else OpenList();
    }

    void Open(Entry? entry)
    {
        Editor?.Dispose();
        Editor = entry == null ? null : createEditor(this, entry);
        Notify(nameof(Compact), nameof(ShowList), nameof(ShowEmpty));
        Filter();
    }

    internal void Filter()
    {
        var names = Folders?.Options.Where(x => x.Id != null).ToDictionary(x => x.Id!.Value, x => x.Title);
        Items = Active.Where(e => e.Title.Contains(Search, StringComparison.OrdinalIgnoreCase) ||
                e.Body.Contains(Search, StringComparison.OrdinalIgnoreCase))
            .Select(e => new DocumentItem(e.Title, e.Modified.LocalDateTime.ToString("d MMM · HH:mm") +
                (host.Book.Conflict(e) ? " · Конфликт" : "") +
                (Folders?.Selected.All == true && e.FolderId is Guid id ? " · " + names!.GetValueOrDefault(id) : ""), e.Revision == Editor?.Entry.Revision,
                ReactiveCommand.Create(() => {
                    if (e.Revision != Editor?.Entry.Revision && Flush()) Open(e);
                }))).ToArray();
        Notify(nameof(EmptyMessage));
    }
}
