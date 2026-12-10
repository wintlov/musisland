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
