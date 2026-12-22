using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Musisland;

/// <summary>Чи видно зараз на екрані вікно плеєра: не згорнуте й не закрите іншими вікнами.</summary>
static class PlayerWindow
{
    public readonly record struct Box(int Left, int Top, int Right, int Bottom)
    {
        public bool Has(double x, double y) => x >= Left && x < Right && y >= Top && y < Bottom;
    }

    /// <summary>Частка вікна (0..1), яку справді видно: на моніторі й не під вікнами, що лежать вище.</summary>
    internal static double VisibleShare(Box w, IReadOnlyList<Box> above, IReadOnlyList<Box> screens)
    {
        const int N = 8;
        var seen = 0;
        for (var i = 0; i < N; i++)
            for (var j = 0; j < N; j++)
            {
                var x = w.Left + (w.Right - w.Left) * (i + 0.5) / N;
                var y = w.Top + (w.Bottom - w.Top) * (j + 0.5) / N;
                if (screens.Any(s => s.Has(x, y)) && !above.Any(a => a.Has(x, y))) seen++;
            }
        return (double)seen / (N * N);
    }

    /// <param name="isPlayer">Чи належить плееру процес із таким іменем.</param>
    public static bool IsVisible(Func<string, bool> isPlayer)
    {
        var screens = System.Windows.Forms.Screen.AllScreens.Select(s => new Box(s.Bounds.Left, s.Bounds.Top, s.Bounds.Right, s.Bounds.Bottom)).ToList();
        var above = new List<Box>();
        var found = false;
        EnumWindows((h, _) => // іде згори вниз
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            const long TRANSPARENT = 0x20, TOOLWINDOW = 0x80, NOACTIVATE = 0x08000000;
            if (((long)GetWindowLongPtr(h, -20) & (TRANSPARENT | TOOLWINDOW | NOACTIVATE)) != 0) return true; // оверлеї й панелі
            if (DwmGetWindowAttribute(h, 14 /* CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true; // інший робочий стіл, приспаний UWP
            if (DwmGetWindowAttribute(h, 9 /* EXTENDED_FRAME_BOUNDS */, out Box b, 16) != 0) return true;
            if (b.Right - b.Left < 120 || b.Bottom - b.Top < 80) return true;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() is "Progman" or "WorkerW") return true;
            // Вікно програми з Store належить ApplicationFrameHost, а сама програма — у дочірньому вікні
            var owner = cls.ToString() == "ApplicationFrameWindow" && FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null) is var core && core != IntPtr.Zero ? core : h;
            // Чверті досить, щоб побачити, що грає
            if (isPlayer(ProcessName(owner)) && VisibleShare(b, above, screens) >= 0.25) { found = true; return false; }
            above.Add(b);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static string ProcessName(IntPtr h)
    {
        GetWindowThreadProcessId(h, out var pid);
        var p = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (p == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            var n = sb.Capacity;
            return QueryFullProcessImageName(p, 0, sb, ref n) ? Path.GetFileNameWithoutExtension(sb.ToString()) : "";
        }
        finally { CloseHandle(p); }
    }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Box v, int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] static extern bool QueryFullProcessImageName(IntPtr p, uint flags, StringBuilder s, ref int n);
}
