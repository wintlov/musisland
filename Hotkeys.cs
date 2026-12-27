using System.Windows.Input;
using System.Windows.Interop;

namespace Musisland;

public enum HotkeyAction { Toggle = 1, PlayPause, Next, Prev, PasteNext, ShowClipboard, Strip, Search, Shot }

/// <summary>Глобальные горячие клавиши (работают, даже когда фокус в другой программе или игре).</summary>
sealed class Hotkeys
{
    const int WM_HOTKEY = 0x0312;
    public const uint PrintScreen = 0x2C;
    /// <summary>Нічия клавіша, яку ORBIT «натискає» сам після перехопленого Print Screen: лише справжня гаряча клавіша дає вікну право стати першим.</summary>
    public const byte ShotKey = 0x97;
    const uint MOD_NOREPEAT = 0x4000; // зажатая клавиша не шлёт повторы

    readonly IntPtr _hwnd;
    readonly Action<HotkeyAction> _onPressed;

    public Hotkeys(IntPtr hwnd, Action<HotkeyAction> onPressed)
    {
        _hwnd = hwnd;
        _onPressed = onPressed;
        HwndSource.FromHwnd(hwnd).AddHook(WndProc);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && Enum.IsDefined(typeof(HotkeyAction), (int)wParam))
        {
            _onPressed((HotkeyAction)(int)wParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    /// <summary>Перерегистрирует всё из настроек. Возвращает сочетания, которые не удалось занять.</summary>
    public List<HotkeyAction> Apply(Settings s)
    {
        UnregisterAll();
        var failed = new List<HotkeyAction>();
        foreach (var (action, text) in s.HotkeyMap())
        {
            if (string.IsNullOrWhiteSpace(text) || !s.HotkeyEnabled(action)) continue;
            var ok = TryParse(text, out var mods, out var vk);
            if (action == HotkeyAction.Shot && s.ShotByHook) vk = ShotKey;
            if (!ok || !Native.RegisterHotKey(_hwnd, (int)action, mods | MOD_NOREPEAT, vk))
                failed.Add(action); // обычно — уже занято другой программой
        }
        return failed;
    }

    public void UnregisterAll()
    {
        foreach (var a in Enum.GetValues<HotkeyAction>()) Native.UnregisterHotKey(_hwnd, (int)a);
    }

    /// <summary>"Ctrl+Alt+M" → модификаторы и код клавиши для RegisterHotKey.</summary>
    public static bool TryParse(string text, out uint mods, out uint vk)
    {
        mods = vk = 0;
        try
        {
            var g = (KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(text)!;
            if (g.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= 1;
            if (g.Modifiers.HasFlag(ModifierKeys.Control)) mods |= 2;
            if (g.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= 4;
            if (g.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= 8;
            vk = (uint)KeyInterop.VirtualKeyFromKey(g.Key);
            return vk != 0;
        }
        catch { return false; } // например, буква без модификатора — так нельзя
    }

    /// <summary>Нажатие → "Ctrl+Alt+M"; null, если сочетание недопустимо (нет модификатора).</summary>
    public static string? Format(Key key, ModifierKeys mods)
    {
        try { return new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(key, mods)); }
        catch { return null; }
    }

    /// <summary>Як пише на клавіатурі.</summary>
    public static string Spoken(string keys) => keys.Replace("PrintScreen", "Print Screen").Replace("Snapshot", "Print Screen").Replace("Space", "пробіл");

    public static string Name(HotkeyAction a) => a switch
    {
        HotkeyAction.Toggle => "Показати / сховати",
        HotkeyAction.PlayPause => "Пауза / грати",
        HotkeyAction.Next => "Наступний трек",
        HotkeyAction.PasteNext => "Вставити наступний з черги",
        HotkeyAction.ShowClipboard => "Відкрити буфер обміну",
        HotkeyAction.Strip => "Острівець ↔ смужка",
        HotkeyAction.Search => "Швидкий пошук",
        HotkeyAction.Shot => "Знімок екрана",
        _ => "Попередній трек",
    };
}
