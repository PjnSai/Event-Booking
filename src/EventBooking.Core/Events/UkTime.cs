using System.Globalization;

namespace EventBooking.Core.Events;

public static class UkTime
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static string Display(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, London).ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture);

    // A UK clock time some days after "now", so the made-up events are always still to come.
    internal static DateTimeOffset DaysAfter(DateTimeOffset now, int days, int hour, int minute)
    {
        var local = TimeZoneInfo.ConvertTime(now, London).Date.AddDays(days).AddHours(hour).AddMinutes(minute);
        return new DateTimeOffset(local, London.GetUtcOffset(local)).ToUniversalTime();
    }
}
