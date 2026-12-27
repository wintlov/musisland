using System.Runtime.InteropServices;
using System.Text;

namespace Musisland;

/// <summary>Вызовы Windows API, которых нет в WPF.</summary>
static class Native
{
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    /// <summary>
    /// Полноэкранное приложение (игра, видео на весь экран) на переднем плане?
    /// null — на переднем плане наше собственное окно (настройки, меню): состояние не меняем.
    /// </summary>
    public static bool? FullscreenAppInFront()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var pid);
        // Попереду наше вікно: гра триває, лише поки її власне вікно досі на весь екран.
        // Інакше острівець, сховавшись, сам опинявся попереду й уже не повертався.
        if (pid == Environment.ProcessId) return _game != IntPtr.Zero && Covers(_game) ? null : false;
        _game = Covers(h) ? h : IntPtr.Zero;
        return _game != IntPtr.Zero;
    }

    static IntPtr _game;
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

    static bool Covers(IntPtr h)
    {
        if (!IsWindowVisible(h) || DwmGetWindowAttribute(h, 14 /* CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        if (IsZoomed(h)) return false; // развёрнутое окно чуть вылезает за экран, но это не полноэкранный режим
        var cls = new StringBuilder(64);
        GetClassName(h, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false; // рабочий стол и панель задач
        if (!GetWindowRect(h, out var r)) return false;
        var mi = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(h, 2 /* NEAREST */), ref mi)) return false;
        var m = mi.Monitor;
        if (!OneMonitor(r.Left, r.Top, r.Right, r.Bottom, m.Left, m.Top, m.Right, m.Bottom)) return false;
        GetWindowThreadProcessId(h, out var pid);
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); return !NotGame(p.ProcessName); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; } // щойно закрилася
    }

    /// <summary>Накриває рівно один монітор. Вікно на кілька моніторів одразу — це вибір ділянки для знімка, а не гра.</summary>
    internal static bool OneMonitor(int l, int t, int r, int b, int ml, int mt, int mr, int mb) =>
        l <= ml && t <= mt && r >= mr && b >= mb && r - l < (mr - ml) * 1.2 && b - t < (mb - mt) * 1.2;

    /// <summary>Знімки екрана й сама Windows теж накривають увесь екран.</summary>
    internal static bool NotGame(string process) => process.ToLowerInvariant() is "sharex" or "snippingtool" or "screenclippinghost" or "screensketch" or "greenshot"
        or "lightshot" or "flameshot" or "picpick" or "snagit32" or "snagitcapture" or "monosnap"
        or "explorer" or "searchhost" or "startmenuexperiencehost" or "shellexperiencehost" or "lockapp" or "textinputhost";

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    public static void Tap(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }

    /// <summary>Порожня клавіша посеред Win/Alt-сполучення: інакше після нього відкриється «Пуск» або меню програми.</summary>
    public static void MaskModifiers()
    {
        Tap(0xE8); // код, який Windows не призначила жодній клавіші
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    /// <summary>Скруглённые углы Windows 11 для окна без стандартной рамки.</summary>
    public static void RoundCorners(IntPtr h)
    {
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;
        var v = DWMWCP_ROUND;
        DwmSetWindowAttribute(h, DWMWA_WINDOW_CORNER_PREFERENCE, ref v, sizeof(int));
    }

    /// <summary>Тимчасово дозволити вікну фокус (набір у полі пошуку) і повернути «не забирати фокус».</summary>
    public static void SetNoActivate(IntPtr h, bool on)
    {
        const int GWL_EXSTYLE = -20;
        const long WS_EX_NOACTIVATE = 0x08000000;
        var style = (long)GetWindowLongPtr(h, GWL_EXSTYLE);
        SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)(on ? style | WS_EX_NOACTIVATE : style & ~WS_EX_NOACTIVATE));
    }

    /// <summary>Клик по окну не забирает фокус: игра или поле ввода под виджетом остаются активными.</summary>
    public static void MakeNoActivate(IntPtr h)
    {
        const int GWL_EXSTYLE = -20;
        const long WS_EX_NOACTIVATE = 0x08000000;
        SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)((long)GetWindowLongPtr(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE));
    }
}
