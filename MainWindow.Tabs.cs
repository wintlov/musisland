using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Musisland;

// Вкладки розкритого острівця: підсвітка перетікає до натиснутої, вміст з'їжджає в її бік, картка м'яко міняє висоту.
public partial class MainWindow
{
    (Border Tab, TextBlock Label, IslandTab Id, string Icon, string Name)[] _tabs = [];
    readonly Dictionary<IslandTab, ScaleTransform> _tabIcons = [];
    string? _tabsLook;                                     // що зараз намальовано: перебудовуємо лише за змін
    (IslandTab Tab, ImageSource Image, Point At)? _tabShot; // знімок вкладки, з якої йдемо

    bool TabMotion => Settings.Current.TabSlide && Rich;

    void InitTabs()
    {
        // У тому порядку, як стоять на панелі: від нього залежить, у який бік з'їжджає вміст
        _tabs = [(TabMedia, TabMediaText, IslandTab.Media, "\uEC4F", "Медіа"), (TabShelf, TabShelfText, IslandTab.Shelf, "\uE7B8", "Полиця"),
            (TabClip, TabClipText, IslandTab.Clip, "\uE77F", "Буфер"), (TabWidgets, TabWidgetsText, IslandTab.Widgets, "\uECA5", "Віджети"),
            (TabDevices, TabDevicesText, IslandTab.Devices, "\uE8EA", "Пристрої")];
        foreach (var t in _tabs)
        {
            System.Windows.Automation.AutomationProperties.SetName(t.Tab, t.Name);
            var press = new ScaleTransform(1, 1);
            t.Tab.RenderTransformOrigin = new Point(0.5, 0.5);
            t.Tab.RenderTransform = press;
            t.Tab.PreviewMouseLeftButtonDown += (_, _) => { if (TabMotion) Spring(press, 0.86, 1); };
            // Значок і назва живуть разом; назва без значка — старий вигляд
            var icon = Glyph(t.Icon, 13, Brushes.White);
            icon.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(TextBlock.Foreground)) { Source = t.Label });
            icon.RenderTransformOrigin = new Point(0.5, 0.5);
            icon.RenderTransform = _tabIcons[t.Id] = new ScaleTransform(1, 1);
            t.Tab.Child = null;
            t.Label.VerticalAlignment = VerticalAlignment.Center;
            t.Tab.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, t.Label } };
        }
        TabBar.Loaded += (_, _) => { _tabsLook = null; ShowTabs(_shownTab, animate: false); };
    }

    UIElement PanelOf(IslandTab tab) => tab switch
    {
        IslandTab.Media => MediaPart, IslandTab.Shelf => ShelfPanel, IslandTab.Clip => ClipPanel, IslandTab.Widgets => WidgetsPanel, _ => DevicesPanel,
    };

    /// <summary>Малює панель вкладок. Вимкнені значки — самі назви.</summary>
    void ShowTabs(IslandTab open, bool animate)
    {
        var icons = Settings.Current.TabIcons;
        var look = $"{open} {icons} " + string.Concat(_tabs.Select(t => t.Tab.Visibility == Visibility.Visible ? '1' : '0'));
        if (look == _tabsLook) return;
        _tabsLook = look;
        animate &= TabMotion;
        TextBlock? closing = null;
        double closingWidth = 0;
        foreach (var t in _tabs)
        {
            var on = t.Id == open;
            t.Label.Foreground = on ? Brushes.White : TabOffText;
            t.Label.Text = t.Name;
            if (animate && icons && !on && t.Label.Visibility == Visibility.Visible) (closing, closingWidth) = (t.Label, t.Label.ActualWidth);
            t.Label.BeginAnimation(WidthProperty, null);
            t.Label.Padding = new Thickness(icons ? 6 : 0, 0, 0, 1);
            t.Label.Visibility = on || !icons ? Visibility.Visible : Visibility.Collapsed;
            ((StackPanel)t.Tab.Child).Children[0].Visibility = icons ? Visibility.Visible : Visibility.Collapsed;
            t.Tab.Padding = icons ? new Thickness(11, 4, 11, 4) : new Thickness(9, 3, 9, 3);
            t.Tab.ToolTip = icons && !on ? t.Name : null;
        }
        TabBar.UpdateLayout(); // куди все стане в кінці
        var cur = _tabs.First(t => t.Id == open);
        if (cur.Tab.ActualWidth == 0) return; // вікно ще не розкладено
        var to = new Rect(cur.Tab.TranslatePoint(default, TabThumbHost), new Size(cur.Tab.ActualWidth, cur.Tab.ActualHeight));
        var from = TabThumbRect.Rect;
        if (!animate || from.Width == 0)
        {
            TabThumbRect.BeginAnimation(RectangleGeometry.RectProperty, null);
            TabThumbRect.Rect = to;
            return;
        }
        // Підсвітка спершу витягується до нової вкладки, тоді підтягує хвіст — як крапля
        var stretched = Rect.Union(from, to);
        stretched.Inflate(0, -2);
        var flow = new RectAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new EasingRectKeyFrame(stretched, TimeSpan.FromMilliseconds(140), new QuadraticEase { EasingMode = EasingMode.EaseOut }),
                new EasingRectKeyFrame(to, TimeSpan.FromMilliseconds(420), new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }),
            },
        };
        Timeline.SetDesiredFrameRate(flow, FlowRate);
        TabThumbRect.BeginAnimation(RectangleGeometry.RectProperty, flow);
        Spring(_tabIcons[open], 0.6, 1);
        if (!icons) return;
        // Назва виростає зі значка, а стара ховається у свій
        DoubleAnimation Grow(double a, double b) => new(a, b, Ms(260)) { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        cur.Label.BeginAnimation(WidthProperty, Grow(0, cur.Label.ActualWidth));
        if (closing == null) return;
        closing.Visibility = Visibility.Visible;
        var hide = Grow(closingWidth, 0);
        hide.Completed += (_, _) => { if (_tabsLook == look) closing.Visibility = Visibility.Collapsed; };
        closing.BeginAnimation(WidthProperty, hide);
    }

    /// <summary>Знімок відкритої вкладки. Робимо до перебудови вмісту — потім старого вигляду вже не буде.</summary>
    void CaptureTab()
    {
        _tabShot = null;
        if (!TabMotion || !_expanded || _flowing || !_shown || PanelOf(_shownTab) is not FrameworkElement { IsVisible: true, ActualHeight: > 0 } panel) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX;
        var bounds = new Rect(0, 0, panel.ActualWidth, panel.ActualHeight);
        var moved = panel.RenderTransform.Value; // попередній перехід ще триває — беремо місце без зсуву
        // Пензель малює елемент разом із його місцем у батьківському, тож віконце зсуваємо туди ж
        var place = VisualTreeHelper.GetOffset(panel) + new Vector(moved.OffsetX, moved.OffsetY);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
            dc.DrawRectangle(new VisualBrush(panel) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = Rect.Offset(bounds, place) }, null, bounds);
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * scale), (int)Math.Ceiling(bounds.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(drawing);
        bmp.Freeze();
        _tabShot = (_shownTab, bmp, panel.TranslatePoint(default, FullContent) - new Vector(moved.OffsetX, moved.OffsetY));
    }

    /// <summary>Вміст вкладки змінився: старий від'їжджає, новий заїжджає з боку натиснутої вкладки.</summary>
    void SlideTab(IslandTab from, IslandTab to)
    {
        var panel = (FrameworkElement)PanelOf(to);
        var shot = _tabShot;
        _tabShot = null;
        if (shot is not { } s || s.Tab != from)
        {
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(220)));
            return;
        }
        var dir = Array.FindIndex(_tabs, t => t.Id == to) > Array.FindIndex(_tabs, t => t.Id == from) ? 1 : -1;
        const int ms = 420;
        DoubleAnimation Move(double a, double b)
        {
            var anim = new DoubleAnimation(a, b, Ms(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Timeline.SetDesiredFrameRate(anim, FlowRate);
            return anim;
        }

        TabGhost.Source = s.Image;
        Canvas.SetLeft(TabGhost, s.At.X);
        Canvas.SetTop(TabGhost, s.At.Y);
        var away = new TranslateTransform();
        TabGhost.RenderTransform = away;
        away.BeginAnimation(TranslateTransform.XProperty, Move(0, -dir * CardWidth));
        var fade = new DoubleAnimation(1, 0, Ms(340));
        fade.Completed += (_, _) => { if (TabGhost.Source == s.Image) TabGhost.Source = null; };
        TabGhost.BeginAnimation(OpacityProperty, fade);

        var come = new TranslateTransform(dir * CardWidth, 0);
        panel.RenderTransform = come;
        panel.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX);
        var arrive = Move(dir * CardWidth, 0);
        arrive.Completed += (_, _) =>
        {
            if (panel.RenderTransform != come) return; // уже їде знову
            panel.RenderTransform = Transform.Identity;
            panel.CacheMode = null;
        };
        come.BeginAnimation(TranslateTransform.XProperty, arrive);
        panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, Ms(260)));

        HoldHeight(ms);
    }

    /// <summary>Вікно на час переходу лишається високим, інакше нижчий вміст обрізало б ривком.</summary>
    void HoldHeight(int ms)
    {
        Card.MinHeight = Math.Max(_fullHeight, Card.ActualHeight);
        FullContent.UpdateLayout();
        _fullHeight = FullContent.ActualHeight + FullContent.Margin.Top + FullContent.Margin.Bottom;
        SetMask(FullRect, Math.Min(CornerSetting, _fullHeight / 2), ms, new CubicEase { EasingMode = EasingMode.EaseOut });
        _tabHeightTimer.Stop();
        _tabHeightTimer.Start();
    }

    readonly System.Windows.Threading.DispatcherTimer _tabHeightTimer = new() { Interval = TimeSpan.FromMilliseconds(460) };
}
