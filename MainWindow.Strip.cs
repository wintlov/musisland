using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

// Смужка під час музики: коли острівець стискається сам, клавішею чи завжди, і хвилі на смужці та капсулі.
public partial class MainWindow
{
    bool _playerVisible, _playerSeen; // вікно плеєра на екрані (підтверджене двома перевірками поспіль) і остання перевірка
    bool? _stripByKey;                // вибір гарячою клавішею; null — діє налаштування
    string? _stripMode;
    StripWindow? _strip;
    double _waveAmp, _waveTime, _waveBass, _waveMid, _pulse = 1;

#if DEBUG
    /// <summary>MUSISLAND_WAVE_DEMO=1 — хвилі від штучного звуку, щоб перевіряти їх без музики.</summary>
    static readonly bool WaveDemo = Environment.GetEnvironmentVariable("MUSISLAND_WAVE_DEMO") != null;
#endif

    bool StripWave => _island && !_expanded && _notch && Settings.Current.StripStyle != "None";
    bool PillWave => _island && !_expanded && !_notch && Settings.Current.LiquidIsland;

    /// <summary>Чи бути смужкою за налаштуваннями, без огляду на клавішу.</summary>
    bool StripBySettings()
    {
        var s = Settings.Current;
        if (s.TimerEnd != null && WidgetsOn && s.WidgetTimer) return false; // відлік таймера має бути видно
        if (_session == null) return s.IdleNotch;
        return s.MusicStrip == "Always" || s.MusicStrip == "Auto" && _playerVisible;
    }

    bool StripWanted()
    {
        if (_timerAlert || _incoming != null || _bridge.Current is { State: TransferState.Running or TransferState.Asking }) return false;
        if (_stripByKey is { } key) return key;
        if (_session == null && _hideTimer.IsEnabled) return _notch; // плеєр на мить зник між треками — не смикаємось
        return StripBySettings();
    }

    /// <summary>Гаряча клавіша «острівець ↔ смужка». Повернулися до того, що й так дає налаштування, — далі знову діє воно.</summary>
    public void ToggleStrip()
    {
        if (!_island) return;
        var next = !_notch;
        _stripByKey = next == StripBySettings() ? null : next;
        if (_expanded) SetExpanded(false);
        UpdateNotch();
    }

    void ApplyStripSettings()
    {
        if (_stripMode != null && _stripMode != Settings.Current.MusicStrip) _stripByKey = null; // новий режим важливіший за клавішу
        _stripMode = Settings.Current.MusicStrip;
        CheckPlayerWindow();
        UpdateNotch();
    }

    /// <summary>Раз на секунду. Зміну приймаємо з другого разу, щоб острівець не блимав під час Alt+Tab.</summary>
    void CheckPlayerWindow()
    {
        if (!_island || !_shown || _session == null || Settings.Current.MusicStrip != "Auto") return;
        var id = _session.SourceAppUserModelId;
        var now = PlayerWindow.IsVisible(name => name.Length > 0 && (AppVolume.KnownProcess(id) == name || AppVolume.Match(id, [name]).Count > 0));
        if (now == _playerSeen && now != _playerVisible) { _playerVisible = now; UpdateNotch(); }
        _playerSeen = now;
    }

    /// <summary>Кадр хвиль. На паузі хвиля вщухає, а не зникає ривком.</summary>
    void WaveFrame(double dt)
    {
        var on = (StripWave || PillWave) && _eqRunning;
        _waveAmp += ((on ? 1 : 0) - _waveAmp) * 0.18;
        if (!on && _waveAmp < 0.02) _waveAmp = 0;
        _waveTime += dt;
        double Follow(double cur, double to) => cur + (to - cur) * (to > cur ? 0.5 : 0.16);
        _waveBass = Follow(_waveBass, _eqRunning ? _eqTarget[0] : 0);
        _waveMid = Follow(_waveMid, _eqRunning ? (_eqTarget[1] + _eqTarget[2]) / 2 : 0);
        _pulse = _beat > 0.35 && _pulse > 0.45 ? 0 : Math.Min(1, _pulse + dt * 1.8);
        ShowWave();
    }

    void ShowWave()
    {
        var w = new WaveState(_waveTime, _waveAmp, _waveBass, _waveMid, _beat, _pulse);
        // Капсула: хвилюється сама маска, тож колір обкладинки продовжується і в хвилі
        Geometry clip = PillWave && _waveAmp > 0 ? LiquidEdge.Outline(_mask.Rect, _mask.RadiusX, LiquidEdge.PillReach, w) : _mask;
        if (!ReferenceEquals(Card.Clip, clip)) Card.Clip = OutlinePath.Data = clip;

        if (StripWave && _shown && _waveAmp > 0)
        {
            _strip ??= new StripWindow(Handle);
            _strip.Show(Card.PointToScreen(new Point(NotchRect.Left, 0)), SizeScale.ScaleX, Root.Opacity, w,
                Settings.Current.AccentFromCover ? _accent : Colors.White);
        }
        else _strip?.HideNow();
    }

    /// <summary>
    /// Хвиля смужки в окремому маленькому вікні: кліки проходять крізь нього до вкладок браузера,
    /// і щокадру перемальовується лише воно, а не все вікно острівця.
    /// </summary>
    sealed class StripWindow : Window
    {
        readonly IntPtr _h;
        readonly View _view = new();
        int _x = int.MinValue, _y;

        public StripWindow(IntPtr owner)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = ShowActivated = false;
            Topmost = true;
            Content = _view;
            var helper = new WindowInteropHelper(this) { Owner = owner }; // вікно власника завжди нижче
            _h = helper.EnsureHandle();
            const long TRANSPARENT = 0x20, TOOLWINDOW = 0x80, NOACTIVATE = 0x08000000;
            SetWindowLongPtr(_h, -20, (IntPtr)((long)GetWindowLongPtr(_h, -20) | TRANSPARENT | TOOLWINDOW | NOACTIVATE));
        }

        public void Show(Point px, double size, double opacity, WaveState w, Color accent)
        {
            Width = (LiquidEdge.StripWidth + 2 * View.Side) * size;
            Height = (LiquidEdge.StripHeight + LiquidEdge.StripReach * LiquidEdge.MaxSwell + 2) * size;
            var scale = MonitorScale(System.Windows.Forms.Screen.FromPoint(new((int)px.X, (int)px.Y + 1)));
            int x = (int)Math.Round(px.X - View.Side * size * scale), y = (int)Math.Round(px.Y);
            if (x != _x || y != _y) SetWindowPos(_h, IntPtr.Zero, _x = x, _y = y, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
            _view.Set(size, w, accent);
            if (IsVisible) return;
            // Спершу маска острівця стискається до смужки, тоді на неї лягає хвиля
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, opacity, Ms(160)) { BeginTime = TimeSpan.FromMilliseconds(240) });
            Opacity = 0;
            Show();
        }

        public void HideNow() { if (IsVisible) Hide(); }

        sealed class View : FrameworkElement
        {
            public const double Side = 8; // запас з боків: хвиля трохи виходить і туди
            double _size = 1;
            WaveState _wave;
            Color _accent;

            public void Set(double size, WaveState w, Color accent) { _size = size; _wave = w; _accent = accent; InvalidateVisual(); }

            protected override void OnRender(DrawingContext dc)
            {
                dc.PushTransform(new ScaleTransform(_size, _size));
                dc.PushTransform(new TranslateTransform(Side, 0));
                LiquidEdge.DrawStrip(dc, Settings.Current.StripStyle, _accent, _wave);
                dc.Pop();
                dc.Pop();
            }
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    }
}
