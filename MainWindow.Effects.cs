using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

// Прикраси: обкладинка перелітає з капсули в картку, перегортається з новим треком, смуга пісні хвилюється, файл падає в острівець.
public partial class MainWindow
{
    // ---------- Обкладинка перелітає ----------

    const double CoverSize = 58;
    readonly ScaleTransform _flySize = new(1, 1, CoverSize / 2, CoverSize / 2);
    readonly TranslateTransform _flyAt = new();
    int _fly; // номер польоту: старий, якого перервали, нічого вже не вмикає

    void FlyCoverTo(bool open, bool strip)
    {
        if (!Settings.Current.CoverFly || !Rich || !_shown || MediaPart.Visibility != Visibility.Visible || _flipping || CoverBrush.ImageSource is not { } image) { LandCover(); return; }
        var half = new Vector(CoverSize / 2, CoverSize / 2);
        var big = Cover.TranslatePoint((Point)half, FullContent) + new Vector(FullContent.Margin.Left, FullContent.Margin.Top) - half;
        var small = (strip ? new Point(CardWidth / 2, 2) : PillCover.TranslatePoint(new Point(PillCover.Width / 2, PillCover.Height / 2), Card)) - half;
        double smallSize = strip ? 0.1 : PillCover.Width / CoverSize;
        var midair = FlyCover.Visibility == Visibility.Visible; // розвернули на льоту — летимо з того самого місця
        var (at, size) = midair ? (new Point(_flyAt.X, _flyAt.Y), _flySize.ScaleX) : open ? (small, smallSize) : (big, CoverTarget);
        var (toAt, toSize) = open ? (big, CoverTarget) : (small, smallSize);

        FlyCover.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        FlyCover.RenderTransform = new TransformGroup { Children = { _flySize, _flyAt } };
        FlyCover.Visibility = Visibility.Visible;
        Cover.BeginAnimation(OpacityProperty, null); // прозорість могла тримати анімація появи обкладинки
        Cover.Opacity = PillCover.Opacity = 0;
        var ms = strip ? IslandFlow.Milliseconds(Settings.Current.FlowStyle, !open) : open ? 440 : 300;
        IEasingFunction ease = open ? new BackEase { Amplitude = 0.25, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut };
        DoubleAnimation To(double from, double to)
        {
            var a = new DoubleAnimation(from, to, Ms((int)ms)) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(a, FlowRate);
            return a;
        }
        var id = ++_fly;
        var done = To(at.X, toAt.X);
        done.Completed += (_, _) => { if (id == _fly) LandCover(); };
        _flyAt.BeginAnimation(TranslateTransform.XProperty, done);
        _flyAt.BeginAnimation(TranslateTransform.YProperty, To(at.Y, toAt.Y));
        _flySize.BeginAnimation(ScaleTransform.ScaleXProperty, To(size, toSize));
        _flySize.BeginAnimation(ScaleTransform.ScaleYProperty, To(size, toSize));
        var radius = To(FlyShape.RadiusX == 0 ? (open ? CoverSize / 2 : 12) : FlyShape.RadiusX, open ? 12 : CoverSize / 2);
        FlyShape.BeginAnimation(RectangleGeometry.RadiusXProperty, radius);
        FlyShape.BeginAnimation(RectangleGeometry.RadiusYProperty, radius);
        // Смужка чорна й без обкладинки: у ній вона тане, з неї проявляється
        FlyCover.BeginAnimation(OpacityProperty, strip ? new DoubleAnimation(open && !midair ? 0 : 1, open ? 1 : 0, Ms((int)ms / 3)) { BeginTime = TimeSpan.FromMilliseconds(open ? 0 : ms * 0.6) } : null);
    }

    void LandCover()
    {
        FlyCover.Visibility = Visibility.Collapsed;
        Cover.Opacity = PillCover.Opacity = 1;
    }

    // ---------- Нова обкладинка перегортається ----------

    int _flip;
    bool _flipping;

    /// <param name="swap">Поставити нові картинки. Викликаємо, коли обкладинка стоїть ребром.</param>
    void FlipCover(Action swap)
    {
        var id = ++_flip;
        _flipping = true;
        LandCover(); // політ сховав би перегортання під собою
        var edge = new DoubleAnimation(0, Ms(190)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
        edge.Completed += (_, _) =>
        {
            if (id != _flip) return;
            swap();
            var back = new DoubleAnimation(0, 1, Ms(380)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
            back.Completed += (_, _) => { if (id == _flip) _flipping = false; };
            CoverFlip.BeginAnimation(ScaleTransform.ScaleXProperty, back);
            PillFlip.BeginAnimation(ScaleTransform.ScaleXProperty, back);
        };
        PillFlip.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, Ms(190)));
        CoverFlip.BeginAnimation(ScaleTransform.ScaleXProperty, edge);
    }

