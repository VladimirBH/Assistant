namespace Assistant.ViewModels;

public record PenChoice(string Color, bool Selected, ICommand Choose);

public delegate EditorViewModel CreateEditor(DocumentsViewModel parent, Entry entry);

public sealed class EditorViewModel : ViewModelBase, IDisposable
{
    readonly IDisposable editSubscription;
    readonly WorkspaceSession host;
    readonly DocumentsViewModel parent;
    readonly Stack<Stroke[]> undo = new(), redo = new();
    bool dirty;
    internal Entry Entry { get; private set; }
    public GroupPickerViewModel? Folders { get; }
    public bool Compact => host.Compact;
    public bool Note => Entry.Kind == Kind.Note;
    public string Title { get; set => Set(ref field, value ?? ""); }
    public string Body { get; set => Set(ref field, value ?? ""); }
    public bool Preview { get; private set => Set(ref field, value); }
    public string PreviewText => Preview ? Body : "";
    public string ToggleLabel => Preview ? "Редактор" : "Просмотр";
    public string Color { get; private set => Set(ref field, value); } = "#25263C";
    public bool Erasing { get; private set => Set(ref field, value); }
    public PenChoice[] Pens { get; private set => Set(ref field, value); } = [];
    Stroke[] strokes;
    public Stroke[] Strokes
    {
        get => strokes;
        set
        {
            if (value == null || value == strokes) return;
            undo.Push(strokes);
            redo.Clear();
            Set(ref strokes, value);
        }
    }

    public ICommand TogglePreview { get; }
    public ICommand Export { get; }
    public ICommand Delete { get; }
    public ICommand Back => parent.Back;
    public ICommand Erase { get; }
    public ICommand Undo { get; }
    public ICommand Redo { get; }

    public EditorViewModel(WorkspaceSession host, IUserFiles files, CreateGroupPicker picker, DocumentsViewModel parent, Entry entry)
    {
        this.host = host;
        this.parent = parent;
        Entry = entry;
        if (Note) Folders = picker(Kind.Folder, false, entry.FolderId, MoveToFolder);
        Title = entry.Title;
        Body = entry.Body;
        strokes = entry.Strokes;
        editSubscription = this.Changed.Where(e => e.PropertyName is nameof(Title) or nameof(Body) or nameof(Strokes))
            .Subscribe(_ => { dirty = true; host.MarkDirty(); });
        TogglePreview = ReactiveCommand.Create(() => {
            if (!Flush()) return;
            Preview = !Preview;
            Notify(nameof(PreviewText), nameof(ToggleLabel));
        });
        Export = ReactiveCommand.CreateFromTask(async () => {
            try { if (Flush() && await files.Export(Entry)) host.Toast("Копия сохранена"); }
            catch { host.Toast("Не удалось записать файл"); }
        });
        Delete = ReactiveCommand.Create(() => { if (Flush()) host.AskDelete(Entry); });
        Undo = ReactiveCommand.Create(() => Move(undo, redo));
        Redo = ReactiveCommand.Create(() => Move(redo, undo));
        Erase = ReactiveCommand.Create(() => { Erasing = !Erasing; UpdatePens(); });
        if (!Note) UpdatePens();
    }

    void MoveToFolder()
    {
        dirty = true;
        if (Flush()) parent.Moved(Entry.FolderId);
        else Folders!.Select(Entry.FolderId);
    }

    void UpdatePens() => Pens = new[] { "#25263C", "#6151D6", "#169986", "#EC6159", "#F8B338" }
        .Select(c => new PenChoice(c, !Erasing && Color == c, ReactiveCommand.Create(() => {
            Color = c;
            Erasing = false;
            UpdatePens();
        }))).ToArray();

    void Move(Stack<Stroke[]> from, Stack<Stroke[]> to)
    {
        if (!from.TryPop(out var lines)) return;
        to.Push(strokes);
        Set(ref strokes, lines, nameof(Strokes));
    }

    public void Dispose() => editSubscription.Dispose();

    internal void Resize() => Notify(nameof(Compact));

    internal bool Flush()
    {
        if (!dirty) return true;
        try
        {
            Entry = host.Save(Entry with {
                Title = string.IsNullOrWhiteSpace(Title) ? "Без названия" : Title.Trim(),
                Body = Body, Strokes = Strokes, FolderId = Folders?.Selected.Id
            });
            dirty = false;
            parent.Filter();
            return true;
        }
        catch (Exception ex) { host.Toast("Не удалось сохранить. " + ex.Message); return false; }
    }
}
