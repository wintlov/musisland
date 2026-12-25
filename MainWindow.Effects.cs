using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Musisland;

/// <summary>Форма живої смуги пісні: дві хвилі різної довжини, що біжать із різною швидкістю, — тому малюнок не повторюється.</summary>
static class LiveWave
{
    /// <param name="loud">Гучність 0..1: на гучному хвиля вища.</param>
    public static double Y(double x, double full, double at, double time, double loud)
    {
        var ends = Math.Min(1, Math.Min(x, full - x) / 14);                  // кінці притиснуті
        var near = x <= at ? 0.7 + 0.3 * Math.Exp((x - at) / 40) : 0.35 + 0.65 * Math.Exp((at - x) / 28); // найжвавіша там, де зараз грає
        return (2.3 + 3.4 * loud) * ends * near * (0.68 * Math.Sin(x * 0.16 - time * 4.2) + 0.32 * Math.Sin(x * 0.31 - time * 6.7 + 1));
    }
}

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
        EndTurn();
        FlyCover.Visibility = Visibility.Collapsed;
        Cover.Opacity = PillCover.Opacity = 1;
    }

    // ---------- Нова обкладинка перегортається ----------

    int _flip;
    bool _flipping;

    /// <param name="swap">Поставити нові картинки. Викликаємо, коли обкладинка стоїть ребром.</param>
    void FlipCover(Action swap)
    {
        LandCover(); // політ сховав би перегортання під собою
        var id = ++_flip;
        _flipping = true;
        var (old, oldPill) = (CoverBrush.ImageSource, PillCoverBrush.ImageSource);
        swap();
        // Капсула: маленьке коло просто стискається й розгортається вже новим
        var newPill = PillCoverBrush.ImageSource;
        PillCoverBrush.ImageSource = oldPill;
        var edge = new DoubleAnimation(0, Ms(190)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
        edge.Completed += (_, _) =>
        {
            if (id != _flip) return;
            PillCoverBrush.ImageSource = newPill;
            var back = new DoubleAnimation(0, 1, Ms(380)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
            back.Completed += (_, _) => { if (id == _flip) _flipping = false; };
            PillFlip.BeginAnimation(ScaleTransform.ScaleXProperty, back);
        };
        PillFlip.BeginAnimation(ScaleTransform.ScaleXProperty, edge);
        if (old != null && CoverBrush.ImageSource is { } fresh && (!_island || _expanded) && MediaPart.Visibility == Visibility.Visible) TurnCover(old, fresh);
    }

    /// <summary>Картка: справжній поворот в об'ємі. Обкладинка підіймається, обертається (на ребрі темніша), трохи проскакує і сідає.</summary>
    void TurnCover(ImageSource old, ImageSource fresh)
    {
        const double pad = 2; // прозорі поля згладжують краї повороту
        var px = VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX * 1.25;
        GeometryModel3D Side(ImageSource image, bool back)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawRoundedRectangle(new ImageBrush(image) { Stretch = Stretch.UniformToFill }, null, new Rect(pad, pad, CoverSize, CoverSize), 12, 12);
            var side = CoverSize + 2 * pad;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(side * px), (int)Math.Ceiling(side * px), 96 * px, 96 * px, PixelFormats.Pbgra32);
            bmp.Render(v);
            double h = side / 2, r = back ? -h : h; // зворотний бік дивиться від нас, доки не обернеться
            var mesh = new MeshGeometry3D { Positions = [new(-r, h, 0), new(-r, -h, 0), new(r, -h, 0), new(r, h, 0)], TextureCoordinates = [new(0, 0), new(0, 1), new(1, 1), new(1, 0)], TriangleIndices = [0, 1, 2, 0, 2, 3] };
            return new GeometryModel3D(mesh, new DiffuseMaterial(new ImageBrush(bmp)));
        }
        const double far = 170;
        var turn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        var both = new Model3DGroup { Children = { Side(old, false), Side(fresh, true) }, Transform = new RotateTransform3D(turn) };
        var light = new Model3DGroup { Children = { new AmbientLight(Color.FromRgb(110, 110, 110)), new DirectionalLight(Color.FromRgb(145, 145, 145), new Vector3D(0, 0, -1)), both } };
        var camera = new PerspectiveCamera(new Point3D(0, 0, far), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 2 * Math.Atan(CoverTurn.Width / 2 / far) * 180 / Math.PI);
        CoverTurn.Camera = camera;
        CoverTurn.Children.Clear();
        CoverTurn.Children.Add(new ModelVisual3D { Content = light });
        CoverTurn.RenderTransform = new ScaleTransform(CoverTarget, CoverTarget);
        CoverTurn.Visibility = Visibility.Visible;
        Cover.BeginAnimation(OpacityProperty, null);
        Cover.Opacity = 0;

        var id = _flip;
        var spin = new DoubleAnimationUsingKeyFrames { KeyFrames = {
            new EasingDoubleKeyFrame(194, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), new QuadraticEase { EasingMode = EasingMode.EaseInOut }),
            new EasingDoubleKeyFrame(180, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(780)), new SineEase { EasingMode = EasingMode.EaseInOut }) } };
        spin.Completed += (_, _) => { if (id == _flip) EndTurn(); };
        var rise = new DoubleAnimationUsingKeyFrames { KeyFrames = {
            new EasingDoubleKeyFrame(16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)), new SineEase { EasingMode = EasingMode.EaseOut }),
            new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(640)), new SineEase { EasingMode = EasingMode.EaseInOut }) } };
        var lift = new TranslateTransform3D();
        both.Transform = new Transform3DGroup { Children = { new RotateTransform3D(turn), lift } };
        turn.BeginAnimation(AxisAngleRotation3D.AngleProperty, spin);
        lift.BeginAnimation(TranslateTransform3D.OffsetZProperty, rise);
    }

    void EndTurn()
    {
        if (CoverTurn.Visibility != Visibility.Visible) return;
        CoverTurn.Visibility = Visibility.Collapsed;
        CoverTurn.Children.Clear();
        Cover.Opacity = 1;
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
        double full = ProgressHost.ActualWidth, at = Math.Clamp(ProgressFill.Width, 0, Math.Max(0, full));
#if DEBUG
        if (Environment.GetEnvironmentVariable("MUSISLAND_FX_DEMO") == "bar") at = full * 0.4; // видно й зіграну, і решту
#endif
        var show = _barAmp > 0 && full > 20;
        // Сірої смуги під хвилею немає: уся пісня — одна жива лінія, зіграна частина яскрава, решта — приглушена
        BarTrack.Opacity = show ? 1 - _barAmp : 1;
        ProgressFill.Opacity = show ? 0 : 1;
        BarLive.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) { BarWave.Data = BarRest.Data = BarEcho.Data = null; return; }
        var over = ProgressHost.IsMouseOver;
        BarWave.StrokeThickness = over ? 6 : 4;
        BarRest.StrokeThickness = over ? 5 : 3;
        BarRest.Opacity = BarEcho.Opacity = 0.32 * _barAmp;
        var loud = Math.Min(1, 0.55 * _waveMid + 0.55 * _waveBass);
        double Y(double x, double side) => 8 + side * _barAmp * LiveWave.Y(x, full, at, _waveTime, loud);
        StreamGeometry Line(double from, double to, double side)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
                for (var x = from; ; x = Math.Min(to, x + 2.5))
                {
                    if (x == from) c.BeginFigure(new(x, Y(x, side)), false, false); else c.LineTo(new(x, Y(x, side)), true, true);
                    if (x >= to) break;
                }
            g.Freeze();
            return g;
        }
        BarWave.Data = Line(2, Math.Max(2.1, at), 1);
        BarRest.Data = Line(Math.Min(at, full - 2.1), full - 2, 1);
        BarEcho.Data = Line(2, full - 2, -0.7);
        Canvas.SetLeft(BarDot, at - BarDot.Width / 2);
        Canvas.SetTop(BarDot, Y(at, 1) - BarDot.Height / 2);
    }

    // ---------- Файл падає в острівець ----------

    Vector _lean;

    /// <summary>Картка тягнеться до файлу, який несуть.</summary>
    void LeanTo(Point? file)
    {
        if (file != null && !(Settings.Current.DropFall && Rich)) return;
        var to = file is { } p ? new Vector(Math.Clamp((p.X - CardWidth / 2) / (CardWidth / 2), -1, 1) * 7, Math.Clamp(p.Y / Math.Max(1, _fullHeight), 0, 1) * 6) : default;
        if (file != null && (to - _lean).Length < 0.5) return; // OLE шле це на кожен рух миші й чекає на відповідь
        _lean = to;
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
