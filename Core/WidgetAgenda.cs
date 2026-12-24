using System.Globalization;

namespace Assistant;

public sealed record WidgetItem(Guid Revision, string Title, string Time, string Color, bool Overdue);

public static class WidgetAgenda
{
    static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static WidgetItem[] Read(Notebook book, DateTime now, int limit)
    {
        var colors = book.Groups(Kind.Category).ToDictionary(e => e.Id, e => e.Color!);
        var open = book.Tasks.Where(t => !t.Done).ToArray();
        // Keep ongoing tasks first. Use remaining space for the most recent overdue tasks.
        return open.Where(t => t.LocalEnd > now)
            .Concat(open.Where(t => t.LocalEnd <= now).OrderByDescending(t => t.LocalEnd))
            .Take(limit).Select(t => {
                bool late = t.LocalEnd <= now;
                var prefix = late ? "Просрочено · " : t.Local <= now ? "Сейчас · " : "";
                var date = t.Local.Date == now.Date ? "" : t.Local.Date == now.Date.AddDays(1) ?
                    "Завтра · " : t.Local.ToString("d MMM", Russian) + " · ";
                return new WidgetItem(t.Revision, t.Title, prefix + date + $"{t.Local:HH:mm}–{t.LocalEnd:HH:mm}" +
                    (t.Local.Date == t.LocalEnd.Date ? "" : " +1"),
                    colors.GetValueOrDefault(t.CategoryId ?? Guid.Empty) ?? "#8273EA", late);
            }).ToArray();
    }
}
