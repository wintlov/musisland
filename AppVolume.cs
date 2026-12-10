using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace PcApp;

/// <summary>
/// Громкость конкретного плеера (его звуковой сессии в микшере Windows), а не всей системы.
/// </summary>
static class AppVolume
{
    static readonly string[] Browsers = ["chrome", "msedge", "firefox", "opera", "brave", "browser", "yandex", "vivaldi"];

    /// <summary>Меняет громкость плеера на delta (−1..1). Возвращает новую громкость 0..1 или null, если плеер не найден.</summary>
    public static float? Change(string appId, float delta)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var manager = device.AudioSessionManager;
            manager.RefreshSessions();
            var sessions = manager.Sessions;
            var all = new List<(AudioSessionControl s, string proc)>();
            for (var i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                if (s.IsSystemSoundsSession) continue;
                all.Add((s, ProcessName((int)s.GetProcessID)));
            }

            var targets = Match(appId, all.Select(x => x.proc).ToList()).Select(i => all[i].s).ToList();
            if (targets.Count == 0) return null;
            var v = Math.Clamp(targets[0].SimpleAudioVolume.Volume + delta, 0f, 1f);
            foreach (var t in targets) t.SimpleAudioVolume.Volume = v; // у браузера бывает несколько сессий
            return v;
        }
        catch { return null; } // нет устройства вывода и т.п.
    }

    /// <summary>
    /// Какие звуковые сессии принадлежат плееру. У обычных программ id содержит имя exe (Spotify.exe),
    /// а у сайтов-приложений из браузера id — хэш, тогда берём процессы браузеров.
    /// </summary>
    internal static List<int> Match(string appId, List<string> processNames)
    {
        var id = appId.ToLowerInvariant();
        var result = new List<int>();
        for (var i = 0; i < processNames.Count; i++)
        {
            var p = processNames[i].ToLowerInvariant();
            if (p.Length > 0 && id.Contains(p)) result.Add(i);
        }
        if (result.Count > 0) return result;
        var pwa = id.Length == 16 && id.All(Uri.IsHexDigit);
        if (pwa || Browsers.Any(id.Contains))
            for (var i = 0; i < processNames.Count; i++)
                if (Browsers.Contains(processNames[i].ToLowerInvariant())) result.Add(i);
        return result;
    }

    static string ProcessName(int pid)
    {
        try { return Process.GetProcessById(pid).ProcessName; }
        catch { return ""; } // процесс мог завершиться
    }
}
