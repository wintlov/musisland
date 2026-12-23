using System.Diagnostics;

namespace Musisland;

// Економний режим: коли ПК зайнятий грою чи важкою роботою, прикраси завмирають, а програма поступається процесором.
public partial class MainWindow
{
    bool _eco;
    (long Idle, long Total) _loadPrev;
    int _busy; // скільки секунд поспіль ПК завантажений (з'являється за 5 с, зникає за 10)

    /// <summary>Прикраси можна показувати: не економимо, і Windows не просить обходитися без анімацій.</summary>
    bool Rich => !_eco && System.Windows.SystemParameters.ClientAreaAnimation;

    /// <summary>Частота переходів. Із запасом над частотою монітора: рівно 144 на моніторі 143 Гц щоразу пропускало б кадри.</summary>
    int FlowRate => _eco ? 60 : 300;

    /// <summary>Раз на секунду.</summary>
    void CheckEco()
    {
        var mode = Settings.Current.EcoMode;
        var on = mode == "Always" || mode == "Auto" && (Busy() || Native.FullscreenAppInFront() == true
            || Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On);
        if (on == _eco) return;
        _eco = on;
        _liveTimer.Interval = TimeSpan.FromMilliseconds(on ? 66 : 33);
        try { Process.GetCurrentProcess().PriorityClass = on ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal; }
        catch (System.ComponentModel.Win32Exception) { } // політика ПК не дозволяє — обійдемося
        UpdateEq();
    }

    bool Busy()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return false;
        var total = kernel + user; // kernel уже містить idle
        var load = total > _loadPrev.Total && _loadPrev.Total > 0 ? 1 - (double)(idle - _loadPrev.Idle) / (total - _loadPrev.Total) : 0;
        _loadPrev = (idle, total);
        _busy = load > 0.8 ? Math.Min(15, _busy + 1) : load < 0.6 ? Math.Max(0, _busy - 1) : _busy;
        return _eco ? _busy > 0 : _busy >= 5;
    }
}
