using System.Globalization;

namespace Assistant;

public sealed record WidgetItem(Guid Revision, string Title, string Time, string Color, bool Overdue, string? Heading);

public static class WidgetAgenda
{
    static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static IEnumerable<WidgetItem> Read(Notebook book, DateTime now)
    {
        var colors = book.Groups(Kind.Category).ToDictionary(e => e.Id, e => e.Color!);
        var groups = book.Tasks.Where(t => !t.Done).ToLookup(t => t.Untimed);
        foreach (bool untimed in new[] { false, true })
        {
            var tasks = groups[untimed].ToArray();
            string? heading = (untimed ? "Без времени" : "Со временем") + " · " + tasks.Length;
            // Keep ongoing and upcoming tasks first, then the most recently overdue.
            foreach (var t in tasks.Where(t => t.LocalEnd > now)
                .Concat(tasks.Where(t => t.LocalEnd <= now).OrderByDescending(t => t.LocalEnd)))
            {
                bool late = t.LocalEnd <= now;
                var prefix = late ? "Просрочено · " : !untimed && t.Local <= now ? "Сейчас · " : "";
                var date = t.Local.Date == now.Date ? "Сегодня" : t.Local.Date == now.Date.AddDays(1) ?
                    "Завтра" : t.Local.ToString("d MMM", Russian);
                var time = untimed ? date : (t.Local.Date == now.Date ? "" : date + " · ") +
                    $"{t.Local:HH:mm}–{t.LocalEnd:HH:mm}" + (t.Local.Date == t.LocalEnd.Date ? "" : " +1");
                yield return new WidgetItem(t.Revision, t.Title, prefix + time,
                    colors.GetValueOrDefault(t.CategoryId ?? Guid.Empty) ?? "#8273EA", late, heading);
                heading = null;
            }
        }
    }
}
