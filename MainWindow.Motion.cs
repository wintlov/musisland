using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Musisland;

// Рухи: кнопки пружинять, назва перегортається, погода оживає, віджети «булькають» від довгого натискання.
public partial class MainWindow
{
    // ---------- Кнопки ----------

    static readonly DependencyProperty MorphProperty = DependencyProperty.Register("Morph", typeof(double), typeof(MainWindow),
        new PropertyMetadata(0.0, (d, _) => ((MainWindow)d).DrawPlayIcon()));
    // Дві половинки: у паузі — дві риски, у «грати» — ліва й права частини трикутника (координати GeoPause / GeoPlay)
    static readonly Point[][] PauseShape = [[new(1, 0), new(7, 0), new(7, 24), new(1, 24)], [new(15, 0), new(21, 0), new(21, 24), new(15, 24)]];
    static readonly Point[][] PlayShape = [[new(2, 1), new(12, 6.5), new(12, 17.5), new(2, 23)], [new(12, 6.5), new(22, 12), new(22, 12), new(12, 17.5)]];
    bool? _iconPlaying;

    void SetPlayIcon(bool playing)
    {
        if (_iconPlaying == playing) return;
        var first = _iconPlaying == null;
        _iconPlaying = playing;
        double to = playing ? 1 : 0;
        if (first || !Settings.Current.ButtonSpring || !Rich || !_shown || _island && !_expanded)
        {
            BeginAnimation(MorphProperty, null);
            SetValue(MorphProperty, to);
            DrawPlayIcon();
            return;
        }
        BeginAnimation(MorphProperty, new DoubleAnimation(to, Ms(280)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        PlayIcon.RenderTransformOrigin = new Point(0.5, 0.5);
        var pop = new ScaleTransform();
        PlayIcon.RenderTransform = pop;
        Spring(pop, 0.72, 1);
    }

    void DrawPlayIcon()
    {
        var t = (double)GetValue(MorphProperty);
        if (t is 0 or 1) { PlayIcon.Data = (Geometry)FindResource(t == 1 ? "GeoPause" : "GeoPlay"); return; }
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (var half = 0; half < 2; half++)
            {
                Point P(int i) => PlayShape[half][i] + (PauseShape[half][i] - PlayShape[half][i]) * t;
                c.BeginFigure(P(0), true, true);
                for (var i = 1; i < 4; i++) c.LineTo(P(i), true, true);
            }
        g.Freeze();
        PlayIcon.Data = g;
    }

    /// <summary>Стрілка штовхається в бік перемикання і пружинить назад.</summary>
    void Nudge(Button b, int side)
    {
        if (!Settings.Current.ButtonSpring || !Rich) return;
        var move = new TranslateTransform();
        ((UIElement)b.Content).RenderTransform = move;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new EasingDoubleKeyFrame(side * 9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620)), new ElasticEase { Oscillations = 2, Springiness = 5 }));
        move.BeginAnimation(TranslateTransform.XProperty, a);
    }

    // ---------- Назва пісні ----------

    /// <summary>Старий рядок виїжджає вгору, новий в'їжджає знизу. Викликати ДО зміни тексту.</summary>
    void RollText(TextBlock text, string next, int delay)
    {
        if (!Settings.Current.TitleRoll || !Rich || !_shown || text.Text.Length == 0 || text.Text == next || text.Parent is not Canvas host || host.ActualHeight == 0) return;
        var h = host.ActualHeight;
        var old = new TextBlock { Text = text.Text, Foreground = text.Foreground, FontSize = text.FontSize, FontWeight = text.FontWeight, RenderTransform = new TranslateTransform(((TranslateTransform)text.RenderTransform).X, 0) };
        host.Children.Add(old);
        var begin = TimeSpan.FromMilliseconds(delay);
        var leave = new DoubleAnimation(0, -h, Ms(260)) { BeginTime = begin, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        leave.Completed += (_, _) => host.Children.Remove(old);
        old.BeginAnimation(Canvas.TopProperty, leave);
        old.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(260)) { BeginTime = begin });
        var enter = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        enter.KeyFrames.Add(new DiscreteDoubleKeyFrame(h, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        enter.KeyFrames.Add(new LinearDoubleKeyFrame(h, KeyTime.FromTimeSpan(begin + TimeSpan.FromMilliseconds(150))));
        enter.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(begin + TimeSpan.FromMilliseconds(620)), new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut }));
        text.BeginAnimation(Canvas.TopProperty, enter);
    }

    // ---------- Погода ----------

    sealed class CountText : TextBlock
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(CountText),
            new PropertyMetadata(double.NaN, (d, e) => ((CountText)d).Text = Weather.Degrees((double)e.NewValue)));
    }

    CountText? _wxTemp;
    Panel? _wxHours;
    bool _widgetsWereOpen;

    /// <summary>Вкладку «Віджети» щойно відкрили або закрили.</summary>
    void WatchWidgets()
    {
        if (WidgetsOpen == _widgetsWereOpen) return;
        _widgetsWereOpen = WidgetsOpen;
        if (_widgetsWereOpen) { PlayWeather(); WeatherTick(); }
    }

    void PlayWeather()
    {
        if (_wxTemp == null || _weather is not { } w || !Settings.Current.WeatherMotion || !Rich) return;
        _wxTemp.BeginAnimation(CountText.ValueProperty, new DoubleAnimation(w.Temp - (w.Temp < 0 ? -8 : 8), w.Temp, Ms(900)) { BeginTime = TimeSpan.FromMilliseconds(120), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        for (var i = 0; i < _wxHours?.Children.Count; i++)
        {
            var col = (UIElement)_wxHours.Children[i];
            var rise = new TranslateTransform(0, 16);
            col.RenderTransform = rise;
            col.Opacity = 0;
            var begin = TimeSpan.FromMilliseconds(220 + i * 75);
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Ms(460)) { BeginTime = begin, EasingFunction = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut } });
            col.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Ms(240)) { BeginTime = begin });
        }
    }

    // ---------- Довге натискання на віджети ----------

    readonly ScaleTransform _hold = new();
    readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(480) };
    Point _holdAt;

    void InitHold()
    {
        WidgetsPanel.RenderTransform = _hold;
        WidgetsPanel.RenderTransformOrigin = new Point(0.5, 0.5);
        WidgetsPanel.Background = Brushes.Transparent; // щоб ловити натискання й між віджетами
        _holdTimer.Tick += (_, _) => { EndHold(); ToggleWidgetEditor(); };
        // Кнопки всередині забирають натискання собі, сюди доходить лише вільне місце
        WidgetsPanel.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _holdAt = e.GetPosition(this);
            WidgetsPanel.CaptureMouse();
            _holdTimer.Start();
            if (Rich) Squeeze(0.94, 480, new QuadraticEase { EasingMode = EasingMode.EaseOut });
        };
        WidgetsPanel.MouseMove += (_, e) =>
        {
            if (!_holdTimer.IsEnabled || (e.GetPosition(this) - _holdAt).Length < 6) return;
            LetGo();
            if (e.LeftButton == MouseButtonState.Pressed) BeginDrag(); // потягнули — рухаємо острівець, як і раніше
        };
        WidgetsPanel.MouseLeftButtonUp += (_, e) => { if (_holdTimer.IsEnabled) { e.Handled = true; LetGo(); } };
        WidgetsPanel.LostMouseCapture += (_, _) => { if (_holdTimer.IsEnabled) LetGo(); };
    }

    void EndHold()
    {
        _holdTimer.Stop();
        WidgetsPanel.ReleaseMouseCapture();
    }

    void LetGo()
    {
        EndHold();
        Squeeze(1, 260, new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut });
    }

    void Squeeze(double to, int ms, IEasingFunction ease)
    {
        var a = new DoubleAnimation(to, Ms(ms)) { EasingFunction = ease };
        _hold.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        _hold.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>«Бульк»: ширина й висота пружинять у протифазі, як крапля.</summary>
    void ToggleWidgetEditor()
    {
        EditWidgets(() => _widgetEdit = !_widgetEdit);
        if (!Rich) { Squeeze(1, 0, new QuadraticEase()); return; }
        ElasticEase Drop() => new() { Oscillations = 2, Springiness = 4 };
        _hold.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.07, 1, Ms(750)) { EasingFunction = Drop() });
        _hold.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.86, 1, Ms(750)) { EasingFunction = Drop() });
        var i = 0;
        foreach (UIElement row in WidgetsContent.Children)
        {
            var show = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            show.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            show.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(35 * i))));
            show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(35 * i++ + 200))));
            row.BeginAnimation(OpacityProperty, show);
        }
    }
}
