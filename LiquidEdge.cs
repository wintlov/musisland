using System.Windows;
using System.Windows.Media;

namespace Musisland;

/// <summary>Що зараз «чує» хвиля. Усе 0..1, крім часу (секунди).</summary>
readonly record struct WaveState(double Time, double Amp, double Bass, double Mid, double Beat, double Pulse);

/// <summary>Малюнок хвиль для смужки й капсули. Лише геометрія: ні вікон, ні звуку.</summary>
static class LiquidEdge
{
    public const double StripWidth = 110, StripHeight = 6, StripReach = 5, PillReach = 5;
    /// <summary>Найдальше, куди край відходить від спокійного, у частках reach.</summary>
    public const double MaxSwell = 2;

    public static readonly Color BodyColor = Color.FromRgb(0x0B, 0x0B, 0x0D);
    static readonly Brush Body = Frozen(BodyColor);

    static readonly Pen Rim = MakeRim(); // така сама тонка рамка, як в острівця
    static Pen MakeRim() { var p = new Pen(Frozen(Color.FromArgb(0x26, 255, 255, 255)), 1); p.Freeze(); return p; }

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Точка на контурі заокругленого прямокутника (за годинниковою від лівого верху) і напрямок назовні.</summary>
    internal static (Point P, Vector N) At(Rect r, double rad, double s)
    {
        double w = r.Width - 2 * rad, h = r.Height - 2 * rad, q = Math.PI * rad / 2;
        (Point, Vector) Arc(double cx, double cy, double from, double d)
        {
            var a = from + (rad > 0 ? d / rad : 0);
            var n = new Vector(Math.Cos(a), Math.Sin(a));
            return (new Point(cx, cy) + n * rad, n);
        }
        if (s < w) return (new(r.Left + rad + s, r.Top), new(0, -1));
        if ((s -= w) < q) return Arc(r.Right - rad, r.Top + rad, -Math.PI / 2, s);
        if ((s -= q) < h) return (new(r.Right, r.Top + rad + s), new(1, 0));
        if ((s -= h) < q) return Arc(r.Right - rad, r.Bottom - rad, 0, s);
        if ((s -= q) < w) return (new(r.Right - rad - s, r.Bottom), new(0, 1));
        if ((s -= w) < q) return Arc(r.Left + rad, r.Bottom - rad, Math.PI / 2, s);
        if ((s -= q) < h) return (new(r.Left, r.Bottom - rad - s), new(-1, 0));
        return Arc(r.Left + rad, r.Top + rad, Math.PI, s - h);
    }

    internal static double Perimeter(Rect r, double rad) => 2 * (r.Width + r.Height) - 8 * rad + 2 * Math.PI * rad;

