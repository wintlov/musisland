using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Musisland;

/// <summary>
/// Пам'ять у спокої. Після запуску, налаштувань чи перегляду знімків лишається багато сторінок, які згорнутому острівцю не потрібні.
/// Коли він спокійний пів хвилини, один раз прибираємо сміття й віддаємо зайве Windows. Потрібне повертається саме, щойно до нього звернуться.
/// </summary>
public partial class MainWindow
{
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    readonly DispatcherTimer _restTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
    int _calm; // скільки перевірок поспіль спокійно

    void InitRest()
    {
        _restTimer.Tick += (_, _) =>
        {
            var busy = _expanded || !_island || !_clipsWarm || _files is { Fresh: false } ||
                Application.Current.Windows.OfType<Window>().Any(w => w.IsVisible && w is (SettingsWindow or StatsWindow or LyricsWindow or ClipboardWindow or SearchWindow or ShotWindow));
            _calm = busy ? 0 : _calm + 1;
            if (_calm == 3) Rest();
        };
        _restTimer.Start();
    }

    /// <summary>Не в потоці вікна: анімація смужки під музику не має чекати.</summary>
    internal static Task Rest() => Task.Run(() =>
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        SetProcessWorkingSetSize(-1, -1, -1); // -1 — цей самий процес; (-1, -1) — віддати все, що зараз не використовується
    });
}
