using System;

namespace HunterPie.Core.Extensions;

public static class DateTimeExtensions
{
    public static DateTime ToLocalTime(this DateTime time)
    {
        return time - (DateTime.UtcNow - DateTime.Now);
    }

    public static bool HasElapsed(this DateTime time, DateTime other, TimeSpan span) =>
        (time - other).TotalMilliseconds >= span.TotalMilliseconds;

    public static DateTime Max(this DateTime time, DateTime other)
    {
        return time > other ? time : other;
    }

    public static bool IsValidTimeSpan(float time, long scale)
    {
        if (float.IsNaN(time))
            return false;

        double ticks = time * scale;
        return !double.IsNaN(ticks) &&
            ticks is <= long.MaxValue and >= long.MinValue;
    }
}