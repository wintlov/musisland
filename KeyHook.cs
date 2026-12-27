using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Musisland;

public enum HookKey { None, OpenClipboard, Up, Down, Paste, CopyOnly, Pin, Delete, Close, Typing, Mark, Shot }

/// <summary>
/// Перехоплення кількох клавіш для вікна буфера, яке не забирає фокус (як Win+V у Windows):
/// Win+V замість системного буфера (якщо ввімкнено) і стрілки/Enter/Esc, поки вікно видно.
/// Решта клавіш проходить повз: нічого не записується й не зберігається.
/// Працює в окремому потоці — інакше заминка інтерфейсу гальмувала б набір тексту в усій системі.
/// </summary>
sealed class KeyHook(Action<HookKey> onKey)
{
    volatile bool _winV, _nav, _marks, _shot;
    uint _threadId;

    /// <summary>winV — забрати Win+V собі; nav — вікно буфера видно і воно без фокуса; marks — пробіл позначає запис; shot — Print Screen наш.</summary>
    public void Set(bool winV, bool nav, bool marks, bool shot)
    {
        _shot = shot;
        _marks = marks;
        _winV = winV;
        _nav = nav;
        var need = winV || nav || shot;
        if (need && _threadId == 0)
        {
            using var ready = new ManualResetEventSlim();
            new Thread(() => Run(ready)) { IsBackground = true, Name = "KeyHook" }.Start();
            ready.Wait();
        }
        else if (!need && _threadId != 0)
        {
            PostThreadMessage(_threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
            _threadId = 0;
        }
    }

    /// <summary>Що означає натискання. None — клавіша не наша, віддаємо її програмі.</summary>
    public static HookKey Decide(int vk, bool win, bool ctrl, bool alt, bool shift, bool winV, bool nav, bool marks, bool shot) => vk switch
    {
        // Лише сам Print Screen: Alt+PrtSc, Win+PrtSc тощо лишаються Windows та іншим програмам
        (int)Hotkeys.PrintScreen when shot && !win && !ctrl && !alt && !shift => HookKey.Shot,
        0x56 when winV && win && !ctrl && !alt && !shift => HookKey.OpenClipboard,
        _ when !nav || win || alt => HookKey.None,
        0x26 when !ctrl && !shift => HookKey.Up,
        0x28 when !ctrl && !shift => HookKey.Down,
        0x0D when !shift => ctrl ? HookKey.CopyOnly : HookKey.Paste,
        0x1B when !ctrl && !shift => HookKey.Close,
        0x50 when ctrl && !shift => HookKey.Pin,
        0x2E when shift && !ctrl => HookKey.Delete,
        0x20 when marks && !ctrl && !shift => HookKey.Mark,
        // Почали друкувати у своїй програмі — вікно ховається, а сама клавіша йде програмі. Інакше наступний Enter вставив би запис
        0x08 or 0x20 or (>= 0x30 and <= 0x5A) or (>= 0x60 and <= 0x6F) or (>= 0xBA and <= 0xE2) when !ctrl => HookKey.Typing,
        _ => HookKey.None,
    };

    void Run(ManualResetEventSlim ready)
    {
        var swallowed = new HashSet<int>(); // натиснуті клавіші, які ми забрали: їхнє відпускання теж забираємо
        HookProc proc = (code, wParam, lParam) =>
        {
            if (code == 0)
            {
                var vk = Marshal.ReadInt32(lParam);
                if ((int)wParam is 0x0101 or 0x0105) { if (swallowed.Remove(vk)) return 1; }
                else
                {
                    var key = Decide(vk, Held(0x5B) || Held(0x5C), Held(0x11), Held(0x12), Held(0x10), _winV, _nav, _marks, _shot);
                    if (key == HookKey.Typing) { onKey(key); return CallNextHookEx(IntPtr.Zero, code, wParam, lParam); }
                    var repeat = swallowed.Contains(vk);
                    // Утримання повторює лише стрілки: Win+V не повинен блимати вікном, а Enter — вставляти двічі
                    if (key != HookKey.None && (!repeat || key is HookKey.Up or HookKey.Down))
                    {
                        if (key == HookKey.OpenClipboard) Native.MaskModifiers();
                        onKey(key);
                    }
                    if (key != HookKey.None || repeat) { swallowed.Add(vk); return 1; }
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        };
        _threadId = GetCurrentThreadId();
        var hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) Debug.WriteLine($"KeyHook: {Marshal.GetLastWin32Error()}");
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // створює чергу повідомлень, щоб WM_QUIT не загубився
        ready.Set();
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
        GC.KeepAlive(proc);
    }

    static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}
