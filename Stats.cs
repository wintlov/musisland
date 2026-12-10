using System.IO;
using System.Text.Json;

namespace Musisland;

/// <summary>
/// Статистика прослушиваний: сколько секунд звучал каждый трек по дням. Хранится локально
/// (рядом с настройками) и никуда не отправляется.
/// </summary>
public sealed class Stats
{
    /// <summary>"2026-12-10" → "Исполнитель — Трек" → секунды.</summary>
    public Dictionary<string, Dictionary<string, double>> Days { get; set; } = new();

    public const string Separator = " — ";
    static readonly string FilePath = Path.Combine(Settings.Folder, "stats.json");
    public static Stats Current { get; } = Load();
    bool _dirty;

    static Stats Load()
    {
        Stats s;
        try { s = JsonSerializer.Deserialize<Stats>(File.ReadAllText(FilePath)) ?? new(); }
        catch { s = new(); } // первый запуск или испорченный файл
        // Храним год с небольшим — файл не растёт бесконечно.
        var cutoff = DateTime.Today.AddDays(-400).ToString("yyyy-MM-dd");
        foreach (var day in s.Days.Keys.Where(d => string.CompareOrdinal(d, cutoff) < 0).ToList()) s.Days.Remove(day);
        return s;
    }

    public void Add(string artist, string title, double seconds, DateTime? when = null)
    {
        if (seconds <= 0 || string.IsNullOrWhiteSpace(title)) return;
        var day = (when ?? DateTime.Now).ToString("yyyy-MM-dd");
        if (!Days.TryGetValue(day, out var tracks)) Days[day] = tracks = new();
        var key = (string.IsNullOrWhiteSpace(artist) ? "Неизвестный исполнитель" : artist.Trim()) + Separator + title.Trim();
        tracks[key] = tracks.GetValueOrDefault(key) + seconds;
        _dirty = true;
    }

    public void Save()
    {
        if (!_dirty) return;
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
            _dirty = false;
        }
        catch { /* не критично: допишем в следующий раз */ }
    }

    public record Summary(double TodaySeconds, double WeekSeconds, double[] DaySeconds, DateTime[] DayDates,
        List<(string Name, double Seconds)> TopArtists, List<(string Name, double Seconds)> TopTracks);

    /// <summary>Итоги за последние 7 дней (включая сегодня).</summary>
    public Summary Week(DateTime? today = null)
    {
        var t = (today ?? DateTime.Today).Date;
        var dates = Enumerable.Range(0, 7).Select(i => t.AddDays(i - 6)).ToArray();
        var perDay = new double[7];
        var artists = new Dictionary<string, double>();
        var tracks = new Dictionary<string, double>();
        for (var i = 0; i < 7; i++)
        {
            if (!Days.TryGetValue(dates[i].ToString("yyyy-MM-dd"), out var day)) continue;
            foreach (var (track, secs) in day)
            {
                perDay[i] += secs;
                tracks[track] = tracks.GetValueOrDefault(track) + secs;
                var artist = track.Split(Separator)[0];
                artists[artist] = artists.GetValueOrDefault(artist) + secs;
            }
        }
        static List<(string, double)> Top(Dictionary<string, double> d) =>
            d.OrderByDescending(x => x.Value).Take(5).Select(x => (x.Key, x.Value)).ToList();
        return new(perDay[6], perDay.Sum(), perDay, dates, Top(artists), Top(tracks));
    }

    public static string Format(double seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours} ч {ts.Minutes} мин" : $"{Math.Max(ts.Minutes, seconds > 0 ? 1 : 0)} мин";
    }
}
