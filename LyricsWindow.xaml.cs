using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

/// <summary>Текст песни на весь экран: строки крупно, текущая яркая, клик по строке — перемотка.</summary>
public partial class LyricsWindow : Window
{
    readonly MainWindow _widget;
    List<Lyrics.Line>? _lines;
    int _current = -1;
    int _wanted = -1;
    int _karaokeLine = -1; // строка, разбитая на слова для подсветки // строка, которую надо подсветить (запоминаем, пока строки ещё не разложены)

    public LyricsWindow(MainWindow widget)
    {
        InitializeComponent();
        _widget = widget;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.9);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.9);
        KeyDown += OnKey;
    }

    public void SetTrack(string title, string artist, ImageSource? cover, ImageSource? background)
    {
        TitleText.Text = title;
        ArtistText.Text = artist;
        CoverBrush.ImageSource = cover;
        BgBrush.ImageSource = background;
    }

    public void SetLyrics(List<Lyrics.Line>? lines)
    {
        _lines = lines;
        _current = -1;
        _karaokeLine = -1;
        Lines.Children.Clear();
        EmptyText.Visibility = lines == null ? Visibility.Visible : Visibility.Collapsed;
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
