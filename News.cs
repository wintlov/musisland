using System.IO;
using System.Text.RegularExpressions;

namespace Musisland;

/// <summary>Опис версій із CHANGELOG.md: той самий файл лежить і в програмі, і на GitHub.</summary>
static class News
{
    /// <param name="Kind">Додано, Змінено, Виправлено.</param>
    public record Item(string Kind, string Text);
    public record Part(Version Version, string Date, List<Item> Items);

    /// <summary>Що змінилося після версії after до upto включно, найновіше зверху. Без after — лише остання.</summary>
    public static List<Part> Since(string changelog, Version? after, Version upto)
    {
        var all = new List<Part>();
        var kind = "";
        foreach (var line in changelog.Split('\n').Select(l => l.TrimEnd()))
        {
            if (Regex.Match(line, @"^## \[(.+?)\](?:\s*[—-]\s*(.*))?$") is { Success: true } head)
            {
                // Ще не опубліковане — це і є версія, яку зібрано
                all.Add(new(Version.TryParse(head.Groups[1].Value, out var v) ? v : upto, head.Groups[2].Value, []));
                kind = "";
            }
            else if (all.Count == 0) continue;
            else if (line.StartsWith("### ")) kind = line[4..].Trim();
            else if (line.StartsWith("- ")) all[^1].Items.Add(new(kind, line[2..].Replace("`", "")));
            else if (line.StartsWith("  ") && all[^1].Items.Count > 0) all[^1].Items[^1] = all[^1].Items[^1] with { Text = all[^1].Items[^1].Text + " " + line.Trim() };
        }
        var fresh = all.Where(p => p.Items.Count > 0 && p.Version <= upto && (after == null || p.Version > after));
        return [.. after == null ? fresh.Take(1) : fresh];
    }

    // Окремо від налаштувань: їх не варто перезаписувати під час запуску.
    // Рядок 1 — версія, яка запускалася востаннє, рядок 2 — версія, про яку вже повідомили.
    static string SeenPath => Path.Combine(Settings.Folder, "seen.txt");

    public static (Version? Ran, Version? Offered) Seen
    {
        get
        {
            try
            {
                var l = File.ReadAllLines(SeenPath);
                return (Version.TryParse(l.ElementAtOrDefault(0), out var a) ? a : null, Version.TryParse(l.ElementAtOrDefault(1), out var b) ? b : null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; }
        }
        set
        {
            try { Directory.CreateDirectory(Settings.Folder); File.WriteAllLines(SeenPath, [$"{value.Ran}", $"{value.Offered}"]); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // не записалось — покажемо ще раз
        }
    }
}
