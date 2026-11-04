namespace TokenWatch.Core.Models;

[Flags]
public enum WorkDays
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Saturday = 32,
    Sunday = 64,
    All = Monday | Tuesday | Wednesday | Thursday | Friday | Saturday | Sunday,
}

// The days the pace counts in windows from a week on. Other days stand still: usage on them still counts,
// elapsed time does not. Day boundaries follow the local time zone, so a day can last 23 or 25 hours.
public sealed class WorkWeek
{
    public static readonly TimeSpan MinWindow = TimeSpan.FromDays(7);

    // Far beyond any window, it only keeps a tiny burn rate from walking the calendar for years.
    private static readonly TimeSpan MaxForward = TimeSpan.FromDays(3660);

    private readonly WorkDays _days;
    private readonly TimeZoneInfo _timeZone;

    public WorkWeek(WorkDays days, TimeZoneInfo timeZone)
    {
        _days = Normalize(days);
        _timeZone = timeZone;
    }

    public WorkDays Days => _days;

    public bool CountsEveryDay => _days == WorkDays.All;

    // At least one day stays on, without one no time would ever pass.
    public static WorkDays Normalize(WorkDays days)
    {
        var known = days & WorkDays.All;
        return known == WorkDays.None ? WorkDays.All : known;
    }

    public static WorkDays FlagOf(DayOfWeek day) => (WorkDays)(1 << (((int)day + 6) % 7));

    public static WorkDays Toggle(WorkDays days, DayOfWeek day, bool on)
    {
        var changed = on ? days | FlagOf(day) : days & ~FlagOf(day);
        return (changed & WorkDays.All) == WorkDays.None ? days : changed;
    }

    public bool AppliesTo(TimeSpan window) => !CountsEveryDay && window >= MinWindow;

    public bool IsWorkDay(DayOfWeek day) => (_days & FlagOf(day)) != 0;

    // Time on work days between both points.
    public TimeSpan WorkTime(DateTimeOffset from, DateTimeOffset to)
    {
        var total = TimeSpan.Zero;
        if (to <= from)
        {
            return total;
        }

        for (var date = LocalDate(from); ; date = date.AddDays(1))
        {
            var start = StartOf(date);
            if (start >= to)
            {
                break;
            }

            var end = StartOf(date.AddDays(1));
            if (IsWorkDay(date.DayOfWeek))
            {
                var overlap = Min(end, to) - Max(start, from);
                if (overlap > TimeSpan.Zero)
                {
                    total += overlap;
                }
            }
        }

        return total;
    }

    // The point at which the given work time has passed, null when it lies too far ahead.
    public DateTimeOffset? After(DateTimeOffset from, TimeSpan work)
    {
        var left = work;
        var limit = from + MaxForward;

        for (var date = LocalDate(from); ; date = date.AddDays(1))
        {
            var start = Max(StartOf(date), from);
            if (start > limit)
            {
                return null;
            }

            var end = StartOf(date.AddDays(1));
            if (!IsWorkDay(date.DayOfWeek) || end <= start)
            {
                continue;
            }

            if (left <= end - start)
            {
                return start + left;
            }

            left -= end - start;
        }
    }

    private DateOnly LocalDate(DateTimeOffset at) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, _timeZone).DateTime);

    // Where the clock skips midnight, the day starts with the first valid minute. Where it repeats midnight,
    // GetUtcOffset takes the standard offset, the day may start an hour off; no European zone switches at midnight.
    private DateTimeOffset StartOf(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        while (_timeZone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        return new DateTimeOffset(local, _timeZone.GetUtcOffset(local));
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