    /// <summary>Старий колір тла розчиняється в новому.</summary>
    void MeltBackground(ImageSource? old)
    {
        if (old == null || BgRect.Visibility != Visibility.Visible) return;
        BgOld.Fill = new ImageBrush(old) { Stretch = Stretch.UniformToFill };
        BgOld.RenderTransform = BgRotate;
        var fade = new DoubleAnimation(1, 0, Ms(900));
        Timeline.SetDesiredFrameRate(fade, 30);
        var id = _flip;
        fade.Completed += (_, _) => { if (id == _flip || BgOld.Opacity == 0) BgOld.Fill = null; };
        BgOld.BeginAnimation(OpacityProperty, fade);
    }

    // ---------- Жива смуга пісні ----------

    double _barAmp;

    bool BarWaveOn => Settings.Current.LiveBar && Rich && _shown && Sounding && (!_island || _expanded) && MediaPart.Visibility == Visibility.Visible;

    void BarFrame()
    {
        if (!_shown || _island && !_expanded || MediaPart.Visibility != Visibility.Visible) _barAmp = 0;
        else _barAmp += ((BarWaveOn ? 1 : 0) - _barAmp) * 0.15;
        if (!BarWaveOn && _barAmp < 0.02) _barAmp = 0;
        var width = ProgressFill.Width;
        var show = _barAmp > 0 && width > 8;
        ProgressFill.Opacity = show ? 0 : 1;
        if (!show) { BarWave.Data = null; return; }
        var over = ProgressHost.IsMouseOver;
        BarWave.StrokeThickness = over ? 8 : 5;
        // Спокійна хвиля завжди, а на гучному вона вища. Кінці притиснуті до смуги
        var amp = _barAmp * Math.Min(3.4, 1.1 + 1.6 * _waveMid + 1.4 * _waveBass);
        double left = BarWave.StrokeThickness / 2, right = Math.Max(left + 1, width - left);
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (var x = left; ; x = Math.Min(right, x + 2.5))
            {
                var hold = Math.Min(1, Math.Min(x - left, right - x) / 12);
                var p = new Point(x, 8 + amp * hold * Math.Sin(x * 0.27 - _waveTime * 5));
                if (x == left) c.BeginFigure(p, false, false); else c.LineTo(p, true, true);
                if (x >= right) break;
            }
        g.Freeze();
        BarWave.Data = g;
    }

    // ---------- Файл падає в острівець ----------

    /// <summary>Картка тягнеться до файлу, який несуть.</summary>
    void LeanTo(Point? file)
    {
        if (file != null && !(Settings.Current.DropFall && Rich)) return;
        var to = file is { } p ? new Vector(Math.Clamp((p.X - CardWidth / 2) / (CardWidth / 2), -1, 1) * 7, Math.Clamp(p.Y / Math.Max(1, _fullHeight), 0, 1) * 6) : default;
        IEasingFunction ease = file != null ? new QuadraticEase { EasingMode = EasingMode.EaseOut } : new ElasticEase { Oscillations = 1, Springiness = 5 };
        CardShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(to.X, Ms(file != null ? 160 : 500)) { EasingFunction = ease });
        if (_expanded && !_flowing) CardShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to.Y, Ms(file != null ? 160 : 500)) { EasingFunction = ease });
    }

    /// <summary>Файл відпустили: мініатюра падає в кишеню, острівець її «ковтає».</summary>
    void SwallowFile(string path, Point from)
    {
        if (!Settings.Current.DropFall || !Rich) return;
        const double size = 60;
        var photo = IsVisual(path);
        var pic = new Border { CornerRadius = new CornerRadius(13), Child = Glyph(System.IO.Directory.Exists(path) ? "\uE8B7" : "\uE8A5", 26, Brushes.White) };
        _ = LoadThumb(pic, path, photo);
        var scale = new ScaleTransform(1.15, 1.15);
        var tile = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(13), Background = CardBack, Child = pic, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5) };
        FlyLayer.Children.Add(tile);
        var to = new Point(CardWidth / 2, 96);
        DoubleAnimation Move(double a, double b, IEasingFunction ease) => new(a - size / 2, b - size / 2, Ms(600)) { EasingFunction = ease };
        tile.BeginAnimation(Canvas.LeftProperty, Move(from.X, to.X, new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        // Спершу трохи вгору, тоді вниз — як кинутий м'яч
        tile.BeginAnimation(Canvas.TopProperty, Move(from.Y, to.Y, new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseIn }));
        var shrink = new DoubleAnimation(0.12, Ms(320)) { BeginTime = TimeSpan.FromMilliseconds(300), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        shrink.Completed += (_, _) =>
        {
            FlyLayer.Children.Remove(tile);
            var gulp = new ElasticEase { Oscillations = 2, Springiness = 5, EasingMode = EasingMode.EaseOut };
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.045, 1, Ms(650)) { EasingFunction = gulp });
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, Ms(650)) { EasingFunction = gulp });
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink.Clone());
    }
}
