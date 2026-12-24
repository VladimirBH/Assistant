namespace Assistant.Services;

public interface IUserFiles
{
    Task<Entry?> ImportNote();
    Task<bool> Export(Entry item);
    Task CopyText(string text);
}
