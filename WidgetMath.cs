namespace Musisland;

/// <summary>Дрібна логіка віджетів, винесена окремо, щоб перевіряти її тестами.</summary>
public static class WidgetMath
{
    /// <summary>«host» → (host, 22); «host:2222» → (host, 2222); некоректний порт — 22.</summary>
    public static (string Host, int Port) SplitHost(string s)
    {
        s = s.Trim();
        var i = s.LastIndexOf(':');
        return i > 0 && int.TryParse(s[(i + 1)..], out var port) && port is > 0 and < 65536 ? (s[..i], port) : (s, 22);
    }

    /// <summary>Скільки лишилося: «4:05», «1:02:03»; минуле — «0:00».</summary>
    public static string TimeLeft(DateTime end, DateTime now)
    {
        var d = end - now;
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        return d.TotalHours >= 1 ? $"{(int)d.TotalHours}:{d.Minutes:00}:{d.Seconds:00}" : $"{d.Minutes}:{d.Seconds:00}";
    }
}
