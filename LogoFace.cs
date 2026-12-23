using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Musisland;

/// <summary>Живий логотип «Моноброва»: час від часу грає короткий виступ, а без руху мишки позіхає й засинає. Нерухомий вигляд збігається з logo.svg.</summary>
public class LogoFace : FrameworkElement
{
    public enum Act { None, Dance, Wink, Surprise, Laugh, Around, Smile, Doubt, Yawn, Sleep, Peek }

    /// <param name="X">Погляд −1..1.</param>
    public record struct Pose(double X, double Y)
    {
        public double Brow, LidL, LidR, Open, Smile, Wide, Bob; // Open — рот «О», Wide — великі очі, Bob — підстрибування
        public double? Dream;                                   // секунди сну: летять «z»
    }

    public static readonly Pose Rest = new(0.8, 0.5);
    static readonly Act[] Shows = [Act.Dance, Act.Wink, Act.Surprise, Act.Laugh, Act.Around, Act.Smile, Act.Doubt];

    static readonly Geometry Hair = Geometry.Parse("M14 40C14 30 22 26 34 27C48 28 52 35 60 35C68 35 72 28 86 27C98 26 106 30 106 40C106 49 98 51 87 49C75 47 70 53 60 53C50 53 45 47 33 49C22 51 14 49 14 40Z");
    static readonly Brush Skin = B(0xFF, 0x5B, 0x35), Ink = B(0x14, 0x14, 0x14), White = B(0xFF, 0xF6, 0xE6), Dream = B(0xFF, 0xB1, 0x99);
    static readonly Pen Line = Round(5);
    static readonly Typeface Letters = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static Brush B(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }
    static Pen Round(double w) { var p = new Pen(Ink, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

    // ---------- виступи ----------

    public static double Length(Act a) => a switch { Act.Dance => 1.5, Act.Wink => 1.2, Act.Surprise => 1.7, Act.Laugh => 1.8, Act.Around => 3, Act.Smile => 1.5, Act.Doubt => 2.6, Act.Peek => 2.2, Act.Yawn => 3.8, Act.Sleep => double.MaxValue, _ => 0 };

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
            case Act.Smile:
                p.Smile = 0.85 * Hump(t, 0, 0.25, 1.1, 1.45);
                p.LidL = p.LidR = 0.35 * p.Smile;
                p.Brow = 0.45 * Hump(t, 0, 0.2, 0.5, 0.9);
                break;
            case Act.Doubt: // примружився й дивиться скоса
                Gaze(1, 0.1, Hump(t, 0.1, 0.4, 2, 2.4));
                p.LidL = 0.5 * Hump(t, 0, 0.35, 2, 2.5);
                p.LidR = 0.3 * Hump(t, 0, 0.35, 2, 2.5);
                p.Brow = -0.55 * Hump(t, 0, 0.35, 1, 1.2) + 0.9 * Hump(t, 1.1, 1.3, 1.9, 2.3);
                break;
            case Act.Yawn: // куняє, схоплюється, позіхає й засинає
                Gaze(0, 0.6, IslandFlow.S(0, 0.6, t));
                p.Open = Hump(t, 1.7, 2.3, 2.9, 3.4);
                p.Brow = 0.8 * p.Open + 0.5 * Hump(t, 1.1, 1.2, 1.35, 1.7);
                p.LidL = p.LidR = Math.Max(0.75 * Hump(t, 0.1, 1.05, 1.1, 1.2), Math.Max(0.8 * p.Open, IslandFlow.S(3.1, 3.7, t)));
                break;
            case Act.Peek: // уві сні прочиняє одне око
                Gaze(0.7, 0.2, 1);
                p.LidL = 1;
                p.LidR = 1 - 0.6 * Hump(t, 0, 0.35, 1.5, 2);
                p.Brow = 0.35 * Hump(t, 0.2, 0.5, 1.4, 1.9);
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
    // Нічого не йде за розкладом: погляди, кліпання й виступи мають випадкові паузи, силу, швидкість і бік.
    // Поза, яку хоче виступ, — лише ціль; до неї все тягнеться пружинами, тож будь-що можна перервати без стрибка.

    static readonly (double Speed, double Damp)[] Springs = // X Y Brow LidL LidR Open Smile Wide Bob
        [(30, 0.8), (30, 0.8), (17, 0.5), (32, 1), (32, 1), (20, 0.7), (18, 0.75), (20, 0.6), (40, 0.8)];
    readonly double[] _at = Parts(Rest), _speed = new double[9];
    readonly DispatcherTimer _idle = new(DispatcherPriority.Render); // поки все стоїть або спить; у русі — кожен кадр екрана
    readonly Stopwatch _clock = Stopwatch.StartNew();
    bool _live, _flip;
    Act _act, _last;
    double _began, _tempo = 1, _prev, _slept, _blink = -1;
    double _nextAct, _nextLook, _nextBlink, _sleepAt, _nextCheer;
    Vector _look = new(Rest.X, Rest.Y);
    Point? _mouse; // null — ще не рухали

    static double[] Parts(Pose p) => [p.X, p.Y, p.Brow, p.LidL, p.LidR, p.Open, p.Smile, p.Wide, p.Bob];
    static double Any(double from, double to) => from + Random.Shared.NextDouble() * (to - from);
    /// <summary>Випадкова пауза: найчастіше коротка, зрідка довга.</summary>
    static double Pause(double least, double usual) => least + Math.Min(4 * usual, -usual * Math.Log(1 - Random.Shared.NextDouble()));
    static bool Chance(double p) => Random.Shared.NextDouble() < p;
    double Now => _clock.Elapsed.TotalSeconds;
    static bool On => Settings.Current.LiveLogo && SystemParameters.ClientAreaAnimation;

    public LogoFace()
    {
        Calm(); // розділ відкривають ще до появи вікна
        _idle.Tick += (_, _) => Step();
        Loaded += (_, _) => { Calm(); _idle.Start(); };
        Unloaded += (_, _) => { _idle.Stop(); Run(false); };
    }

    void Calm()
    {
        _nextAct = Now + Pause(4, 8);
        _nextLook = Now + Pause(0.6, 1.6);
        _nextBlink = Now + Pause(1.2, 2.6);
        _sleepAt = Now + Any(35, 70);
    }

    void Run(bool on)
    {
        if (on == _live) return;
        _live = on;
        if (on) CompositionTarget.Rendering += Frame; else CompositionTarget.Rendering -= Frame;
    }

    void Frame(object? sender, EventArgs e) { if (Now - _prev > 0.011) Step(); } // на 144 Гц досить кожного другого кадру

    void Step()
    {
        var now = Now;
        var dt = Math.Min(0.1, now - _prev);
        _prev = now;
        var target = Rest;
        if (!On || Window.GetWindow(this)?.WindowState == WindowState.Minimized) { _act = Act.None; _blink = -1; Calm(); }
        else
        {
            Decide(now);
            var gaze = Rest with { X = _look.X, Y = _look.Y };
            target = At(_act, (now - _began) * _tempo, gaze);
            if (_flip) target = target with { X = gaze.X - (target.X - gaze.X), LidL = target.LidR, LidR = target.LidL };
        }
        var goal = Parts(target);
        var moving = _act != Act.None || _blink >= 0;
        for (var left = dt; left > 0; left -= 1 / 120.0)
            for (var i = 0; i < goal.Length; i++)
            {
                var step = Math.Min(left, 1 / 120.0);
                var (w, damp) = Springs[i];
                _speed[i] += (w * w * (goal[i] - _at[i]) - 2 * damp * w * _speed[i]) * step;
                _at[i] += _speed[i] * step;
            }
        for (var i = 0; i < goal.Length; i++) moving |= Math.Abs(goal[i] - _at[i]) > 0.002 || Math.Abs(_speed[i]) > 0.02;
        Run(moving && _act != Act.Sleep);
        _idle.Interval = TimeSpan.FromMilliseconds(_act == Act.Sleep ? 40 : 90);
        if (moving) InvalidateVisual();
    }

    /// <summary>Що робити далі.</summary>
    void Decide(double now)
    {
        if (_blink >= 0 && now - _blink > 0.17) { _blink = -1; _nextBlink = now + (Chance(0.15) ? 0.09 : Pause(1.2, 2.8)); } // інколи кліпає двічі
        if (_act != Act.None && (now - _began) * _tempo > Length(_act))
        {
            if (_act is Act.Yawn or Act.Peek) { if (_act == Act.Yawn) _slept = now; Start(Act.Sleep); _nextLook = now + Pause(9, 9); }
            else { _act = Act.None; _nextAct = now + Pause(5, 9); _nextLook = now + Pause(0.2, 0.6); }
        }
        if (_act == Act.Sleep) { if (now > _nextLook) Start(Act.Peek); return; }
        if (_act != Act.None) return;
        if (now > _sleepAt) { Start(Act.Yawn); return; }
        if (now > _nextAct) { Play(); return; }
        if (now > _nextBlink && _blink < 0) _blink = now;
        if (now < _nextLook) return;
        // Погляд: здебільшого перед собою, часом убік, зрідка — туди, де мишка
        Glance(Chance(0.22) ? ToMouse() * Any(0.6, 0.9) : Chance(0.6) ? new Vector(Any(-0.35, 0.8), Any(-0.1, 0.6)) : new Vector(Any(-1, 1), Any(-0.8, 0.8)));
    }

    void Glance(Vector to)
    {
        if ((to - _look).Length > 0.8 && Chance(0.45) && _blink < 0) _blink = Now; // на великому повороті очей часто кліпають
        _look = to;
        _nextLook = Now + Pause(0.5, 1.4);
        Run(true);
    }

    Vector ToMouse()
    {
        if (_mouse is not { } m) return new Vector(Rest.X, Rest.Y);
        var v = new Vector(m.X - ActualWidth / 2, m.Y - ActualHeight * 0.62) / 90;
        if (v.Length > 1) v.Normalize();
        return v;
    }

    public void Start(Act act)
    {
        (_act, _began, _blink) = (act, Now, -1);
        _tempo = act is Act.Sleep ? 1 : Any(0.82, 1.2);
        _flip = act != Act.Sleep && Chance(0.5);
        if (act == Act.Sleep) { _began = _slept; _flip = false; }
        Run(true);
    }

    /// <summary>Випадковий виступ, але не той самий двічі поспіль.</summary>
    void Play()
    {
        Act next;
        do next = Shows[Random.Shared.Next(Shows.Length)]; while (next == _last);
        Start(_last = next);
    }

    /// <summary>Мишка рухається у вікні: не стежимо за нею, лише не засинаємо, а сплячого вона будить.</summary>
    public void Notice(Point mouse)
    {
        var moved = _mouse is { } was && (mouse - was).Length >= 1; // WPF шле подію й без справжнього руху: коли вікно з'явилося або щось перемалювалось
        _mouse = mouse;
        if (!On || !moved) return;
        _sleepAt = Now + Any(35, 70);
        if (_act is not (Act.Sleep or Act.Yawn or Act.Peek)) return;
        if (Chance(0.5)) Start(_last = Act.Surprise);
        else { _act = Act.None; _blink = Now + 0.25; Glance(ToMouse()); _nextAct = Now + Pause(6, 12); }
    }

    /// <summary>На логотип навели або клацнули: завжди гляне, а грати чи ні — за настроєм.</summary>
    public void Poke(bool click)
    {
        if (!On || _act is not (Act.None or Act.Sleep or Act.Yawn or Act.Peek)) return;
        if (click || Chance(0.65)) Play(); else Glance(ToMouse());
    }

    /// <summary>Відкрили інший розділ: зацікавлено гляне праворуч.</summary>
    public void Peer() { if (On && _act == Act.None) Glance(new Vector(1, Any(-0.4, 0.3))); }

    /// <summary>Щось змінили: іноді тішиться.</summary>
    public void Cheer()
    {
        if (!On || _act != Act.None || Now < _nextCheer) return;
        _nextCheer = Now + Pause(5, 8);
        if (Chance(0.7)) Start(_last = Chance(0.6) ? Act.Smile : Act.Wink); else Peer();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var shut = _blink >= 0 ? Hump(Now - _blink, 0, 0.055, 0.08, 0.17) : 0;
        Draw(dc, ActualWidth, new Pose(_at[0], _at[1])
        {
            Brow = _at[2] - 0.12 * shut, LidL = Math.Clamp(Math.Max(_at[3], shut), 0, 1), LidR = Math.Clamp(Math.Max(_at[4], shut), 0, 1), Open = Math.Max(0, _at[5]),
            Smile = Math.Max(0, _at[6]), Wide = _at[7], Bob = _at[8], Dream = _act is Act.Sleep or Act.Peek ? Now - _slept : null,
        });
    }
}
