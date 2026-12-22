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
        if (pid == Environment.ProcessId) return null;
        var cls = new StringBuilder(64);
        GetClassName(h, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false; // рабочий стол и панель задач
        if (IsZoomed(h)) return false; // развёрнутое окно чуть вылезает за экран, но это не полноэкранный режим
        if (!GetWindowRect(h, out var r)) return false;
        var mi = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(h, 2 /* NEAREST */), ref mi)) return false;
        var m = mi.Monitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    /// <summary>Порожня клавіша посеред Win/Alt-сполучення: інакше після нього відкриється «Пуск» або меню програми.</summary>
    public static void MaskModifiers()
    {
        keybd_event(0xE8, 0, 0, UIntPtr.Zero); // 0xE8 — код, який Windows не призначила жодній клавіші
        keybd_event(0xE8, 0, 2, UIntPtr.Zero);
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
