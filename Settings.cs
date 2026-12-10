using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Musisland;

/// <summary>Настройки виджета, хранятся в %APPDATA%\musisland\settings.json.</summary>
public class Settings
{
    public bool ShowTimes { get; set; } = true;
    public bool ShowButtons { get; set; } = true;
    public bool BlurBackground { get; set; } = true;
    public bool AccentFromCover { get; set; } = true;
    public bool SnapToEdges { get; set; } = true;
    public bool IslandMode { get; set; }
    public bool PillEqualizer { get; set; } = true;
    public bool HideInGames { get; set; } = true;
    public bool ExpandOnTrackChange { get; set; } = true;
    public bool WheelVolume { get; set; } = true;
    public bool Lyrics { get; set; } = true;
    public bool LyricsInPill { get; set; } = true;
    public bool BeatPulse { get; set; } = true;
    public bool ShuffleRepeat { get; set; } = true;
    public bool Swipes { get; set; } = true;
    public bool AnimatedBackground { get; set; } = true;
    public bool EqPlayerOnly { get; set; } = true;
    public bool LyricsDoubleClick { get; set; } = true;
    public bool CollectStats { get; set; } = true;
    public bool AutoUpdateCheck { get; set; } = true;
    public bool LyricWave { get; set; } = true;
    public bool KaraokeWords { get; set; } = true;
    public bool Marquee { get; set; } = true;
    public bool PauseShrink { get; set; } = true;
    public bool GpuRendering { get; set; }
    /// <summary>Id приложения-плеера (SourceAppUserModelId); null — «что играет сейчас».</summary>
    public string? PreferredPlayer { get; set; }
    // Не Ctrl+Alt: в ру/укр раскладке это AltGr, и такие сочетания у пользователя не срабатывали (проверено).
    public string HotkeyToggle { get; set; } = "Alt+Shift+M";
    public string HotkeyPlayPause { get; set; } = "";
    public string HotkeyNext { get; set; } = "";
    public string HotkeyPrev { get; set; } = "";

    public (HotkeyAction, string)[] HotkeyMap() =>
    [
        (HotkeyAction.Toggle, HotkeyToggle), (HotkeyAction.PlayPause, HotkeyPlayPause),
        (HotkeyAction.Next, HotkeyNext), (HotkeyAction.Prev, HotkeyPrev),
    ];
    public double WidgetOpacity { get; set; } = 1;
    public double Scale { get; set; } = 1;
    public double CornerRadius { get; set; } = 26;
    public double? Left { get; set; }
    public double? Top { get; set; }

    /// <summary>Папка с настройками и статистикой (%APPDATA%\musisland).</summary>
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "musisland");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public static Settings Current { get; } = Load();

    static Settings Load()
    {
        MigrateOldFolder();
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); } // первый запуск или испорченный файл
    }

    /// <summary>Раньше приложение называлось PcApp — переносим его настройки и статистику один раз.</summary>
    static void MigrateOldFolder()
    {
        try
        {
            var old = Path.Combine(Path.GetDirectoryName(Folder)!, "PcApp");
            if (Directory.Exists(Folder) || !Directory.Exists(old)) return;
            Directory.CreateDirectory(Folder);
            foreach (var f in Directory.GetFiles(old))
                File.Copy(f, Path.Combine(Folder, Path.GetFileName(f))); // копируем, старую папку не трогаем
        }
        catch { /* не вышло — начнём с настроек по умолчанию */ }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* настройки не критичны */ }
    }
}

/// <summary>Автозапуск через HKCU\...\Run — без прав администратора.</summary>
public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "musisland";
    const string OldName = "PcApp"; // прежнее имя приложения

    /// <summary>Если автозапуск был включён под старым именем — переносим на новое (с новым путём к exe).</summary>
    public static void MigrateOldName()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (k.GetValue(OldName) == null) return;
            k.DeleteValue(OldName, false);
            k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        }
        catch { /* реестр недоступен — пользователь включит заново в настройках */ }
    }

    public static bool Enabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) != null;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(Name, false);
        }
    }
}
