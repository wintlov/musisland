using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Musisland;

/// <summary>Світла / темна тема вікон (налаштування, статистика, буфер, план дій).
/// Сам острівець лишається темним завжди: це «виріз» угорі екрана.</summary>
static class Theme
{
    public static bool IsLight =>
#if DEBUG
        Environment.GetEnvironmentVariable("MUSISLAND_THEME") is { } forced ? forced == "Light" : // знімки дизайну
#endif
        Settings.Current.Theme switch
    {
        "Light" => true,
        "Dark" => false,
        _ => SystemLight(),
    };

    static bool SystemLight()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is int v && v != 0; }
        catch { return false; }
    }

    // Ключ, темний, світлий — кольори в дусі системних налаштувань
    static readonly (string Key, string Dark, string Light)[] Palette =
    [
        ("WinBg", "#000000", "#F2F2F7"),
        ("CardBg", "#1C1C1E", "#FFFFFF"),
        ("LineBrush", "#38383A", "#D1D1D6"),
        ("Secondary", "#8E8E93", "#6C6C70"),
        ("Ink", "#FFFFFF", "#000000"),
        ("TrackOff", "#39393D", "#E3E3E8"),
        ("HoverBg", "#2C2C2E", "#E5E5EA"),
        ("Link", "#0A84FF", "#007AFF"),
        ("LogoBg", "#161618", "#F2F2F7"),
    ];

    // Плиткове вікно налаштувань: свій акцент і м'якший чорний замість системних
    static readonly (string Key, string Dark, string Light)[] Tiles =
    [
        ("WinBg", "#0C0C0F", "#F4F2EE"),
        ("CardBg", "#19191D", "#FFFFFF"),
        ("LineBrush", "#2A2A30", "#E4E1DB"),
        ("Link", "#A78BFA", "#6D3FE0"),
    ];

    /// <summary>Кладе палітру в ресурси вікна (розмітка бере їх через DynamicResource) і ставить системну тему контролів.</summary>
    public static void Apply(Window w)
    {
        var light = IsLight;
        w.ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
        foreach (var (key, dark, lt) in w is SettingsWindow && Settings.Current.SettingsLook == "Tiles" ? Palette.Concat(Tiles) : Palette) w.Resources[key] = Brush(light ? lt : dark);
    }

    /// <summary>Текст / лінії поверх фону: білий з прозорістю в темній темі, чорний — у світлій.</summary>
    public static Brush Ink(byte alpha) => Freeze(new SolidColorBrush(IsLight ? Color.FromArgb(alpha, 0, 0, 0) : Color.FromArgb(alpha, 255, 255, 255)));

    public static Brush Pick(string dark, string light) => Brush(IsLight ? light : dark);

    public static Brush Brush(string hex) => Freeze((Brush)new BrushConverter().ConvertFrom(hex)!);

    static Brush Freeze(Brush b) { b.Freeze(); return b; }

    /// <summary>Тема Windows змінилась — перефарбувати відкриті вікна, якщо вибрано «як у системі».</summary>
    public static void Watch()
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General || Settings.Current.Theme is "Light" or "Dark") return;
            Application.Current?.Dispatcher.BeginInvoke(Refresh);
        };
    }

    public static void Refresh()
    {
        foreach (Window w in Application.Current.Windows)
            if (w is SettingsWindow or StatsWindow) Apply(w);
    }
}
