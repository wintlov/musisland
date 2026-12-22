using System.Windows;
using System.Windows.Media;

namespace Musisland;

/// <summary>
/// Перетікання картки в смужку. Уся картинка залежить лише від p: 0 — відкрита картка, 1 — смужка.
/// Тому форма, колір і вміст завжди разом, а перехід можна розвернути з будь-якого місця без стрибка.
/// </summary>
static class IslandFlow
{
    /// <summary>Плавний відрізок: 0 до a, 1 після b.</summary>
    internal static double S(double a, double b, double p)
    {
        var t = Math.Clamp((p - a) / (b - a), 0, 1);
        return t * t * t * (t * (6 * t - 15) + 10);
    }

    static double Mix(double a, double b, double k) => a + (b - a) * k;

    public static double Ink(double p) => S(0.02, 0.55, p);
    public static double Content(double p) => 1 - S(0, 0.34, p);

    public static int Milliseconds(string style, bool closing) => (closing, style) switch
    {
        (true, "Drop") => 760, (true, "Funnel") => 680, (true, "Spring") => 720, (true, _) => 620,
        (false, "Drop") => 600, _ => 500,
    };

    /// <summary>Півширина заокругленої фігури на висоті y (центр фігури — вісь острівця).</summary>
    static double Half(double y, double top, double bottom, double half, double radius)
    {
        if (y < top || y > bottom) return 0;
        var r = Math.Min(radius, Math.Min(half, (bottom - top) / 2));
        var d = y < top + r ? top + r - y : y > bottom - r ? y - (bottom - r) : 0;
        return half - r + Math.Sqrt(Math.Max(0, r * r - d * d));
    }

    /// <summary>Злиття двох фігур з м'якою перемичкою, як у двох крапель.</summary>
    static double Melt(double a, double b, double k)
    {
        var h = Math.Max(k - Math.Abs(a - b), 0) / k;
        return Math.Max(a, b) + (k > 0 ? h * h * k / 4 : 0);
    }

    /// <param name="full">Відкрита картка.</param>
    /// <param name="strip">Смужка; її верх за краєм екрана.</param>
    public static StreamGeometry Shape(string style, Rect full, double corner, Rect strip, double p)
    {
        const double edge = 6;
        double W = full.Width / 2, w = strip.Width / 2, H = full.Height, cx = full.Left + W;
        double top = Mix(0, strip.Top, S(0.35, 1, p)), bottom;
        Func<double, double> half;
        switch (style)
        {
            case "Drop":
            {
                // Картка збирається в краплю під смужкою, тримається за неї перемичкою і втягується
                double up = S(0.52, 1, p), gather = S(0, 0.62, p);
                bottom = Mix(Mix(H, 50, gather), edge - 1, up);
                double blobTop = Mix(Mix(0, 13, S(0.3, 0.66, p)), -12, up), blobHalf = Mix(Mix(W, 21, gather), 24, up), r = Mix(corner, 21, S(0, 0.5, p));
                double stripHalf = w * S(0.18, 0.5, p), neck = 34 * S(0.25, 0.5, p) * (1 - S(0.75, 1, p));
                var last = Math.Max(bottom, edge);
                var blobBottom = bottom;
                half = y =>
                {
                    double a = Half(y, strip.Top, edge, stripHalf, edge), b = Half(y, blobTop, blobBottom, blobHalf, r);
                    var k = neck * (1 - S(blobTop + 8, blobTop + 22, y)); // перемичка лише над краплею
                    return k > 0.01 ? Melt(a, b, k) : Math.Max(a, b);
                };
                bottom = last;
                break;
            }
            case "Funnel":
            {
                // Верх стискається першим, низ тягнеться слідом, наче його всмоктує смужка
                bottom = Mix(H, edge, S(0.16, 1, p));
                double upper = Mix(W, w, S(0, 0.58, p)), lower = Mix(W, w, S(0.26, 0.92, p)), r = Mix(corner, edge, S(0.3, 1, p));
                double b0 = bottom, t0 = top;
                half = y => Half(y, t0, b0, Mix(upper, lower, S(0, 1, (y - t0) / Math.Max(1, b0 - t0))), r);
                break;
            }
            default:
            {
                var spring = style == "Spring";
                var end = spring ? 0.7 : 1.0;
                // Пружина: смужка на місці раніше, тоді двічі м'яко гойднеться
                var after = spring && p > end ? (p - end) / (1 - end) : 0;
                var swing = after > 0 ? Math.Sin(after * Math.PI * 2) * (1 - after) * (1 - after) : 0;
                bottom = Mix(H, edge, S(0, 0.88 * end, p)) + 9 * swing;
                double h = Mix(W, w, S(0.08 * end, end, p)) - 9 * swing, r = Mix(corner, edge, S(0.2, end, p)) + 3 * Math.Abs(swing);
                double b0 = bottom, t0 = top;
                half = y => Half(y, t0, b0, h, r);
                break;
            }
        }

        // Біля країв точки густіші: там дуга кута майже горизонтальна
        var n = Math.Max(48, (int)((bottom - top) / 1.5));
        var right = new List<Point>(2 * n);
        for (var i = 0; i <= n; i++)
        {
            var y = Mix(top, bottom, (1 - Math.Cos(Math.PI * i / n)) / 2);
            right.Add(new(cx + half(y), y));
        }
        for (var i = n; i >= 0; i--) right.Add(new(2 * cx - right[i].X, right[i].Y));
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(right[0], true, true);
            c.PolyLineTo(right.GetRange(1, right.Count - 1), true, true);
        }
        g.Freeze();
        return g;
    }
}
