using ReactiveUI.Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Assistant;
using Assistant.Services;
using Avalonia.Styling;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Avalonia.Input;
using System.Net;
using System.Text.Json;

var folder = Directory.CreateTempSubdirectory("assistant-tests-");
var output = Directory.CreateDirectory("artifacts").FullName;
try
{
    StorageTests.Run(Path.Combine(folder.FullName, "storage"), Check);
    var a = new Notebook(Path.Combine(folder.FullName,"a"));
    var b = new Notebook(Path.Combine(folder.FullName,"b"));
    var note = a.Save(new Entry(Kind.Note, "Идея") { Body = "## Markdown" });
    var server = new DiskStub();
    using var client = new HttpClient(server);
    var disk = new Disk("test", client);
    static SyncReport Sync(ISyncDisk transport, Notebook book) =>
        new CloudWorkspace().Synchronize(transport, book, () => true, () => { }, default).GetAwaiter().GetResult();
    void Upload(Notebook local) => Sync(disk, local);
    void Download(Notebook local) => Sync(disk, local);
    Upload(a); Download(b);
    var x = a.Save(note with { Body = "На ПК" });
    var y = b.Save(b.Active.Single() with { Body = "На телефоне" });
    Upload(b); Download(a); Upload(a); Download(b);
    Check(a.Active.Count() == 2 && b.Conflict(y), "Две параллельные версии сохранены");
    a.Save(x with { Deleted = true });
    Upload(a); Download(b); Download(b);
    Check(b.Active.Single().Revision == y.Revision, "Удаление одной версии и повторная синхронизация");
    var date = DateTimeOffset.Now.AddDays(1);
    var task = a.Save(new Entry(Kind.Task, "Встреча") { Due = date, Reminder = 15 });
    Check(task.Alert == date.AddMinutes(-15) && (task with { Done=true }).Alert == null, "Расчёт напоминания");
    Check(new Notebook(Path.Combine(folder.FullName,"a")).Tasks.Single().Due == date, "Повторное открытие");

    a.Save(task with { DurationMinutes = 95 });
    Upload(a); Download(b);
    Check(b.Tasks.Single().DurationMinutes == 95 && b.Tasks.Single().Alert == date.AddMinutes(-15),
        "Обмен длительностью между устройствами не смещает напоминание");
    var draft = b.Save(y with { Title = "Обновление на телефоне" });
    a.Save(y with { Deleted = true });
    Upload(a); Download(b);
    Check(b.Active.Any(t => t.Revision == draft.Revision), "Правка с другого устройства пережила параллельное удаление");
    var damaged = false;
    try { Snapshot.Read("{}"u8.ToArray()); } catch (InvalidDataException) { damaged = true; }
    Check(damaged, "Недопустимый формат отклонён");
    var platform = new Local(Path.Combine(folder.FullName, "ui"));
    var fake = new OAuthStub();
    using var loginHttp = new HttpClient(fake);
    var cloud = new DiskStub();
    using var diskHttp = new HttpClient(cloud);
    using var browser = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(8) };
    platform.Browser = uri => fake.Login = uri;
    var fresh = new WebDavStub(DiskConnection.DefaultFolder);
    using var freshHttp = new HttpClient(fresh);
    var initialDav = (YandexWebDav)DiskConnection.WebDav("demo", "app-demo", DiskConnection.DefaultFolder).Create(freshHttp);
    initialDav.Check(default).GetAwaiter().GetResult();
    Check(!fresh.Exists && fresh.Creates == 0, "Проверка корня Диска до создания стандартной папки");
    Sync(initialDav, a);
    var firstCopy = new Notebook(Path.Combine(folder.FullName, "firstCopy"));
    Sync(initialDav, firstCopy);
    Check(firstCopy.Tasks.Any(t => t.Title == "Встреча") && fresh.Exists && fresh.Downloads == 2,
        "Первое подключение к /Assistant-v1");
    var davServer = new WebDavStub();
    using var davClient = new HttpClient(davServer);
    var credentials = DiskConnection.WebDav("demo", "app-demo", WebDavStub.Path);
    var davDisk = (YandexWebDav)credentials.Create(davClient);
    Check(DiskConnection.Unpack("test")!.Pack() == "test" &&
        DiskConnection.Unpack(credentials.Pack())!.Folder == WebDavStub.Path, "Совместимость старого OAuth и WebDAV");
    foreach (var path in new[] {"/", "/other/../private", "https://example.net", "/test?path=x"})
    {
        try { DiskConnection.WebDav("demo", "app-demo", path); throw new Exception("Принят неверный путь"); }
        catch (InvalidDataException) { }
    }
    davDisk.Check(default).GetAwaiter().GetResult();
    Check(davServer.Creates == 0 && davServer.Downloads == 0 && davServer.Uploads == 0,
        "Проверка WebDAV без записи");
    davServer.DuplicateCreate = true;
    Sync(davDisk, a);
    Check(davServer.Creates == 3, "Одновременное создание папки WebDAV");
    var replica = new Notebook(Path.Combine(folder.FullName, "dav"));
    Sync(davDisk, replica);
    replica.Save(replica.Tasks.Single() with { Title = "На телефоне" });
    Sync(davDisk, replica);
    Sync(davDisk, a);
    Check(a.Tasks.Single().Title == "На телефоне" && davServer.Store.Files.Keys.Count(p => p.EndsWith("workspace.json")) == 2,
        "WebDAV на двух устройствах, кириллица и фильтрация посторонних ссылок");
    var beforeErrors = davServer.Uploads;
    var wrong = $"{Guid.NewGuid():N}.json";
    davServer.Store.Files[wrong] = a.Encode();
    try { Sync(davDisk, a); throw new Exception("Подмена файла"); }
    catch (InvalidDataException) { davServer.Store.Files.Remove(wrong); }
    davServer.InvalidXml = true;
    try { Sync(davDisk, a); throw new Exception("Некорректный список принят"); }
    catch (InvalidDataException) { davServer.InvalidXml = false; }
    Check(davServer.Uploads == beforeErrors, "Ошибка чтения WebDAV не приводит к перезаписи");
    CloudTests.Run(folder.FullName, Check);
    davServer.Store.Folders.Clear();
    davServer.Store.Folders.Add("");
    davServer.Store.Files.Clear();
    ServiceProvider TestServices() => AssistantServices.Build(() => platform, services =>
    {
        services.AddKeyedSingleton(YandexClient.Disk, diskHttp);
        services.AddKeyedSingleton(YandexClient.OAuth, loginHttp);
        services.AddKeyedSingleton(YandexClient.WebDav, davClient);
    });

    using var firstRoot = TestServices();
    var desktop = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    AppBuilder.Configure<AssistantApp>().UseSkia().WithInterFont().UseReactiveUI(_ => { })
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .AfterSetup(AssistantApp.UseServices(firstRoot))
        .SetupWithLifetime(desktop);
    ViewModelTests.Run(Path.Combine(folder.FullName, "models"), Check);
    var window = desktop.MainWindow!;
    Check(window.Content is Workspace { DataContext: Assistant.ViewModels.WorkspaceViewModel },
        "Запуск Avalonia получает рабочую область из контейнера");
    var ui = (Workspace)window.Content!;
    Check(window.Title == "Assistant" && window.Width == 1210 && window.Height == 790, "Окно Windows загружается из MainWindow.axaml");
    window.Show();
    void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    void Capture(string name)
    {
        Tick();
        using var bitmap = window.CaptureRenderedFrame()!;
        bitmap.Save(Path.Combine(output, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    IEnumerable<T> Find<T>() where T:Control => ui.GetVisualDescendants().OfType<T>();
    void Click(string text)
    {
        Tick();
        var label = Find<TextBlock>().Last(t => t.IsEffectivelyVisible && t.Text == text && t.FindAncestorOfType<Button>() != null);
        var point = label.TranslatePoint(new Point(label.Bounds.Width / 2, label.Bounds.Height / 2), window)!.Value;
        if (window.Width < 600)
        {
            using var finger = window.TouchBegin(point);
            window.TouchEnd(finger, point);
        }
        else
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }
        Tick();
    }
    void PressAction(string name, bool last = true)
    {
        Tick();
        var buttons = Find<Button>().Where(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled &&
            Avalonia.Automation.AutomationProperties.GetName(b) == name);
        var button = last ? buttons.Last() : buttons.First();
        var target = button.TranslatePoint(new Point(18,18), window)!.Value;
        window.MouseDown(target, MouseButton.Left);
        window.MouseUp(target, MouseButton.Left);
        Tick();
    }
    void GroupName(string name) => Find<TextBox>().Single(x => x.Name == "GroupName").Text = name;
    Check(window.Icon != null, "Окно использует встроенную иконку Assistant");
    Check(Find<TextBlock>().Any(x => x.Text == "Список дел пока пуст"), "Главный экран со списком дел");
    Capture("tasks-empty");
    Click("Календарь");
    Capture("calendar");
    // Export the in-app logo at registration size for the Yandex OAuth portal.
    var brand = (StackPanel)Find<TextBlock>().First(t => t.Text == "Assistant").Parent!;
    BrandAssets.Export(brand.Children[0], output);
    Click("Новая задача");
    Capture("new-task");
    Find<TextBox>().First().Text = "Планирование проекта";
    Click("Сохранить");
    Check(new Notebook(platform.Folder).Tasks.Single().Title == "Планирование проекта", "Создание задачи через интерфейс");
    Capture("task");
    void ToggleTask()
    {
        var box = Find<CheckBox>().Single(x => x.IsEffectivelyVisible);
        var point = box.TranslatePoint(new Point(10, box.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Tick();
    }
    ToggleTask();
    Check(new Notebook(platform.Folder).Tasks.Single().Done, "Привязка отметки выполнения к команде");
    ToggleTask();
    Check(!new Notebook(platform.Folder).Tasks.Single().Done, "Повторное открытие выполненной задачи");
    Click("Планирование проекта");
    Find<TextBox>().First().Text = "Планирование";
    Click("Сохранить");
    Check(new Notebook(platform.Folder).Tasks.Single().Title == "Планирование", "Повторное открытие и правка задачи");
    Click("Мои дела");
    Click("Планирование");
    PressAction("Новая категория");
    GroupName("Проекты");
    Find<TextBox>().Single(x => x.PlaceholderText == "#RRGGBB").Text = "#1F9B8C";
    Capture("new-category");
    Click("Сохранить");
    Check(Find<TextBox>().Any(x => x.Text == "Планирование"), "Создание категории не сбрасывает форму задачи");
    Capture("task-category");
    Click("Описание и подзадачи");
    TextBox DetailField(string name) => Find<TextBox>().Single(x => x.Name == name && x.IsEffectivelyVisible);
    const string explanation = "Согласовать план на неделю с командой.\nОбсудить сроки и распределить задачи.";
    DetailField("TaskDescription").Text = explanation;
    DetailField("NewSubtask").Text = "Собрать предложения";
    PressAction("Добавить подзадачу");
    DetailField("NewSubtask").Focus();
    DetailField("NewSubtask").Text = "Обновить список задач";
    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
    window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
    Tick();
    Check(Find<TextBox>().Count(x => x.Classes.Contains("subtask")) == 2, "Добавление подзадач кнопкой и клавишей Enter");
    var firstStep = Find<CheckBox>().First(x => x.DataContext is Assistant.ViewModels.SubtaskDraft);
    var mark = firstStep.TranslatePoint(new Point(10, firstStep.Bounds.Height / 2), window)!.Value;
    window.MouseDown(mark, MouseButton.Left);
    window.MouseUp(mark, MouseButton.Left);
    Tick();
    DetailField("NewSubtask").Text = "Назначить встречу";
    Click("Сохранить");
    var detailed = new Notebook(platform.Folder).Tasks.Single();
    Check(detailed.Description == explanation && detailed.SubtaskProgress == "1/3" && !detailed.Done &&
        detailed.Subtasks.Last().Title == "Назначить встречу", "Сохранение описания, флажков и последней строки без нажатия плюса");
    Check(Find<TextBlock>().Any(x => x.Text == "1/3") && !Find<TextBlock>().Any(x => x.Text == explanation),
        "В списке видно число выполненных подзадач без текста описания");
    Click("Планирование");
    Check(DetailField("TaskDescription").Text == explanation, "Из списка открываются подробности задачи");
    Capture("task-details");
    PressAction("Удалить подзадачу");
    DetailField("TaskDescription").Text = "Черновик";
    PressAction("Закрыть");
    Click("Планирование");
    Check(DetailField("TaskDescription").Text == explanation && Find<TextBox>().Count(x => x.Classes.Contains("subtask")) == 3,
        "Отмена правок не меняет описание или подзадачи");
    Click("Расписание");
    Click("Сохранить");
    var savedBook = new Notebook(platform.Folder);
    var project = savedBook.Groups(Kind.Category).Single(x => x.Title == "Проекты");
    Check(project.Color == "#1F9B8C" && savedBook.Tasks.Single().CategoryId == project.Id &&
        Find<TextBlock>().Any(x => x.Text == "Проекты"), "Категория с собственным цветом отображается в списке дел");
    var home = ((Assistant.ViewModels.WorkspaceViewModel)ui.DataContext!).Tasks;
    Click("Виджет");
    var floating = desktop.Windows.OfType<Assistant.Views.WidgetWindow>().Single();
    Check(floating.IsVisible && floating.Topmost && home.Widget.Rows.Single().Item.Title == "Планирование",
        "Виджет открывается отдельным окном с актуальным списком");
    home.Widget.Pinned = false;
    Tick();
    Check(!floating.Topmost, "Открепление виджета поверх окон");
    home.Widget.Add.Execute(null);
    Tick();
    Check(Find<TextBox>().Any(x => x.Name == "TaskName"), "Создание задачи из виджета");
    Click("Сохранить");
    ((Assistant.ViewModels.WorkspaceViewModel)ui.DataContext!).Dismiss.Execute(null);
    Tick();
    home.Widget.Rows.Single().Complete.Execute(null);
    Tick();
    Check(home.Widget.Empty && new Notebook(platform.Folder).Tasks.Single().Done, "Завершение задачи из виджета");
    home.Days.Single().Items.Single().Toggle.Execute(null);
    Tick();
    Check(home.Widget.Rows.Length == 1, "Виджет реагирует на изменение в основном списке");
    floating.Close();
    home.Categories.Selected = home.Categories.Options.Single(x => x.Id == project.Id);
    PressAction("Изменить категорию");
    GroupName("Наши проекты");
    var hex = Find<TextBox>().Single(x => x.PlaceholderText == "#RRGGBB");
    hex.Text = "ошибка";
    Click("Сохранить");
    Check(Find<TextBlock>().Any(x => x.Text == "Укажите цвет в формате #RRGGBB."), "Проверка цвета при изменении категории");
    hex.Text = "#AC329D";
    Click("Сохранить");
    Check(home.Days.Single().Items.Single().Category is { Title: "Наши проекты", Color: "#AC329D" },
        "Смена имени и цвета категории обновляет существующие задачи");
    Click("Заметки"); Click("Новая заметка");
    Find<TextBox>().Single(t => t.AcceptsReturn).Text = "# План\n\n- **Создать** проект\n- Нарисовать схему\n\n> На завтра";
    Tick(); Click("Просмотр");
    PressAction("Новая папка");
    GroupName("Личное");
    Click("Сохранить");
    var fileBook = new Notebook(platform.Folder);
    Check(fileBook.Active.Single(x => x.Kind == Kind.Note).FolderId == fileBook.Groups(Kind.Folder).Single().Id,
        "Новая папка из редактора сразу принимает заметку");
    var pickers = Find<ComboBox>().Where(x => x.IsEffectivelyVisible).ToArray();
    pickers[1].SelectedIndex = 0;
    Tick();
    Check(new Notebook(platform.Folder).Active.Single(x => x.Kind == Kind.Note).FolderId == null, "Перенос заметки обратно в «Без папки»");
    pickers[1].SelectedIndex = 1;
    Tick();
    pickers[0].SelectedIndex = 1;
    Tick();
    Check(!Find<TextBox>().Any(x => x.AcceptsReturn), "Фильтр по пустой папке скрывает заметки из других папок");
    pickers[0].SelectedIndex = 2;
    Tick();
    Check(Find<TextBox>().Single(x => x.AcceptsReturn).Text!.Contains("Нарисовать"), "Выбор папки открывает её записи");
    Click("Просмотр");
    Capture("notes");
    Check(new Notebook(platform.Folder).Active.Single(t => t.Kind == Kind.Note).Body.StartsWith("# План"),"Заметка сохранена перед просмотром");
    Click("Холсты"); Click("Новый холст");
    window.MouseDown(new(660,310),MouseButton.Left);
    window.MouseMove(new(750,430)); window.MouseMove(new(920,320));
    window.MouseUp(new(970,410),MouseButton.Left);
    Capture("canvas"); Click("Настройки");
    Check(new Notebook(platform.Folder).Active.Single(t => t.Kind == Kind.Drawing).Strokes.Length == 1, "Рисование и сохранение при смене раздела");
    Capture("settings");
    void ToggleTheme()
    {
        Tick();
        var toggle = Find<ToggleSwitch>().Single(t => t.Name == "ThemeSwitch");
        var point = toggle.TranslatePoint(new Point(18, toggle.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Tick();
    }
    var original = File.ReadAllBytes(Path.Combine(platform.Folder, "workspace.json"));
    ToggleTheme();
    Check(window.ActualThemeVariant == ThemeVariant.Dark && new ThemePreference(platform).IsDark,
        "Тёмная тема применяется сразу и запоминается на устройстве");
    Capture("dark-settings");
    Click("Календарь"); Capture("dark-month");
    Click("Новая задача"); Capture("dark-editor");
    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
    window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Tick();
    Click("Заметки"); Click("Просмотр"); Capture("dark-notes");
    Click("Холсты"); Capture("dark-canvas");
    Click("Настройки");
    ToggleTheme();
    Check(window.ActualThemeVariant == ThemeVariant.Light && !new ThemePreference(platform).IsDark &&
        original.SequenceEqual(File.ReadAllBytes(Path.Combine(platform.Folder, "workspace.json"))),
        "Светлая тема возвращается без изменения записей и цветов рисунка");
    bool WaitFor(Func<bool> done)
    {
        for (int i = 0; i < 250 && !done(); i++) { Thread.Sleep(10); Tick(); }
        return done();
    }
    bool Has(string label) => Find<TextBlock>().Any(x => x.Text == label && x.IsEffectivelyVisible);
    HttpStatusCode Request(Uri url)
    {
        using var result = browser.GetAsync(url).GetAwaiter().GetResult();
        return result.StatusCode;
    }
    Click("Подключить");
    Check(fake.Login == null && Has("Client ID приложения"), "Валидация Client ID перед запуском браузера");
    Find<TextBox>().Single(x => x.PlaceholderText == "Client ID").Text = OAuthStub.Id;
    Click("Подключить");
    Check(fake.Login != null && Has("Отменить вход"), "Кнопка «Подключить» запускает вход");
    var old = fake.Return("code=1234567");
    Click("Отменить вход");
    Check(WaitFor(() => Has("Подключить")) && platform.Stored == null, "Отмена и освобождение порта");
    Click("Подключить");
    Check(Request(old) == HttpStatusCode.BadRequest &&
        Request(new Uri(YandexOAuth.Redirect + "?code=1234567")) == HttpStatusCode.BadRequest &&
        fake.Exchanges == 0, "Отклонён возврат чужой или устаревшей сессии");
    Request(fake.Return("error=access_denied"));
    Check(WaitFor(() => Has("Подключить")) && platform.Stored == null && fake.Exchanges == 0, "Отказ в доступе");
    Click("Подключить");
    Check(Request(fake.Return("code=1234567")) == HttpStatusCode.OK &&
        WaitFor(() => Has("Отключить Диск")) && fake.Exchanges == 1 && platform.Stored == "test",
        fake.Error ?? "Реальный локальный HTTP-возврат, PKCE и первая синхронизация с имитацией API");
    Capture("connected");
    Click("Отключить Диск");
    Check(platform.Stored == null && Has("Изменить Client ID"), "Отключение сохраняет только Client ID");
    cloud.Store.Folders.Clear();
    cloud.Store.Files.Clear();
    cloud.FailUpload = true;
    Click("Ввести токен вручную");
    Find<TextBox>().Single(x => x.PlaceholderText == "OAuth-токен").Text = "test";
    Click("Подключить по токену");
    Check(WaitFor(() => Has("Подключить")) && platform.Stored == null,
        "После ошибки первой выгрузки подключение не сохраняется");
    cloud.FailUpload = false;
    Click("Ввести токен вручную");
    Find<TextBox>().Single(x => x.PlaceholderText == "OAuth-токен").Text = "test";
    Click("Подключить по токену");
    Check(WaitFor(() => Has("Отключить Диск")) && fake.Exchanges == 1 && platform.Stored == "test",
        "Ручной вход без браузера");
    Click("Отключить Диск");
    Click("WebDAV");
    Capture("webdav");
    void FillWebDav()
    {
        Find<TextBox>().Single(x => x.PlaceholderText == "Логин Яндекса").Text = "demo";
        Find<TextBox>().Single(x => x.PlaceholderText == "Пароль приложения").Text = "app-demo";
        Find<TextBox>().Single(x => x.PlaceholderText == DiskConnection.DefaultFolder).Text = WebDavStub.Path;
        Tick();
    }
    FillWebDav();
    davServer.Deny = true;
    Click("Проверить");
    Check(WaitFor(() => Has("Проверьте логин и пароль приложения «Файлы WebDAV».")) && platform.Stored == null,
        "Ошибка входа WebDAV не сохраняет пароль");
    davServer.Deny = false;
    Click("Проверить");
    Check(WaitFor(() => Has("Доступ на чтение подтверждён. Записи не отправлялись.")) && platform.Stored == null &&
        davServer.Uploads == beforeErrors, "Проверка через интерфейс не подключает и не выгружает данные");
    davServer.FailUpload = true;
    Click("Подключить");
    Check(WaitFor(() => Has("Подключить")) && platform.Stored == null &&
        new Notebook(platform.Folder).Tasks.Count() == 1, "Нехватка места на Диске не меняет локальные записи");
    davServer.FailUpload = false;
    FillWebDav();
    Click("Подключить");
    Check(WaitFor(() => Has("Отключить Диск")) && DiskConnection.Unpack(platform.Stored)?.IsWebDav == true &&
        davServer.Uploads == beforeErrors + 2, "Подключение через WebDAV");
    window.Close();
    ((AssistantApp)Application.Current!).ActiveWorkspace!.Dispose();
    Check(ui.DataContext == null, "При закрытии окна освобождается область зависимостей");
    using var nextRoot = TestServices();
    using var nextWindow = new WorkspaceLifetime(nextRoot.GetRequiredService<IServiceScopeFactory>());
    ui = nextWindow.View;
    window = new Window { Width = 1210, Height = 790, Content = ui };
    window.Show();
    Tick();
    Click("Настройки");
    Click("Синхронизировать");
    Check(WaitFor(() => Has("Файлы уже актуальны")) && davServer.Uploads == beforeErrors + 2, "Синхронизация WebDAV после повторного запуска");
    Click("Отключить Диск");
    Check(platform.Stored == null, "Отключение WebDAV удаляет сохранённые параметры");
    Click("Мои дела"); window.Width = 390; window.Height = 800; Tick();
    Capture("task-list-mobile");
    Click("Планирование"); Capture("task-details-mobile");
    Check(DetailField("TaskDescription").Text == explanation, "На телефоне доступны описание и подзадачи после перезапуска");
    Click("Сохранить");
    Click("Планы");
    Capture("mobile");
    Click("Задача"); Capture("mobile-edit");
    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
    window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Tick();
    Click("Заметки"); Click("Без названия");
    Check(Find<TextBox>().Single(t => t.AcceptsReturn).Text!.Contains("Нарисовать"), "Открытие заметки на узком экране");
    Capture("mobile-note");
    Click("Настройки"); Capture("mobile-webdav"); Click("Яндекс OAuth"); Capture("mobile-settings");
    window.Close();

    nextWindow.Dispose();
    var plan = new Local(Path.Combine(folder.FullName,"week"));
    var calendar = new Notebook(plan.Folder);
    var monday = TimeGrid.Monday(DateTime.Today);
    Guid Category(string name, string color) => calendar.Save(new Entry(Kind.Category, name) { Color = color }).Id;
    Guid Preset(string title) => calendar.Groups(Kind.Category).Single(e => e.Title == title).Id;
    Guid[] tags = [Preset("Работа"), Preset("Учёба"), Category("Спорт", "#179F82"), Preset("Личное")];
    var sequence = 0;
    Entry Add(string title, int weekday, double hour, int duration, bool done = false) =>
        calendar.Save(new Entry(Kind.Task, title) { CategoryId = tags[sequence++ % 4], Due = monday.AddDays(weekday).AddHours(hour), DurationMinutes = duration, Done = done });
    Add("План недели", 0, 9, 60, true);
    var english = Add("Английский", 0, 12, 90);
    calendar.Save(english with { Description = "Подготовиться к уроку", Subtasks = [new("Прочитать текст", true), new("Повторить слова"), new("Записать вопросы")] });
    Add("Тренировка", 1, 10.5, 75, true);
    calendar.Save(Add("Библиотека", 1, 14, 90) with { Description = "Забрать заказ" });
    Add("Конспект", 2, 9, 90);
    Add("Дизайн", 2, 11.5, 60);
    Add("Практика", 3, 10, 90);
    Add("Созвон", 3, 13, 45);
    Add("Презентация", 4, 9.5, 60);
    Add("Демо", 4, 12, 90);
    Add("Велосипед", 5, 11, 120);
    Add("Бранч", 6, 10, 60);
    var overnight = Add("Ночная задача", 5, 23.5, 90);
    Check(TimeGrid.MoveStart(monday.AddDays(6), 45, 60, true) == monday.AddDays(5).AddHours(23.75),
        "Перенос утренней части сохраняет привязку к началу ночной задачи");
    Check(TimeGrid.SelectRange(monday.AddHours(23.5), monday.AddDays(1), 32) == (monday.AddHours(23.5), 60),
        "Выделение интервала через полночь с округлением до четверти часа");
    var morning = TimeGrid.Layout(calendar.Tasks, monday.AddDays(6)).First();
    Check(morning.Entry.Id == overnight.Id && morning.From == 0 && morning.To == 60 &&
        TimeGrid.Layout(calendar.Tasks, monday.AddDays(5)).Last().To == 1440, "Интервал через полночь");
    var overlap = TimeGrid.Layout([overnight, overnight with { Due = overnight.Due.AddMinutes(15) },
        overnight with { Due = overnight.Due.AddMinutes(105) }], monday.AddDays(6)).ToArray();
    Check(overlap[0].Lanes == 2 && overlap[1].Lane == 1 && overlap[2].Lanes == 1, "Пересечения и смежные задачи");
    var legacy = JsonSerializer.Serialize(new Snapshot(1, calendar.Device, [overnight])).Replace("\"DurationMinutes\":90,", "");
    Check(Snapshot.Read(System.Text.Encoding.UTF8.GetBytes(legacy)).Entries.Single().DurationMinutes == 60, "Старые задачи получают один час");
    // The test workspaces share one Avalonia application and its active theme.
    using var planRoot = AssistantServices.Build(() => plan,
        services => services.AddSingleton(firstRoot.GetRequiredService<ThemePreference>()));
    using var wide = new WorkspaceLifetime(planRoot.GetRequiredService<IServiceScopeFactory>());
    ui = wide.View;
    window = new Window { Width = 1280, Height = 840, Content = ui };
    window.Show();
    Tick();
    Capture("tasks");
    Check(Find<Glyph>().Count(icon => icon.IsEffectivelyVisible && icon.Kind == "tasks" &&
        icon.DataContext is Assistant.ViewModels.TaskLine) == 1, "Значок чек-листа есть только у задач с подзадачами");
    Check(Find<Glyph>().Count(icon => icon.IsEffectivelyVisible && icon.Kind == "notes" &&
        icon.DataContext is Assistant.ViewModels.TaskLine) == 2, "Описания помечены компактным значком");
    var agenda = ((Assistant.ViewModels.WorkspaceViewModel)ui.DataContext!).Tasks.Widget;
    var mini = new Assistant.Views.WidgetWindow { DataContext = agenda };
    mini.Show();
    Tick();
    using (var picture = mini.CaptureRenderedFrame()!)
        picture.Save(Path.Combine(output, "widget.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    mini.Close();

    var list = ((Assistant.ViewModels.WorkspaceViewModel)ui.DataContext!).Tasks;
    Check(list.Days.SelectMany(d => d.Items).Select(x => x.Title).SequenceEqual(calendar.Tasks.Select(t => t.Title)),
        "Главный экран упорядочен по дате и времени начала");
    list.State = 2;
    Check(list.Days.SelectMany(d => d.Items).Count() == 2, "Отбор выполненных задач");
    list.State = 0;
    list.Categories.Selected = list.Categories.Options.Single(o => o.Title == "Спорт");
    Check(list.Days.SelectMany(d => d.Items).All(x => x.Category?.Title == "Спорт") && !list.Empty,
        "Отбор по пользовательской категории");
    list.Add.Execute(null);
    Check(((Assistant.ViewModels.WorkspaceViewModel)ui.DataContext!).Session.Dialog is Assistant.ViewModels.TaskEditorViewModel form &&
        form.Categories.Selected.Id == tags[2], "Новая задача получает выбранную категорию списка");
    ((Assistant.ViewModels.WorkspaceViewModel)ui.DataContext!).Dismiss.Execute(null);
    list.Categories.Selected = list.Categories.Options[0];
    Tick();
    Click("Календарь");
    Click("Неделя");
    Capture("week");
    var colored = Find<Button>().First(b => b.DataContext is Assistant.ViewModels.TimeCardModel m && m.Slot.Entry.Title == "Английский");
    Check(colored.BorderBrush is Avalonia.Media.ISolidColorBrush brush && brush.Color == Avalonia.Media.Color.Parse("#3288DB"),
        "Цвет категории на недельной сетке");
    Click("Настройки"); ToggleTheme(); Click("Мои дела"); Capture("tasks-dark"); Click("Календарь");
    Check(window.ActualThemeVariant == ThemeVariant.Dark, "Недельный календарь в тёмной теме");
    Capture("dark-week");
    Point At(int column, double hour)
    {
        Tick();
        var board = Find<Panel>().Single(p => p.Name == "TimeBoard");
        return board.TranslatePoint(new Point((column + 0.5) * board.Bounds.Width / 7, hour * 76 + 2), window)!.Value;
    }
    void Drag(Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        Tick();
        window.MouseUp(to, MouseButton.Left);
        Tick();
    }
    TextBox[] Times() => Find<TextBox>().Where(f => f.PlaceholderText == "ЧЧ:ММ").ToArray();
    void Escape()
    {
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Tick();
    }
    var startOverlap = At(0, 9.25);
    var endOverlap = At(0, 10.25);
    window.MouseDown(startOverlap, MouseButton.Left, RawInputModifiers.Shift);
    window.MouseMove(endOverlap, RawInputModifiers.LeftMouseButton | RawInputModifiers.Shift);
    window.MouseUp(endOverlap, MouseButton.Left, RawInputModifiers.Shift);
    Tick();
    Check(Times().Select(t => t.Text).SequenceEqual(["09:15","10:15"]) && Find<TextBox>().First().Text == "",
        "Shift с выделением создаёт вторую задачу поверх существующей");
    Find<TextBox>().First().Text = "Параллельная";
    Click("Сохранить");
    var lanes = TimeGrid.Layout(new Notebook(plan.Folder).Tasks, monday).Take(2).ToArray();
    Check(lanes.All(slot => slot.Lanes == 2) && lanes[0].Lane != lanes[1].Lane,
        "Задачи, созданные через интерфейс, распределены в соседних колонках");
    Capture("dark-overlap");
    Drag(At(0,10.25), At(0,11.5));
    Check(Times().Select(t => t.Text).SequenceEqual(["10:15","11:30"]), "Выделение 75 минут мышью");
    Find<TextBox>().First().Text = "Собеседование";
    Click("Сохранить");
    Check(new Notebook(plan.Folder).Tasks.Single(t => t.Title == "Собеседование").DurationMinutes == 75,
        "Сохранение длительности");
    Drag(At(0,10.75), At(1,12.5));
    Check(Times().Select(t => t.Text).SequenceEqual(["12:00","13:15"]), "Перенос на другой день с сохранением длительности");
    Click("Сохранить");
    var moved = new Notebook(plan.Folder).Tasks.Single(t => t.Title == "Собеседование");
    Check(moved.Local == monday.AddDays(1).AddHours(12), "Подтверждённое перемещение");
    Click("Собеседование");
    Times()[1].Text = "12:00"; Click("Сохранить");
    Check(Times().Length == 2, "Одинаковые начало и конец отклонены");
    Escape();
    Check(Times().Length == 0, "Escape закрывает редактор с ошибкой");
    var holdStart = At(0, 12.25);
    var holdEnd = At(2, 13.25);
    using (var finger = window.TouchBegin(holdStart))
    {
        var board = Find<Panel>().Single(p => p.Name == "TimeBoard");
        // Holding uses a platform timer. Run the dispatcher until preview starts
        // instead of blocking the UI thread and racing a single render tick.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var probe = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        probe.Tick += (_, _) =>
        {
            if (board.Children.OfType<Border>().Any(child => child.IsVisible)) limit.Cancel();
        };
        probe.Start();
        try { Dispatcher.UIThread.MainLoop(limit.Token); }
        finally { probe.Stop(); }
        Capture("hold-view");
        Check(board.Children.OfType<Border>().Any(child => child.IsVisible),
            "Удержание активирует предварительный просмотр задачи");
        window.TouchMove(finger, holdEnd);
        Tick();
        window.TouchEnd(finger, holdEnd);
    }
    Tick();
    Check(Times().Select(t => t.Text).SequenceEqual(["13:00", "14:30"]) &&
        Find<TextBox>().First().Text == "Английский", "Перенос задачи удержанием пальца");
    Escape();
    Click("Настройки"); ToggleTheme(); Click("Календарь");
    Click("Сегодня");
    Click("День");
    Capture("day");
    window.Width = 390; window.Height = 800; Tick();
    Capture("mobile-day");
    Click("Неделя");
    Capture("mobile-week");
    var currentDay = (DateTime.Today - monday).Days;
    var tap = At(currentDay, 8.5);
    using (var touch = window.TouchBegin(tap)) window.TouchEnd(touch, tap);
    Tick();
    Check(Times().Select(t => t.Text).SequenceEqual(["08:30","09:30"]), "Создание задачи касанием свободного места");
    var close = Find<Button>().Single(x => Avalonia.Automation.AutomationProperties.GetName(x) == "Закрыть");
    var closeAt = close.TranslatePoint(new Point(18,18), window)!.Value;
    using (var touch = window.TouchBegin(closeAt)) window.TouchEnd(touch, closeAt);
    Tick();
    Check(Times().Length == 0, "Закрытие формы касанием");
    Click(DateTime.Today.Day.ToString());
    Check(Has(DateTime.Today.ToString("d MMMM yyyy")), "Нажатие на заголовок открывает выбранный день");
    Click("Задача");
    Find<TextBox>().First().Text = "Поздний звонок";
    Times()[0].Text = "23:50";
    Times()[1].Text = "00:20";
    Tick();
    Check(Find<TextBlock>().Any(x => x.Text?.Contains("до следующего дня") == true), "Пояснение при переходе через полночь");
    Click("Сохранить");
    var late = new Notebook(plan.Folder).Tasks.Single(t => t.Title == "Поздний звонок");
    Check(late.DurationMinutes == 30 && late.LocalEnd.Date == DateTime.Today.AddDays(1), "Точное время окончания на следующий день");
    Click("Задача");
    Find<TextBox>().First().Text = "Купить продукты";
    Click("Без времени");
    Check(Times().All(t => !t.IsEffectivelyVisible) && !Has("Напоминание"), "Флажок скрывает поля времени и напоминания");
    Capture("task-untimed");
    Click("Сохранить");
    Check(Has("Купить продукты") && Has("Без времени"), "Дело без времени над часовой сеткой дня");
    Capture("day-untimed");
    Click("Купить продукты");
    Check(Find<CheckBox>().Single(b => b.Name == "UntimedTask").IsChecked == true,
        "Открытие задачи без времени из календаря");
    Escape();
    var allRows = WidgetAgenda.Read(new Notebook(plan.Folder), DateTime.Now).ToArray();
    Check(allRows.Length > 10 && allRows.Count(row => row.Heading != null) == 2 &&
        allRows[0].Heading!.StartsWith("Со временем") && allRows[^1].Heading == "Без времени · 1" &&
        allRows[^1].Title == "Купить продукты", "Виджет группирует все открытые задачи без ограничения количества");
    window.Close();
    wide.Dispose();
    using var narrow = new WorkspaceLifetime(planRoot.GetRequiredService<IServiceScopeFactory>());
    ui = narrow.View;
    window = new Window { Width = 390, Height = 800, Content = ui };
    window.Show();
    Tick();
    Capture("tasks-mobile");
    Click("Планы");
    Check(Has(DateTime.Today.ToString("d MMMM yyyy")), "Запомнен последний вид календаря");
    Click("Неделя");
    Check(Has("Купить продукты"), "Дело без времени видно на неделе после перезапуска");
    Capture("week-untimed");
    var viewer = Find<ScrollViewer>().Single(v => v.Content is Panel { Name: "TimeBoard" });
    var before = viewer.Offset;
    var target = before.X < 200 ? -1 : 1;
    var startSwipe = new Point(205, 365);
    using (var touch = window.TouchBegin(startSwipe))
    {
        for (int i = 1; i < 6; i++)
        {
            window.TouchMove(touch, startSwipe + new Point(target * i * 18, 0));
            Tick();
        }
        window.TouchEnd(touch, startSwipe + new Point(target * 90, 0));
        Tick();
    }
    Check(Math.Abs(viewer.Offset.X - before.X) > 15 && Times().Length == 0,
        "Горизонтальный свайп по неделе прокручивает календарь без создания задачи");
    window.Close();
    narrow.Dispose();

    using var restored = new WorkspaceLifetime(planRoot.GetRequiredService<IServiceScopeFactory>());
    ui = restored.View;
    window = new Window { Width = 390, Height = 800, Content = ui };
    window.Show();
    Tick();
    Click("Планы");
    void CheckVisibleDay()
    {
        var scroll = Find<ScrollViewer>().Single(v => v.Content is Panel { Name: "TimeBoard" });
        var width = scroll.Extent.Width / 7;
        var left = currentDay * width - scroll.Offset.X;
        Check(left >= -1 && left + width <= scroll.Viewport.Width + 1,
            "Текущий день целиком виден при ширине окна " + window.Width);
    }
    CheckVisibleDay();
    window.Width = 560; Tick();
    CheckVisibleDay();
    window.Close();
}
finally { folder.Delete(true); }

static void Check(bool success, string title)
{
    if (!success) throw new Exception(title);
    Console.WriteLine("OK   " + title);
}

sealed class Local(string folder) : IPlatform
{
    public string Folder => folder;
    public string ReminderHint => "Разрешите уведомления в настройках устройства.";
    public Action<Uri>? Browser;
    public void OpenBrowser(Uri uri) => Browser?.Invoke(uri);
    public string? ReadCredentials() => Stored;
    public string? Stored;
    public void StoreCredentials(string? token) => Stored = token;
    public void Schedule(IEnumerable<Entry> tasks) { }
}
