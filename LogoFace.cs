using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

/// <summary>Живий логотип «Моноброва»: зіниці стежать за мишкою, а під нею самою брова танцює й очі кліпають. Нерухомий вигляд збігається з logo.svg.</summary>
public class LogoFace : FrameworkElement
{
    const double RestX = 0.8, RestY = 0.5; // куди дивиться, коли мишки немає
    static DependencyProperty P(string name, double rest) => DependencyProperty.Register(name, typeof(double), typeof(LogoFace), new FrameworkPropertyMetadata(rest, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly DependencyProperty LookX = P("LookX", RestX), LookY = P("LookY", RestY), Brow = P("Brow", 0), Lid = P("Lid", 0);
    static readonly Geometry Hair = Geometry.Parse("M14 40C14 30 22 26 34 27C48 28 52 35 60 35C68 35 72 28 86 27C98 26 106 30 106 40C106 49 98 51 87 49C75 47 70 53 60 53C50 53 45 47 33 49C22 51 14 49 14 40Z");
    static readonly Brush Face = B(0xFF, 0x5B, 0x35), Ink = B(0x14, 0x14, 0x14), White = B(0xFF, 0xF6, 0xE6);
    static readonly Pen Shut = ShutPen();
    static Brush B(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }
    static Pen ShutPen() { var p = new Pen(Ink, 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
    long _busyTill; // поки грає виступ, за мишкою не стежимо

    static bool On => Settings.Current.LiveLogo && SystemParameters.ClientAreaAnimation;

    /// <param name="x">Погляд −1..1.</param><param name="brow">Наскільки брова піднята, 0..1.</param><param name="lid">Очі: 0 відкриті, 1 заплющені.</param>
    public static void Draw(DrawingContext dc, double size, double x, double y, double brow, double lid)
    {
        dc.PushTransform(new ScaleTransform(size / 120, size / 120));
        dc.DrawRoundedRectangle(Face, null, new Rect(0, 0, 120, 120), 30, 30);
        dc.PushTransform(new TranslateTransform(0, -9 * brow));
        dc.PushTransform(new RotateTransform(-5 * brow, 60, 40));
        dc.DrawGeometry(Ink, null, Hair);
        dc.Pop();
        dc.Pop();
        foreach (var cx in new[] { 41.0, 79.0 })
        {
            if (lid > 0.85) { dc.DrawLine(Shut, new Point(cx - 11, 76), new Point(cx + 11, 76)); continue; }
            var eye = new EllipseGeometry(new Point(cx, 74), 15, 17 * (1 - lid));
            dc.DrawGeometry(White, null, eye);
            dc.PushClip(eye);
            dc.DrawEllipse(Ink, null, new Point(cx + 7.5 * x, 74 + 8 * y), 7.5, 7.5);
            dc.Pop();
        }
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc) =>
        Draw(dc, ActualWidth, (double)GetValue(LookX), (double)GetValue(LookY), (double)GetValue(Brow), (double)GetValue(Lid));

    void Look(double x, double y, int ms)
    {
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(LookX, new DoubleAnimation(x, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        BeginAnimation(LookY, new DoubleAnimation(y, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
    }

    /// <param name="mouse">Мишка відносно логотипа.</param>
    public void Follow(Point mouse)
    {
        if (!On || Environment.TickCount64 < _busyTill) return;
        var v = new Vector(mouse.X - ActualWidth / 2, mouse.Y - ActualHeight * 0.62) / 90;
        if (v.Length > 1) v.Normalize();
        Look(v.X, v.Y, 110);
    }

    public void Rest() => Look(RestX, RestY, 300);

    /// <summary>Погляд ліворуч і праворуч, брова підстрибує, наприкінці кліпає.</summary>
    public void Play()
    {
        if (!On || Environment.TickCount64 < _busyTill) return;
        _busyTill = Environment.TickCount64 + 1500;
        void Run(DependencyProperty p, params (int At, double To)[] keys)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            foreach (var (at, to) in keys)
                a.KeyFrames.Add(new EasingDoubleKeyFrame(to, TimeSpan.FromMilliseconds(at), new SineEase { EasingMode = EasingMode.EaseInOut }));
            BeginAnimation(p, a);
        }
        Run(LookX, (130, -1), (480, -1), (640, 1), (1000, 1), (1200, 0));
        Run(LookY, (130, -0.2), (480, -0.2), (560, -0.6), (640, -0.2), (1000, -0.2), (1200, 0.2));
        Run(Brow, (150, 1), (300, 0.15), (450, 1), (600, 0.15), (750, 1), (1000, 1), (1200, 0));
        Run(Lid, (1080, 0), (1170, 1), (1230, 1), (1340, 0));
    }
}
