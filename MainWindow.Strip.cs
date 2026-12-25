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
    string? _stripMode;
    StripWindow? _strip;
    long _stripReady;                 // коли смужка вже стиснулася і на неї можна класти хвилю
    double _waveAmp, _waveTime, _waveBass, _waveMid, _pulse = 1;

#if DEBUG
    /// <summary>MUSISLAND_WAVE_DEMO=1 — хвилі від штучного звуку, щоб перевіряти їх без музики.</summary>
    static readonly bool WaveDemo = Environment.GetEnvironmentVariable("MUSISLAND_WAVE_DEMO") != null;
    bool Sounding => _playing || WaveDemo;
#else
    bool Sounding => _playing;
#endif

    bool StripWave => _island && !_expanded && _notch && _note == null && !_eco && Settings.Current.StripStyle != "None";
    bool PillWave => _island && !_expanded && !_notch && !_glowOn && !TimerLineOn && !_eco && Settings.Current.LiquidIsland; // обводка передачі лягає на рівний край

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
        if (_timerAlert || _incoming != null || _doneShown || ActiveTransfer != null) return false;
        if (Settings.Current.StripByKey is { } key) return key;
        if (_session == null && _hideTimer.IsEnabled) return _notch; // плеєр на мить зник між треками — не смикаємось
        return StripBySettings();
    }

    /// <summary>Гаряча клавіша «острівець ↔ смужка». Повернулися до того, що й так дає налаштування, — далі знову діє воно.</summary>
    public void ToggleStrip()
    {
        if (!_island) return;
        var next = !_notch;
        Settings.Current.StripByKey = next == StripBySettings() ? null : next;
        Settings.Current.Save();
        if (_expanded) SetExpanded(false);
        UpdateNotch();
    }

    void ApplyStripSettings()
    {
        if (_stripMode != null && _stripMode != Settings.Current.MusicStrip) Settings.Current.StripByKey = null; // новий режим важливіший за клавішу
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

    void FadeInk(bool on, int ms)
    {
        Ink.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? LiquidEdge.BodyColor : Color.FromArgb(_inkAlpha, 0, 0, 0), Ms(ms)));
        Gloss(on ? 1 : 0);
    }

    /// <summary>Відблиск скла, світлий край і спалахи в такт лежать поверх затемнення. На смужці (ink = 1) їх немає: вона завжди чорна.</summary>
    void Gloss(double ink)
    {
        GlassSheen.Opacity = 1 - ink;
        var edge = ((SolidColorBrush)OutlinePath.Stroke).Color.A;
        OutlinePath.Opacity = 1 - ink * (1 - Math.Min(1, 0x26 / (double)edge));
        if (ink > 0) BgPulse.Opacity = 0;
    }

    // ---------- Перетікання картки в смужку ----------

    static readonly DependencyProperty FlowProperty = DependencyProperty.Register("Flow", typeof(double), typeof(MainWindow),
        new PropertyMetadata(0.0, (d, _) => ((MainWindow)d).FlowFrame()));
    bool _flowing;

    /// <summary>Один годинник на форму, колір і вміст. Розвернули на півдорозі — їдемо назад із того самого місця.</summary>
    void StartFlow(bool closing)
    {
        if (!_flowing)
        {
            _flowing = true;
            DrawTimerLine();
            FullContent.BeginAnimation(OpacityProperty, null);
            CardShift.BeginAnimation(TranslateTransform.YProperty, null);
            Ink.BeginAnimation(SolidColorBrush.ColorProperty, null);
            // Вміст на час переходу — готова картинка: її прозорість і розмір міняються без перемальовування тексту
            FullContent.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX);
            FullContent.RenderTransformOrigin = new Point(0.5, 0);
            FullContent.RenderTransform = _flowScale;
            BeginAnimation(FlowProperty, null);
            SetValue(FlowProperty, closing ? 0.0 : 1.0);
            FlowFrame();
        }
        PillContent.BeginAnimation(OpacityProperty, null);
        PillContent.Opacity = 0;
        _strip?.HideNow();
        double from = (double)GetValue(FlowProperty), to = closing ? 1 : 0;
        var ms = IslandFlow.Milliseconds(Settings.Current.FlowStyle, closing) * Math.Max(0.35, Math.Abs(to - from));
        _stripReady = Environment.TickCount64 + (long)ms;
        var a = new DoubleAnimation(from, to, Ms((int)ms)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(a, FlowRate);
        a.Completed += (_, _) => { if (_flowing && (double)GetValue(FlowProperty) == to && _expanded != closing) EndFlow(); };
        BeginAnimation(FlowProperty, a);
    }

    readonly ScaleTransform _flowScale = new();

    void FlowFrame()
    {
        if (!_flowing) return;
        var p = (double)GetValue(FlowProperty);
        Card.Clip = OutlinePath.Data = IslandFlow.Shape(Settings.Current.FlowStyle, FullRect, Math.Min(CornerSetting, _fullHeight / 2), NotchRect, p);
        var ink = IslandFlow.Ink(p);
        var body = LiquidEdge.BodyColor;
        Ink.Color = Color.FromArgb((byte)(_inkAlpha + (0xFF - _inkAlpha) * ink), (byte)(body.R * ink), (byte)(body.G * ink), (byte)(body.B * ink));
        Gloss(ink);
        FullContent.Opacity = IslandFlow.Content(p);
        _flowScale.ScaleX = _flowScale.ScaleY = 0.9 + 0.1 * IslandFlow.Content(p);
        CardShift.Y = -6 / SizeScale.ScaleY * IslandFlow.S(0.35, 1, p);
    }

    /// <summary>Віддає форму звичайній масці. Викликається в кінці, а також коли посеред переходу знадобилась капсула.</summary>
    void EndFlow()
    {
        if (!_flowing) return;
        var p = (double)GetValue(FlowProperty);
        _flowing = false;
        BeginAnimation(FlowProperty, null);
        FullContent.CacheMode = null;
        FullContent.RenderTransform = null;
        FullContent.Opacity = _expanded ? 1 : 0;
        var strip = p > 0.5;
        SetMask(strip ? NotchRect : FullRect, strip ? 6 : Math.Min(CornerSetting, _fullHeight / 2), 0);
        Card.Clip = OutlinePath.Data = _mask;
        FadeInk(strip, 0);
        ShiftCard(strip, 0);
    }

    /// <summary>Кадр хвиль. На паузі хвиля вщухає, а не зникає ривком.</summary>
    void WaveFrame(double dt)
    {
        var on = (StripWave && Environment.TickCount64 >= _stripReady || PillWave) && _eqRunning;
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
        if (_flowing) return; // формою зараз керує перетікання
        // Капсула: хвилюється сама маска, тож колір обкладинки продовжується і в хвилі
        Geometry clip = PillWave && _waveAmp > 0 ? LiquidEdge.Outline(_mask.Rect, _mask.RadiusX, LiquidEdge.PillReach, w) : _mask;
        if (!ReferenceEquals(Card.Clip, clip)) Card.Clip = OutlinePath.Data = clip;

        if (StripWave && _shown && _waveAmp > 0)
        {
            _strip ??= new StripWindow(Handle);
            _strip.Show(Card.PointToScreen(new Point(NotchRect.Left, 0)), SizeScale.ScaleX, Root.Opacity, w,
                Settings.Current.AccentFromCover ? _accent : Colors.White, Settings.Current.StripColorRim);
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

        public void Show(Point px, double size, double opacity, WaveState w, Color accent, bool rim)
        {
            Width = (LiquidEdge.StripWidth + 2 * View.Side) * size;
            Height = (LiquidEdge.StripHeight + LiquidEdge.StripReach * LiquidEdge.MaxSwell + 2) * size;
            var scale = MonitorScale(System.Windows.Forms.Screen.FromPoint(new((int)px.X, (int)px.Y + 1)));
            int x = (int)Math.Round(px.X - View.Side * size * scale), y = (int)Math.Round(px.Y);
            if (x != _x || y != _y) SetWindowPos(_h, IntPtr.Zero, _x = x, _y = y, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
            _view.Set(size, w, accent, rim);
            Opacity = opacity;
            if (!IsVisible) Show();
        }

        public void HideNow() { if (IsVisible) Hide(); }

        sealed class View : FrameworkElement
        {
            public const double Side = 8; // запас з боків: хвиля трохи виходить і туди
            double _size = 1;
            WaveState _wave;
            Color _accent;
            bool _rim;

            public void Set(double size, WaveState w, Color accent, bool rim) { _rim = rim; _size = size; _wave = w; _accent = accent; InvalidateVisual(); }

            protected override void OnRender(DrawingContext dc)
            {
                dc.PushTransform(new ScaleTransform(_size, _size));
                dc.PushTransform(new TranslateTransform(Side, 0));
                LiquidEdge.DrawStrip(dc, Settings.Current.StripStyle, _accent, _wave, _rim);
                dc.Pop();
                dc.Pop();
            }
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    }
}
