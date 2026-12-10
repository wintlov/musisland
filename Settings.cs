using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace PcApp;

/// <summary>Настройки виджета, хранятся в %APPDATA%\PcApp\settings.json.</summary>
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

    /// <summary>Папка с настройками и статистикой (%APPDATA%\PcApp).</summary>
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcApp");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public static Settings Current { get; } = Load();

    static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); } // первый запуск или испорченный файл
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
    const string Name = "PcApp";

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
