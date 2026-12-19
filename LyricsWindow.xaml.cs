using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

public enum LyricsStatus { Ready, Loading, NotFound, Disabled }

/// <summary>Текст песни на весь экран: строки крупно, текущая яркая, клик по строке — перемотка, мини-плеер снизу.</summary>
public partial class LyricsWindow : Window
{
    readonly MainWindow _widget;
    List<Lyrics.Line>? _lines;
    int _current = -1;
    int _wanted = -1;
    int _karaokeLine = -1; // строка, разбитая на слова для подсветки
    bool _bgSpinning;

    public LyricsWindow(MainWindow widget)
    {
        InitializeComponent();
        _widget = widget;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.9);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.9);
        KeyDown += OnKey;
        // Кнопки мини-плеера «живые», как в виджете.
        MainWindow.MakeAlive(PrevBtn, -3);
        MainWindow.MakeAlive(PlayBtn, 0);
        MainWindow.MakeAlive(NextBtn, 3);
    }

    /// <summary>Мини-плеер: прогресс, время и кнопка играть/пауза. Живой фон крутится, только пока играет музыка.</summary>
    public double BarWidth => IsVisible ? Progress.ActualWidth : 0;

    /// <summary>Плавное движение полосы: её двигает таймер виджета чаще, чем раз в секунду.</summary>
    public void SetBarFraction(double fraction) => ProgressScale.ScaleX = Math.Clamp(fraction, 0, 1);

    public void SetProgress(double fraction, TimeSpan position, TimeSpan end, bool playing)
    {
        SetBarFraction(fraction);
        ElapsedText.Text = Fmt(position);
        RemainText.Text = "-" + Fmt(end - position);
        PlayIcon.Data = (Geometry)FindResource(playing ? "GeoPause" : "GeoPlay");
        var spin = playing && Settings.Current.AnimatedBackground;
        if (spin == _bgSpinning) return;
        _bgSpinning = spin;
        if (spin)
        {
            var a = new DoubleAnimation(BgRotate.Angle, BgRotate.Angle + 360, TimeSpan.FromSeconds(60)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(a, 24); // медленное размытое движение — больше кадров не нужно
            BgRotate.BeginAnimation(RotateTransform.AngleProperty, a);
        }
        else
        {
            var angle = BgRotate.Angle;
            BgRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            BgRotate.Angle = angle % 360;
        }
    }

    static string Fmt(TimeSpan t) =>
        t < TimeSpan.Zero ? "0:00" : t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    /// <summary>Когда строк нет: значок в круге, заголовок и пояснение.</summary>
    void ShowState(LyricsStatus status)
    {
        StatePanel.Visibility = status == LyricsStatus.Ready ? Visibility.Collapsed : Visibility.Visible;
        StateSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        StateSpin.Angle = 0;
        (StateIcon.Text, StateTitle.Text, StateHint.Text) = status switch
        {
            LyricsStatus.Loading => ("\uE895", "Шукаємо текст…", "Запитуємо lrclib.net"),
            LyricsStatus.Disabled => ("\uE8BD", "Текст пісні вимкнено", "Увімкніть його в налаштуваннях: «Текст пісні» → «Синхронний текст»"),
            _ => ("\uE8BD", "Тексту для цієї пісні немає", "У відкритій базі lrclib.net його поки немає. Для популярних треків текст зазвичай знаходиться."),
        };
        if (status == LyricsStatus.Loading)
            StateSpin.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.2)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    void Progress_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // не перетаскивать окно
        _widget.SeekToFraction(e.GetPosition(Progress).X / Progress.ActualWidth);
    }

    async void Prev_Click(object sender, RoutedEventArgs e) => await _widget.MediaCommand(HotkeyAction.Prev);
    async void Play_Click(object sender, RoutedEventArgs e) => await _widget.MediaCommand(HotkeyAction.PlayPause);
    async void Next_Click(object sender, RoutedEventArgs e) => await _widget.MediaCommand(HotkeyAction.Next);

    public void SetTrack(string title, string artist, ImageSource? cover, ImageSource? background)
    {
        TitleText.Text = title;
        ArtistText.Text = artist;
        CoverBrush.ImageSource = cover;
        BgBrush.ImageSource = background;
    }

    public void SetLyrics(List<Lyrics.Line>? lines, LyricsStatus emptyStatus = LyricsStatus.NotFound)
    {
        _lines = lines;
        _current = -1;
        _karaokeLine = -1;
        Lines.Children.Clear();
        ShowState(lines != null ? LyricsStatus.Ready : emptyStatus);
        if (lines == null) return;
        foreach (var line in lines)
        {
            var at = line.At;
            var tb = new TextBlock
            {
                Text = line.Text, Foreground = Brushes.White, FontSize = 30, FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10), Opacity = 0.3,
                Cursor = Cursors.Hand, Background = Brushes.Transparent, // прозрачный фон — чтобы клик ловился и между буквами
            };
            tb.MouseLeftButtonUp += (_, _) => _widget.SeekTo(at);
            Lines.Children.Add(tb);
        }
        // Подсветка — после раскладки: до неё неизвестны позиции строк для прокрутки.
        Dispatcher.BeginInvoke(() => { _current = -2; SetLine(_wanted); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Подсвечивает строку и плавно прокручивает так, чтобы она была на ~40% высоты.</summary>
    public void SetLine(int index)
    {
        _wanted = index;
        if (_lines == null) return;
        if (index != _current)
        {
            for (var i = 0; i < Lines.Children.Count; i++)
            {
                var target = i == index ? 1.0 : Math.Abs(i - index) == 1 ? 0.45 : 0.3;
                Lines.Children[i].BeginAnimation(OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(300)));
            }
            _current = index;
        }
        ScrollToCurrent(animate: true);
    }

    /// <summary>Караоке в текущей строке: слова загораются по очереди (delays — см. Lyrics.KaraokeDelays).</summary>
    public void SetKaraoke(TimeSpan?[]? delays)
    {
        if (_lines == null) return;
        // Прошлую строку возвращаем к обычному тексту.
        if (_karaokeLine >= 0 && _karaokeLine != _current && _karaokeLine < Lines.Children.Count)
            ((TextBlock)Lines.Children[_karaokeLine]).Text = _lines[_karaokeLine].Text;
        _karaokeLine = -1;
        if (_current < 0 || _current >= Lines.Children.Count) return;
        var tb = (TextBlock)Lines.Children[_current];
        tb.Inlines.Clear();
        var brushes = new List<SolidColorBrush>();
        foreach (var w in Lyrics.Words(_lines[_current].Text))
        {
            var b = new SolidColorBrush(Colors.White);
            brushes.Add(b);
            tb.Inlines.Add(new System.Windows.Documents.Run(w + " ") { Foreground = b });
        }
        _karaokeLine = _current;
        MainWindow.ApplyKaraoke(brushes, delays);
    }

    void ScrollToCurrent(bool animate)
    {
        Lines.Width = Viewport.ActualWidth;
        double y;
        if (_current >= 0 && _current < Lines.Children.Count && Lines.Children[_current] is FrameworkElement el)
        {
            var top = el.TranslatePoint(new Point(0, 0), Lines).Y;
            y = Viewport.ActualHeight * 0.4 - top - el.ActualHeight / 2;
        }
        else y = Viewport.ActualHeight * 0.4; // до первой строки — текст чуть ниже середины
        Scroll.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(y, TimeSpan.FromMilliseconds(animate ? 550 : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    void Viewport_SizeChanged(object sender, SizeChangedEventArgs e) => ScrollToCurrent(animate: false);

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Space: _ = _widget.MediaCommand(HotkeyAction.PlayPause); break;
            case Key.Right: _ = _widget.MediaCommand(HotkeyAction.Next); break;
            case Key.Left: _ = _widget.MediaCommand(HotkeyAction.Prev); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Перетаскивание за пустое место (шапку обрабатывает сама рамка Windows). Клик по строке — это перемотка.</summary>
    void Root_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBlock or System.Windows.Documents.Run) return;
        if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.RoundCorners(new System.Windows.Interop.WindowInteropHelper(this).Handle); // скругление Windows 11
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        // Развёрнутое окно без рамки Windows вылезает за край экрана на ширину рамки — компенсируем отступом.
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
