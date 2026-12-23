using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Musisland;

/// <summary>Живий логотип «Моноброва»: час від часу грає короткий виступ, а без руху мишки позіхає й засинає. Нерухомий вигляд збігається з logo.svg.</summary>
public class LogoFace : FrameworkElement
{
    public enum Act { None, Dance, Wink, Surprise, Laugh, Around, Yawn, Sleep }

    /// <param name="X">Погляд −1..1.</param>
    public record struct Pose(double X, double Y)
    {
        public double Brow, LidL, LidR, Open, Smile, Wide, Bob; // Open — рот «О», Wide — великі очі, Bob — підстрибування
        public double? Dream;                                   // секунди сну: летять «z»
    }

    public static readonly Pose Rest = new(0.8, 0.5);
    static readonly Act[] Shows = [Act.Dance, Act.Wink, Act.Surprise, Act.Laugh, Act.Around];
    const double SleepAfter = 20;

    static readonly Geometry Hair = Geometry.Parse("M14 40C14 30 22 26 34 27C48 28 52 35 60 35C68 35 72 28 86 27C98 26 106 30 106 40C106 49 98 51 87 49C75 47 70 53 60 53C50 53 45 47 33 49C22 51 14 49 14 40Z");
    static readonly Brush Skin = B(0xFF, 0x5B, 0x35), Ink = B(0x14, 0x14, 0x14), White = B(0xFF, 0xF6, 0xE6), Dream = B(0xFF, 0xB1, 0x99);
    static readonly Pen Line = Round(5);
    static readonly Typeface Letters = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static Brush B(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }
    static Pen Round(double w) { var p = new Pen(Ink, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

    // ---------- виступи ----------

    public static double Length(Act a) => a switch { Act.Dance => 1.5, Act.Wink => 1.2, Act.Surprise => 1.7, Act.Laugh => 1.8, Act.Around => 3, Act.Yawn => 2.4, Act.Sleep => double.MaxValue, _ => 0 };

    /// <summary>0 → 1 між a і b, тримається, 1 → 0 між c і d.</summary>
    static double Hump(double t, double a, double b, double c, double d) => IslandFlow.S(a, b, t) * (1 - IslandFlow.S(c, d, t));

    /// <summary>Поза на t-й секунді виступу; починається й закінчується в rest.</summary>
    public static Pose At(Act act, double t, Pose rest)
    {
        var p = rest;
        void Gaze(double x, double y, double k) { p.X += (x - p.X) * k; p.Y += (y - p.Y) * k; }
        switch (act)
        {
            case Act.Dance:
                Gaze(-1, -0.2, Hump(t, 0, 0.13, 0.48, 0.64));
                Gaze(1, -0.2, Hump(t, 0.48, 0.64, 1.1, 1.3));
                p.Brow = t < 1.2 ? Math.Abs(Math.Sin(t / 1.2 * 4 * Math.PI)) : 0;
                p.LidL = p.LidR = Hump(t, 1.2, 1.28, 1.34, 1.45);
                break;
            case Act.Wink:
                Gaze(0.2, 0, Hump(t, 0, 0.15, 0.95, 1.15));
                p.LidR = Hump(t, 0.2, 0.32, 0.65, 0.8);
                p.Brow = 0.7 * Hump(t, 0.15, 0.32, 0.65, 0.9);
                p.Smile = Hump(t, 0.15, 0.35, 0.95, 1.15);
                break;
            case Act.Surprise:
                Gaze(0, -0.1, Hump(t, 0, 0.12, 1.4, 1.65));
                p.Open = 0.85 * Hump(t, 0.08, 0.24, 1.2, 1.5);
                p.Brow = 1.5 * Hump(t, 0, 0.16, 1.2, 1.5);
                p.Wide = Hump(t, 0, 0.16, 1.2, 1.5);
                p.LidL = p.LidR = Hump(t, 0.7, 0.76, 0.8, 0.88);
                break;
            case Act.Laugh:
                var joy = Hump(t, 0, 0.2, 1.45, 1.75);
                Gaze(0, 0, joy);
                p.LidL = p.LidR = 0.95 * joy;
                p.Smile = joy;
                p.Brow = 0.4 * joy;
                p.Bob = joy * Math.Abs(Math.Sin(t * 13));
                break;
            case Act.Around:
                Gaze(-1, 0, Hump(t, 0.1, 0.35, 0.9, 1.15));
                Gaze(1, 0, Hump(t, 0.9, 1.15, 1.7, 1.95));
                Gaze(0.2, -1, Hump(t, 1.7, 1.95, 2.5, 2.8));
                p.Brow = 0.7 * Hump(t, 1.75, 2, 2.4, 2.7);
                break;
            case Act.Yawn:
                Gaze(0, 0.6, IslandFlow.S(0, 0.5, t));
                p.Open = Hump(t, 0.3, 0.9, 1.5, 2);
                p.Brow = 0.8 * p.Open;
                p.LidL = p.LidR = Math.Max(0.8 * p.Open, IslandFlow.S(1.8, 2.3, t));
                break;
            case Act.Sleep:
                (p.X, p.Y) = (0, 0.6);
                p.LidL = p.LidR = 1;
                p.Brow = 0.18 * Math.Sin(t * 1.6);
                p.Dream = t;
                break;
        }
        return p;
    }

    public static void Draw(DrawingContext dc, double size, Pose p)
    {
        dc.PushTransform(new ScaleTransform(size / 120, size / 120));
        dc.PushTransform(new TranslateTransform(0, -5 * p.Bob));
        dc.DrawRoundedRectangle(Skin, null, new Rect(0, 0, 120, 120), 30, 30);
        dc.PushTransform(new TranslateTransform(0, -9 * p.Brow));
        dc.PushTransform(new RotateTransform(-5 * Math.Min(1, p.Brow), 60, 40));
        dc.DrawGeometry(Ink, null, Hair);
        dc.Pop();
        dc.Pop();
        // Коли з'являється рот, очі трохи підіймаються, щоб дати йому місце
        var y = 74 - 5 * Math.Max(p.Open, p.Smile);
        foreach (var (cx, lid) in new[] { (41.0, p.LidL), (79.0, p.LidR) })
        {
            if (lid > 0.85)
            {
                // Під час сміху заплющене око вигнуте догори, уві сні — донизу
                var bend = p.Smile > 0.3 ? -9 : p.Dream != null ? 7 : 0;
                dc.DrawGeometry(null, Line, Curve(cx - 11, cx + 11, y + 3 - bend / 3.0, bend));
                continue;
            }
            var eye = new EllipseGeometry(new Point(cx, y), 15 + 1.5 * p.Wide, (17 + 1.5 * p.Wide) * (1 - lid));
            dc.DrawGeometry(White, null, eye);
            dc.PushClip(eye);
            var pupil = 7.5 - 2 * p.Wide;
            dc.DrawEllipse(Ink, null, new Point(cx + 7.5 * p.X, y + 8 * p.Y), pupil, pupil);
            dc.Pop();
        }
        if (p.Open > 0.05) dc.DrawEllipse(Ink, null, new Point(60, 101), 5 + 5 * p.Open, 11 * p.Open);
        else if (p.Smile > 0.05) dc.DrawGeometry(null, Line, Curve(60 - 14 * p.Smile, 60 + 14 * p.Smile, 98, 12 * p.Smile));
        dc.Pop();
        if (p.Dream is { } d)
            for (var i = 0; i < 2; i++)
            {
                var k = (d / 2.6 + i * 0.5) % 1;
                if (d < i * 1.3) continue;
                dc.PushOpacity(Math.Sin(k * Math.PI));
                dc.DrawText(new FormattedText("z", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Letters, 28 + 14 * k, Dream, 1), new Point(98 + 24 * k, -4 - 26 * k));
                dc.Pop();
            }
        dc.Pop();
    }

    static Geometry Curve(double from, double to, double y, double bend)
    {
        var g = new StreamGeometry();
        using (var c = g.Open()) { c.BeginFigure(new Point(from, y), false, false); c.QuadraticBezierTo(new Point((from + to) / 2, y + bend), new Point(to, y), true, true); }
        return g;
    }

    // ---------- життя ----------

    readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    Act _act, _last;
    double _began, _lastMouse, _next, _prev;
    Point _mouse;
    Pose _look = Rest, _aim = Rest, _drawn = Rest;

    static double Now => Environment.TickCount64 / 1000.0;
    static bool On => Settings.Current.LiveLogo && SystemParameters.ClientAreaAnimation;

    public LogoFace()
    {
        _timer.Tick += (_, _) => Live();
        Loaded += (_, _) => { _lastMouse = _prev = Now; Plan(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    void Plan() => _next = Now + 5 + Random.Shared.NextDouble() * 4;

    void Live()
    {
        var (now, dt) = (Now, Math.Min(0.3, Now - _prev));
        _prev = now;
        if (!On || Window.GetWindow(this)?.WindowState == WindowState.Minimized)
        {
            (_act, _look, _aim, _lastMouse) = (Act.None, Rest, Rest, now);
            Plan();
        }
        else if (_act != Act.None && now - _began > Length(_act)) { if (_act == Act.Yawn) Start(Act.Sleep); else { _act = Act.None; Plan(); } }
        else if (_act == Act.None && now - _lastMouse > SleepAfter) Start(Act.Yawn);
        else if (_act == Act.None && now > _next) Play();
        var k = 1 - Math.Exp(-14 * dt);
        (_look.X, _look.Y) = (_look.X + (_aim.X - _look.X) * k, _look.Y + (_aim.Y - _look.Y) * k);
        var pose = At(_act, now - _began, _look);
        var still = Math.Abs(pose.X - _drawn.X) + Math.Abs(pose.Y - _drawn.Y) < 0.004 && pose with { X = 0, Y = 0 } == _drawn with { X = 0, Y = 0 };
        if (!still) { _drawn = pose; InvalidateVisual(); }
        // Коли нічого не рухається, прокидаємось рідко — лише перевірити, чи не час виступу
        _timer.Interval = TimeSpan.FromMilliseconds(_act == Act.Sleep ? 66 : _act != Act.None || !still ? 25 : 250);
    }

    public void Start(Act act)
    {
        (_act, _began) = (act, Now);
        _timer.Interval = TimeSpan.FromMilliseconds(25);
    }

    /// <summary>Випадковий виступ, але не той самий двічі поспіль. Поки триває попередній — не перебиваємо.</summary>
    public void Play()
    {
        if (!On || _act is not (Act.None or Act.Sleep or Act.Yawn)) return;
        _lastMouse = Math.Max(_lastMouse, Now - SleepAfter + 3);
        do _act = Shows[Random.Shared.Next(Shows.Length)]; while (_act == _last);
        Start(_last = _act);
    }

    /// <summary>Мишка у вікні: зіниці за нею, а сплячого вона будить.</summary>
    /// <param name="mouse">Відносно логотипа.</param>
    public void Follow(Point mouse)
    {
        if (!On || (mouse - _mouse).Length < 1) return; // WPF повторює подію й без справжнього руху
        _mouse = mouse;
        _lastMouse = Now;
        var v = new Vector(mouse.X - ActualWidth / 2, mouse.Y - ActualHeight * 0.62) / 90;
        if (v.Length > 1) v.Normalize();
        _aim = new Pose(v.X, v.Y);
        if (_act is Act.Sleep or Act.Yawn) Start(_last = Act.Surprise);
        else if (_act == Act.None) _timer.Interval = TimeSpan.FromMilliseconds(25);
    }

    public void LookAway() => _aim = Rest;

    protected override void OnRender(DrawingContext dc) => Draw(dc, ActualWidth, _drawn);
}