    /// <summary>Заокруглений прямокутник, чий край хвилюється назовні, найсильніше знизу. Без музики (Amp = 0) — рівний.</summary>
    public static StreamGeometry Outline(Rect r, double rad, double reach, WaveState w)
    {
        rad = Math.Clamp(rad, 0, Math.Min(r.Width, r.Height) / 2);
        var len = Perimeter(r, rad);
        // Ціле число хвиль на контур — інакше на стику був би злам
        double k1 = 2 * Math.PI * Math.Max(2, Math.Round(len / 62)), k2 = 2 * Math.PI * Math.Max(3, Math.Round(len / 34));
        var steps = Math.Max(24, (int)(len / 2.5));
        var pts = new Point[steps];
        for (var i = 0; i < steps; i++)
        {
            var u = (double)i / steps;
            var (p, n) = At(r, rad, u * len);
            // Верх нерухомий: вище картки острівця немає її затемнення, і там просвічував би яскравий фон
            var side = n.Y < 0 ? 0.12 * (1 + n.Y) : 0.12 + 0.88 * n.Y;
            var x = (p.X - r.Left - r.Width / 2) / (r.Width / 2);
            // Краї спокійніші за середину: край «крапає» в центрі, а не відривається по кутах
            var middle = 1 - 0.55 * x * x;
            var swell = 0.75 * w.Bass * (0.5 + 0.5 * Math.Sin(k1 * u + 3.0 * w.Time))
                + 0.55 * w.Mid * (0.5 + 0.5 * Math.Sin(k2 * u - 4.1 * w.Time))
                + 0.7 * w.Beat * Math.Exp(-6 * x * x);
            pts[i] = p + n * (reach * w.Amp * side * middle * swell);
        }
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[0], true, true);
            c.PolyLineTo(pts[1..], true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>Частина контуру (0..1) від середини верху за годинниковою стрілкою.</summary>
    public static StreamGeometry Trace(Rect r, double rad, double part)
    {
        rad = Math.Clamp(rad, 0, Math.Min(r.Width, r.Height) / 2);
        var len = Perimeter(r, rad);
        var start = (r.Width - 2 * rad) / 2;
        var steps = Math.Max(2, (int)(len * Math.Clamp(part, 0, 1) / 2));
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (var i = 0; i <= steps; i++)
            {
                var p = At(r, rad, (start + len * Math.Clamp(part, 0, 1) * i / steps) % len).P;
                if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, true);
            }
        g.Freeze();
        return g;
    }

    /// <summary>Уся смужка в координатах, де (0,0) — її лівий кут на краю екрана.</summary>
    public static void DrawStrip(DrawingContext dc, string style, Color accent, WaveState w, bool colorRim = false)
    {
        // Верх за краєм екрана, тож заокруглені лише нижні кути
        var box = new Rect(0, -StripHeight, StripWidth, 2 * StripHeight);
        Pen Line(byte alpha, double width)
        {
            var b = Frozen(Color.FromArgb((byte)(alpha * w.Amp), accent.R, accent.G, accent.B));
            var pen = new Pen(b, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze();
            return pen;
        }
        if (style == "Liquid")
        {
            dc.DrawGeometry(Body, colorRim ? Line(140, 1) : Rim, Outline(box, StripHeight, StripReach, w));
            return;
        }
        dc.DrawRoundedRectangle(Body, null, box, StripHeight, StripHeight);
        const double y = StripHeight / 2, pad = 7;
        if (style == "Thread")
        {
            for (var n = 0; n < 2; n++)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                    for (var i = 0; i <= 48; i++)
                    {
                        var u = i / 48.0;
                        var level = n == 0 ? w.Bass : w.Mid;
                        var a = w.Amp * Math.Sin(Math.PI * u) * (0.35 + 1.75 * level);
                        var p = new Point(pad + (StripWidth - 2 * pad) * u, y + a * Math.Sin(u * (11 + 6 * n) + w.Time * (n == 0 ? -5 : 6.5)));
                        if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, true);
                    }
                g.Freeze();
                dc.DrawGeometry(null, Line(n == 0 ? (byte)255 : (byte)120, n == 0 ? 1.3 : 1), g);
            }
            return;
        }
        // Pulse: середина дихає гучністю, удар розбігається від неї до країв
        void Bar(double half, byte alpha, double from = 0)
        {
            var pen = Line(alpha, 2);
            if (from == 0) { dc.DrawLine(pen, new(StripWidth / 2 - half, y), new(StripWidth / 2 + half, y)); return; }
            dc.DrawLine(pen, new(StripWidth / 2 - half, y), new(StripWidth / 2 - from, y));
            dc.DrawLine(pen, new(StripWidth / 2 + from, y), new(StripWidth / 2 + half, y));
        }
        const double reach = StripWidth / 2 - pad;
        Bar(2 + reach * 0.4 * w.Bass, 230);
        if (w.Pulse < 1)
        {
            var front = 4 + (reach - 4) * (1 - (1 - w.Pulse) * (1 - w.Pulse));
            Bar(front, (byte)(210 * (1 - w.Pulse)), Math.Max(2, front - 10));
        }
    }
}
