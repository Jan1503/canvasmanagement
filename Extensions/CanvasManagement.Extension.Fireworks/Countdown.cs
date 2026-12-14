using System.Globalization;

namespace CanvasManagement.Extension.Fireworks;

/// <summary>The moment everybody waits for: the next New Year, a time of day, or a date.</summary>
internal static class Countdown
{
    private static readonly string[] Times = ["H:mm", "H:mm:ss"];
    private static readonly string[] Dates = ["yyyy-MM-dd H:mm", "yyyy-MM-dd H:mm:ss", "yyyy-MM-dd'T'H:mm", "yyyy-MM-dd'T'H:mm:ss", "yyyy-MM-dd", "d.M.yyyy H:mm", "d.M.yyyy H:mm:ss", "d.M.yyyy"];

    /// <summary>
    ///     The next time after <paramref name="now"/> that <paramref name="text"/> means; null when it has passed or
    ///     cannot be read. Empty is New Year, a time alone is meant every day.
    /// </summary>
    public static DateTime? Next(string? text, DateTime now)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0) return new DateTime(now.Year + 1, 1, 1);
        if (DateTime.TryParseExact(text, Times, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            var today = now.Date + time.TimeOfDay;
            return today > now ? today : today.AddDays(1);
        }
        return DateTime.TryParseExact(text, Dates, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date > now ? date : null;
    }

    /// <summary>The time left as it is shown; a second counts until it is over.</summary>
    public static string Text(TimeSpan left)
    {
        var s = (int)Math.Ceiling(left.TotalSeconds);
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    /// <summary>The year on everybody's mind: in December already the next one.</summary>
    public static int Year(DateTime now) => now.Month == 12 ? now.Year + 1 : now.Year;
}
