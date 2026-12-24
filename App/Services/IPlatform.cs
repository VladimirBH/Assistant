namespace Assistant;

public interface IPlatform
{
    bool RequestWidget() => false;
    string Folder { get; }
    void OpenBrowser(Uri uri);
    string? ReadCredentials();
    void StoreCredentials(string? value);
    void Schedule(IEnumerable<Entry> tasks);
    string ReminderHint { get; }
}
