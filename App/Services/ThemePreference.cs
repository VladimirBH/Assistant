namespace Assistant.Services;

// Local UI preference, deliberately kept outside the synchronized notebook.
public sealed class ThemePreference
{
    readonly string file;
    public bool IsDark { get; private set; }
    public event Action<bool>? Changed;

    public ThemePreference(IPlatform platform)
    {
        file = Path.Combine(platform.Folder, "theme.txt");
        try { IsDark = File.Exists(file) && File.ReadAllText(file).Trim() == "Dark"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void SetDark(bool dark)
    {
        if (IsDark == dark) return;
        File.WriteAllText(file, dark ? "Dark" : "Light");
        IsDark = dark;
        Changed?.Invoke(dark);
    }
}
