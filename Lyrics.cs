using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Musisland;

/// <summary>
/// Синхронный текст песни с lrclib.net (бесплатная открытая база). Туда уходят только название, исполнитель
/// и длительность трека. Результаты кэшируются в памяти на время работы программы.
/// </summary>
public static partial class Lyrics
{
    public record Line(TimeSpan At, string Text);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static readonly Dictionary<string, List<Line>?> Cache = new();

    static Lyrics()
    {
        // LRCLIB просит указывать программу в User-Agent; без личных данных.
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("musisland/1.0 (+https://github.com/wintlov/musisland)");
    }

    /// <returns>Строки по времени или null, если текста нет (или сеть недоступна).</returns>
    public static async Task<List<Line>?> FindAsync(string title, string artist, TimeSpan duration)
    {
        var key = $"{artist}|{title}|{(int)duration.TotalSeconds}";
        if (Cache.TryGetValue(key, out var cached)) return cached;

        var (t, a) = Clean(title, artist);
        List<Line>? found = null;
        try
        {
            // 1) Точный запрос по исполнителю и названию
            var url = $"https://lrclib.net/api/get?artist_name={Uri.EscapeDataString(a)}&track_name={Uri.EscapeDataString(t)}"
                      + (duration > TimeSpan.Zero ? $"&duration={(int)duration.TotalSeconds}" : "");
            using (var r = await Http.GetAsync(url))
                if (r.IsSuccessStatusCode)
                    found = Parse(JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetPropertyOrNull("syncedLyrics"));

            // 2) Поиск — для SoundCloud и YouTube, где «исполнитель» часто ник загрузившего
            if (found == null)
            {
                using var r2 = await Http.GetAsync($"https://lrclib.net/api/search?q={Uri.EscapeDataString(a + " " + t)}");
                if (r2.IsSuccessStatusCode)
                    foreach (var item in JsonDocument.Parse(await r2.Content.ReadAsStringAsync()).RootElement.EnumerateArray())
                    {
                        var d = item.TryGetProperty("duration", out var dEl) && dEl.ValueKind == JsonValueKind.Number ? dEl.GetDouble() : 0;
                        if (duration > TimeSpan.Zero && d > 0 && Math.Abs(d - duration.TotalSeconds) > 5) continue; // другая версия трека
                        if ((found = Parse(item.GetPropertyOrNull("syncedLyrics"))) != null) break;
                    }
            }
        }
        catch { return null; } // нет сети — не кэшируем, попробуем на следующем треке
        Cache[key] = found;
        return found;
    }

    /// <summary>Чистим «мусор» из названий: (prod. …), [Official Video], «Исполнитель - Трек» в названии.</summary>
    internal static (string Title, string Artist) Clean(string title, string artist)
    {
        var t = Junk().Replace(title, "").Trim();
        var a = artist.Trim().TrimStart('@');
        var dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            a = t[..dash].Trim();
            t = t[(dash + 3)..].Trim();
        }
        return (t, a);
    }

    /// <summary>Разбор LRC: «[01:23.45] текст». У строки может быть несколько меток времени.</summary>
    internal static List<Line>? Parse(string? lrc)
    {
        if (string.IsNullOrWhiteSpace(lrc)) return null;
        var lines = new List<Line>();
        foreach (var raw in lrc.Split('\n'))
        {
            var stamps = Stamp().Matches(raw);
            if (stamps.Count == 0) continue;
            var text = Stamp().Replace(raw, "").Trim();
            foreach (Match m in stamps)
            {
                var at = TimeSpan.FromMinutes(int.Parse(m.Groups[1].Value))
                         + TimeSpan.FromSeconds(double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
                lines.Add(new(at, text.Length > 0 ? text : "♪"));
            }
        }
        lines.Sort((x, y) => x.At.CompareTo(y.At));
        return lines.Count > 0 ? lines : null;
    }

    /// <summary>
    /// Когда внутри строки начинается каждое слово (от начала строки). У LRCLIB время есть только у строк,
    /// поэтому делим время строки между словами пропорционально длине (длинное слово поётся дольше).
    /// Поётся строка не всё время до следующей (бывают паузы и проигрыши) — ограничиваем ~0,55 с на слово.
    /// </summary>
    public static TimeSpan[] WordStarts(string[] words, TimeSpan lineDuration)
    {
        var weights = words.Select(w => w.Length + 2.0).ToArray();
        var total = weights.Sum();
        var sung = Math.Min(lineDuration.TotalSeconds * 0.92, words.Length * 0.55 + 0.8);
        var starts = new TimeSpan[words.Length];
        double acc = 0;
        for (var i = 0; i < words.Length; i++)
        {
            starts[i] = TimeSpan.FromSeconds(sung * acc / total);
            acc += weights[i];
        }
        return starts;
    }

    /// <summary>
    /// Через сколько подсветить каждое слово: ≤0 — уже спето, &gt;0 — через столько, null — не подсвечивать
    /// (пауза). Учитывает, сколько строки уже прозвучало, и скорость воспроизведения.
    /// </summary>
    public static TimeSpan?[] KaraokeDelays(string[] words, TimeSpan lineDuration, TimeSpan intoLine, bool playing, double rate)
    {
        var starts = WordStarts(words, lineDuration);
        return starts.Select(t =>
        {
            var left = (t - intoLine) / Math.Max(rate, 0.1);
            return left <= TimeSpan.Zero ? TimeSpan.Zero : playing ? left : (TimeSpan?)null;
        }).ToArray();
    }

    public static string[] Words(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Индекс строки, которая звучит в момент pos (−1 — ещё до первой строки).</summary>
    internal static int IndexAt(List<Line> lines, TimeSpan pos)
    {
        var i = -1;
        while (i + 1 < lines.Count && lines[i + 1].At <= pos) i++;
        return i;
    }

    static string? GetPropertyOrNull(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    [GeneratedRegex(@"\[(\d+):(\d+(?:\.\d+)?)\]")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*(prod|official|video|audio|lyric|remaster|feat|ft\.)[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Junk();
}
