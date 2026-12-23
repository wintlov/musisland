using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

/// <summary>
/// Рухи списку буфера: видалений запис від'їжджає вбік, решта змикається, новий опускається зверху, закріплений їде на своє місце.
/// Список щоразу будується наново: Shoot — до перебудови, Play — після неї. Рядок упізнаємо за Tag: запис або назва розділу.
/// </summary>
sealed class ListMotion(StackPanel list, ScrollViewer view, Canvas layer, Func<bool> on)
{
    readonly Dictionary<object, (FrameworkElement Row, double Y, Point At)> _was = [];
    HashSet<ClipItem> _pinned = [];
    bool _ready;

    IEnumerable<FrameworkElement> Rows => list.Children.OfType<FrameworkElement>().Where(r => r.Tag != null);
    bool Seen(double y, double height) => y > -height && y < view.ActualHeight;

    public void Shoot()
    {
        if (!on()) { _ready = false; _was.Clear(); return; }
        if (Rows.FirstOrDefault() is { ActualHeight: 0 }) return; // дві перебудови поспіль: лишаємо попередній знімок
        _was.Clear();
        _ready = true;
        foreach (var r in Rows) _was[r.Tag] = (r, r.TranslatePoint(default, view).Y, r.TranslatePoint(default, layer));
    }

    public void Play()
    {
        var before = _pinned;
        _pinned = Rows.Select(r => r.Tag).OfType<ClipItem>().Where(i => i.Pinned).ToHashSet();
        if (!_ready || list.ActualWidth == 0) return;
        _ready = false;
        // Нові місця рахуємо без UpdateLayout: він намалював би кадр ще до початку руху
        list.Measure(new Size(list.ActualWidth, double.PositiveInfinity));
        var y = list.TranslatePoint(default, view).Y;
        foreach (FrameworkElement r in list.Children)
        {
            var at = y + r.Margin.Top;
            y += r.DesiredSize.Height;
            if (r.Tag == null) continue;
            var moved = _was.Remove(r.Tag, out var old);
            if (!Seen(at, r.DesiredSize.Height) && !(moved && Seen(old.Y, r.DesiredSize.Height))) continue;
            if (!moved) { Enter(r, -26, 0, 420, new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut }); continue; }
            var pin = r.Tag is ClipItem item && before.Contains(item) != item.Pinned;
            if (pin) { Panel.SetZIndex(r, 1); Pop(r); }
            if (Math.Abs(old.Y - at) > 1)
                Slide(r, TranslateTransform.YProperty, Math.Clamp(old.Y - at, -view.ActualHeight, view.ActualHeight), 0, pin ? 460 : 340, new CubicEase { EasingMode = EasingMode.EaseOut });
        }
        var n = 0;
        foreach (var gone in _was.Values.Where(o => Seen(o.Y, o.Row.ActualHeight)).OrderBy(o => o.Y)) Leave(gone.Row, gone.At, 28 * n++);
        _was.Clear();
    }

    /// <summary>Список щойно відкрили: перші рядки з'являються один за одним.</summary>
    public void Cascade()
    {
        if (!on()) return;
        var i = 0;
        foreach (var r in Rows.Take(9)) Enter(r, 16, 28 * i++, 300, new CubicEase { EasingMode = EasingMode.EaseOut });
    }

    /// <summary>Вміст рядка трохи втискається під натиском.</summary>
    public void Press(Border row)
    {
        var size = new ScaleTransform(1, 1);
        (row.Child.RenderTransform, row.Child.RenderTransformOrigin) = (size, new Point(0.5, 0.5));
        void Go(double to, int ms)
        {
            if (!on()) return;
            var a = new DoubleAnimation(to, Ms(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            size.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            size.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        row.PreviewMouseLeftButtonDown += (_, _) => Go(0.96, 90);
        row.PreviewMouseLeftButtonUp += (_, _) => Go(1, 220);
        row.MouseLeave += (_, _) => Go(1, 220);
    }

    static Duration Ms(int ms) => new(TimeSpan.FromMilliseconds(ms));

    static TransformGroup Parts(FrameworkElement r)
    {
        if (r.RenderTransform is TransformGroup g) return g;
        r.RenderTransformOrigin = new Point(0.5, 0.5);
        r.RenderTransform = g = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        return g;
    }

    static void Slide(FrameworkElement r, DependencyProperty axis, double from, double to, int ms, IEasingFunction ease, int begin = 0)
    {
        var move = (TranslateTransform)Parts(r).Children[1];
        move.SetValue(axis, from); // доки чекає своєї черги
        move.BeginAnimation(axis, new DoubleAnimation(to, Ms(ms)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(begin) });
    }

    static void Pop(FrameworkElement r)
    {
        var a = new DoubleAnimation(0.94, 1, Ms(520)) { EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 5 } };
        var size = (ScaleTransform)Parts(r).Children[0];
        size.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    static void Enter(FrameworkElement r, double from, int begin, int ms, IEasingFunction ease)
    {
        Slide(r, TranslateTransform.YProperty, from, 0, ms, ease, begin);
        r.BeginAnimation(UIElement.OpacityProperty, Show(begin, 180, 1));
    }

    /// <summary>Невидимий до begin, тоді проявляється до full; після кінця власна прозорість елемента лишається незмінною.</summary>
    internal static DoubleAnimationUsingKeyFrames Show(int begin, int ms, double full) => new()
    {
        FillBehavior = FillBehavior.Stop,
        KeyFrames =
        {
            new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)),
            new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(begin))),
            new LinearDoubleKeyFrame(full, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(begin + ms))),
        },
    };

    void Leave(FrameworkElement r, Point at, int begin)
    {
        if (VisualTreeHelper.GetParent(r) != null) return;
        r.Width = r.ActualWidth;
        Canvas.SetLeft(r, at.X);
        Canvas.SetTop(r, at.Y);
        r.RenderTransform = Transform.Identity;
        layer.Children.Add(r);
        Slide(r, TranslateTransform.XProperty, 0, -90, 240, new CubicEase { EasingMode = EasingMode.EaseIn }, begin);
        var fade = new DoubleAnimation(1, 0, Ms(220)) { BeginTime = TimeSpan.FromMilliseconds(begin) };
        fade.Completed += (_, _) => layer.Children.Remove(r);
        r.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
