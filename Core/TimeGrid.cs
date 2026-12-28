namespace Assistant;

public record TimeBlock(Entry Entry, int From, int To, int Lane, int Lanes);

public static class TimeGrid
{
    public static DateTime Monday(DateTime date) => date.Date.AddDays(-((int)date.DayOfWeek + 6) % 7);

    static int Snap(double minutes) => (int)Math.Round(minutes / 15, MidpointRounding.AwayFromZero) * 15;

    public static DateTime MoveStart(DateTime targetDay, double pointerMinutes, double grabMinute, bool continuation)
    {
        var snapped = Snap(pointerMinutes - grabMinute);
        return targetDay.Date.AddMinutes(Math.Clamp(snapped, continuation ? -1440 : 0, 1425));
    }

    public static (DateTime Start, int Length) SelectRange(DateTime anchor, DateTime targetDay, double minutes)
    {
        var edge = Math.Clamp(Snap(minutes), 0, 1440);
        var boundary = targetDay.Date.AddMinutes(edge);
        // Adjacent columns can represent a selection through midnight. A slight horizontal
        // movement must not turn a short selection into a multi-day appointment.
        if (Math.Abs((boundary - anchor).TotalMinutes) >= 1440)
            boundary = anchor.Date.AddMinutes(edge);
        return (boundary < anchor ? boundary : anchor,
            Math.Clamp((int)Math.Abs((boundary - anchor).TotalMinutes), 15, 1425));
    }

    // Divide overlapping intervals into lanes. Once a group ends, the next task can use the full column.
    public static IEnumerable<TimeBlock> Layout(IEnumerable<Entry> tasks, DateTime date, int minHeightMinutes = 0)
    {
        date = date.Date;
        var tomorrow = date.AddDays(1);
        var pending = new List<TimeBlock>();
        var ends = new List<int>();
        foreach (var task in tasks.Where(x => x.Kind == Kind.Task && !x.Untimed && !x.Deleted &&
                     x.Local < tomorrow && x.LocalEnd > date).OrderBy(x => x.Local).ThenByDescending(x => x.DurationMinutes))
        {
            int from = Math.Max(0, (int)(task.Local - date).TotalMinutes);
            int to = Math.Min(1440, (int)(task.LocalEnd - date).TotalMinutes);
            if (ends.Count > 0 && ends.Max() <= from)
            {
                foreach (var block in pending) yield return block with { Lanes = ends.Count };
                pending.Clear();
                ends.Clear();
            }
            int lane = ends.FindIndex(end => end <= from);
            if (lane < 0) { lane = ends.Count; ends.Add(0); }
            ends[lane] = Math.Max(to, from + minHeightMinutes);
            pending.Add(new(task, from, to, lane, 1));
        }
        foreach (var block in pending) yield return block with { Lanes = ends.Count };
    }
}
