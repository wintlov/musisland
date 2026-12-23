namespace Musisland;

/// <summary>Дрібна логіка віджетів, винесена окремо, щоб перевіряти її тестами.</summary>
public static class WidgetMath
{
    /// <summary>Яка частина таймера лишилася, 0..1.</summary>
    public static double TimerLeft(DateTime start, DateTime end, DateTime now) =>
        end <= start ? 0 : Math.Clamp((end - now) / (end - start), 0, 1);

    static readonly string[] Widgets = ["Weather", "Calendar", "Rates", "Timer", "System", "Server"];

    /// <summary>Порядок віджетів зі збереженого рядка: невідомі й повтори відкидаємо, відсутні йдуть у кінець.</summary>
    public static string[] Order(string? saved) => [.. (saved ?? "").Split(',').Where(Widgets.Contains).Union(Widgets)];

    /// <summary>Скільки порожніх клітинок перед першим числом, коли тиждень починається з понеділка.</summary>
    public static int MonthLead(DateTime month) => ((int)new DateTime(month.Year, month.Month, 1).DayOfWeek + 6) % 7;

    /// <summary>«1 файл», «3 файли», «12 файлів».</summary>
    public static string Files(int n) => n + (n % 100 is >= 11 and <= 14 ? " файлів" : (n % 10) switch { 1 => " файл", 2 or 3 or 4 => " файли", _ => " файлів" });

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
