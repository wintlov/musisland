using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Musisland;

/// <summary>
/// Громкость конкретного плеера (его звуковой сессии в микшере Windows), а не всей системы.
/// </summary>
static class AppVolume
{
    static readonly string[] Browsers = ["chrome", "msedge", "firefox", "opera", "brave", "browser", "yandex", "vivaldi"];

    // Плеер (id) → имя процесса со звуком. Запоминаем, когда нашли по «кто сейчас звучит»:
    // у приложений вроде YouTube Music id — просто код, по нему процесс не угадать.
    static readonly Dictionary<string, string> Learned = new();

    /// <summary>Имя процесса плеера, если уже узнали его (для понятного названия в списке плееров).</summary>
    public static string? KnownProcess(string appId) => Learned.GetValueOrDefault(appId);

    /// <summary>Меняет громкость плеера на delta (−1..1). Возвращает новую громкость 0..1 или null, если плеер не найден.</summary>
    public static float? Change(string appId, float delta)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var targets = SessionsOf(appId, device);
            if (targets.Count == 0) return null;
            var v = Math.Clamp(targets[0].SimpleAudioVolume.Volume + delta, 0f, 1f);
            foreach (var t in targets) t.SimpleAudioVolume.Volume = v; // у браузера бывает несколько сессий
            return v;
        }
        catch { return null; } // нет устройства вывода и т.п.
    }

    /// <summary>Процесс, который выводит звук плеера (для эквалайзера «только от плеера»).</summary>
    public static uint? ProcessIdOf(string appId)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            // Если сессий несколько (браузер), берём ту, что сейчас реально звучит.
            var sessions = SessionsOf(appId, device);
            var active = sessions.OrderByDescending(s => s.AudioMeterInformation.MasterPeakValue).FirstOrDefault();
            return active?.GetProcessID;
        }
        catch { return null; }
    }

    static List<AudioSessionControl> SessionsOf(string appId, MMDevice device)
    {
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
        var names = all.Select(x => x.proc).ToList();
        var found = Match(appId, names);
        if (found.Count == 0 && Learned.TryGetValue(appId, out var learned))
            found = Enumerable.Range(0, all.Count).Where(i => names[i] == learned).ToList();
        if (found.Count == 0)
        {
            // По имени не нашли — значит, это сессия, которая сейчас звучит (громче всех).
            var playing = Enumerable.Range(0, all.Count)
                .Where(i => all[i].s.State == AudioSessionState.AudioSessionStateActive && all[i].s.AudioMeterInformation.MasterPeakValue > 0.001f)
                .OrderByDescending(i => all[i].s.AudioMeterInformation.MasterPeakValue)
                .FirstOrDefault(-1);
            if (playing >= 0 && names[playing].Length > 0)
            {
                Learned[appId] = names[playing];
                found = Enumerable.Range(0, all.Count).Where(i => names[i] == names[playing]).ToList();
            }
        }
        return found.Select(i => all[i].s).ToList();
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
