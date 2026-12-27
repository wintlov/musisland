using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Musisland;

/// <summary>
/// Обновления через GitHub Releases: узнать о новой версии и (только по клику пользователя)
/// скачать установщик, сверить контрольную сумму и тихо установить поверх.
/// </summary>
public static class Updater
{
    /// <summary>Репозиторий «владелец/имя» на GitHub. Стара назва навмисно: після перейменування GitHub сам перенаправляє на нову.</summary>
    public const string Repo = "wintlov/musisland";

    public record Release(Version Version, string SetupUrl, string? Sha256, string PageUrl);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    static Updater()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"musisland/{Current}"); // GitHub API требует User-Agent
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static Version Current { get; } = Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));

    public static bool Configured => !Repo.StartsWith("OWNER/", StringComparison.Ordinal);

    /// <returns>Новый релиз или null (новее нет, нет сети, репозиторий ещё не настроен).</returns>
    public static async Task<Release?> CheckAsync()
    {
        if (!Configured) return null;
        try
        {
            var json = await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
            return Parse(json, Current);
        }
        catch { return null; }
    }

    /// <summary>Разбор ответа GitHub: версия из тега (v1.2.0) и установщик ORBIT-setup-*.exe (раньше musisland-setup-*.exe) среди файлов.</summary>
    internal static Release? Parse(string json, Version current)
    {
        var root = JsonDocument.Parse(json).RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version) || Normalize(version) <= current) return null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (!(name.StartsWith("ORBIT-setup-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("musisland-setup-", StringComparison.OrdinalIgnoreCase)) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            // GitHub публикует SHA-256 каждого файла релиза в поле digest ("sha256:…").
            var digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            var sha = digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true ? digest[7..] : null;
            return new(Normalize(version), asset.GetProperty("browser_download_url").GetString()!, sha,
                root.GetProperty("html_url").GetString() ?? "");
        }
        return null;
    }

    /// <summary>Журнал змін нової версії; null — не завантажився.</summary>
    public static async Task<string?> ChangelogAsync(Release r)
    {
        try { return await Http.GetStringAsync($"https://raw.githubusercontent.com/{Repo}/v{r.Version}/CHANGELOG.md"); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    /// <summary>Прибирає за попередніми версіями: завантажені інсталятори й розпаковані бібліотеки (.NET кладе їх у Temp окремо для кожної версії й сам не видаляє).</summary>
    public static void Tidy()
    {
        try
        {
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), "musisland-setup-*.exe"))
                if (Version.TryParse(Path.GetFileNameWithoutExtension(f)["musisland-setup-".Length..], out var v) && Normalize(v) <= Normalize(Current)) File.Delete(f);
            var own = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "").Split(';').Select(d => d.TrimEnd('\\', '/')).FirstOrDefault(d => Path.GetDirectoryName(d)?.EndsWith(@"\.net\musisland", StringComparison.OrdinalIgnoreCase) == true);
            if (own == null) return;
            foreach (var d in Directory.GetDirectories(Path.GetDirectoryName(own)!))
            {
                if (d.Equals(own, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var gone = d.EndsWith(".old") ? d : d + ".old";
                    if (gone != d) Directory.Move(d, gone); // теку, з якої працює інша копія, перейменувати не можна — її не чіпаємо
                    Directory.Delete(gone, recursive: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Скачивает установщик, проверяет его и запускает тихую установку. После этого приложение нужно закрыть.</summary>
    public static async Task<bool> DownloadAndRunAsync(Release r)
    {
        // Только https и только с GitHub — никаких адресов «со стороны».
        var uri = new Uri(r.SetupUrl);
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com") return false;

        var path = Path.Combine(Path.GetTempPath(), $"musisland-setup-{r.Version}.exe");
        try
        {
            using var files = new HttpClient { Timeout = TimeSpan.FromMinutes(20) }; // інсталятор великий: 30 секунд перевірки версії тут замало
            var bytes = await files.GetByteArrayAsync(uri);
            if (r.Sha256 is { } expected && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                return false; // файл повреждён или подменён — не запускаем
            await File.WriteAllBytesAsync(path, bytes);
            // /CLOSEAPPLICATIONS — установщик сам закроет этот виджет, даже если тот не успеет выйти первым.
            Process.Start(new ProcessStartInfo(path, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    // 1.2 и 1.2.0.0 — одна и та же версия
    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
