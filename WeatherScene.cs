using System.Windows;
using System.Windows.Media;

namespace Musisland;

/// <summary>
/// Небо для віджета погоди: сонце, місяць, хмари, дощ, сніг, туман. Кадр залежить лише від часу, тож
/// без анімації це просто нерухома картинка.
/// </summary>
sealed class WeatherScene(Weather.Kind kind, bool day) : FrameworkElement
{
    public double Time = 3;

    static Color C(string s) => (Color)ColorConverter.ConvertFromString(s);
    static SolidColorBrush White(double a) { var b = new SolidColorBrush(Color.FromArgb((byte)(255 * a), 255, 255, 255)); b.Freeze(); return b; }
    static Pen Line(double a, double w) { var p = new Pen(White(a), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
    static readonly Brush CloudBrush = White(0.16), Snow = White(0.85), Moon = Freeze(new SolidColorBrush(C("#F4F1DE"))), Sun = Freeze(new SolidColorBrush(C("#FFD60A"))),
        Glow = Freeze(new RadialGradientBrush(C("#99FFD60A"), C("#00FFD60A")));
    static readonly Pen Drop = Line(0.45, 1.3), FarDrop = Line(0.22, 1), Ray = Freeze(new Pen(new SolidColorBrush(C("#CCFFD60A")), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    readonly Brush _sky = Freeze(new LinearGradientBrush(
        C((kind, day) switch { (_, false) => "#141B3C", (Weather.Kind.Clear, _) => "#1F7AE0", (Weather.Kind.Snow, _) => "#5B7390", (Weather.Kind.Storm, _) => "#2B3044", _ => "#3E5873" }),
        C((kind, day) switch { (_, false) => "#2C3A66", (Weather.Kind.Clear, _) => "#4A9BEA", (Weather.Kind.Snow, _) => "#7D93AC", (Weather.Kind.Storm, _) => "#454C66", _ => "#5A7590" }), 90));

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }
    /// <summary>Стала «випадковість»: у кожної краплі своє місце й швидкість.</summary>
    static double Rnd(int i, int salt) { var v = Math.Sin(i * 127.1 + salt * 311.7) * 43758.5453; return v - Math.Floor(v); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, t = Time;
        if (w < 1) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 16, 16));
        dc.DrawRectangle(_sky, null, new Rect(0, 0, w, h));

        if (kind is Weather.Kind.Clear or Weather.Kind.Cloudy)
        {
            var at = new Point(w - 46, Math.Min(40, h / 2));
            if (day)
            {
                var glow = 52 + 5 * Math.Sin(t * 1.3);
                dc.DrawEllipse(Glow, null, at, glow, glow);
                for (var i = 0; i < 10; i++)
                {
                    var a = t * 0.25 + i * Math.PI / 5;
                    var d = new Vector(Math.Cos(a), Math.Sin(a));
                    dc.DrawLine(Ray, at + d * 23, at + d * (29 + 2 * Math.Sin(t * 2 + i)));
                }
                dc.DrawEllipse(Sun, null, at, 17, 17);
            }
            else
            {
                for (var i = 0; i < 26; i++)
                {
                    var r = 0.6 + 0.8 * Rnd(i, 3);
                    dc.DrawEllipse(White(0.25 + 0.55 * Math.Abs(Math.Sin(t * (0.4 + Rnd(i, 4)) + i))), null, new Point(Rnd(i, 1) * w, Rnd(i, 2) * h * 0.75), r, r);
                }
                dc.DrawGeometry(Moon, null, new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(at, 17, 17), new EllipseGeometry(at + new Vector(8, -5), 15, 15)));
            }
        }
        if (kind == Weather.Kind.Fog)
            for (var i = 0; i < 6; i++)
                dc.DrawRoundedRectangle(CloudBrush, null, new Rect(-50 + 26 * Math.Sin(t * 0.35 + i * 1.4), 8 + i * h / 6, w + 100, h / 12), 6, 6);
        else if (kind != Weather.Kind.Clear)
            for (var i = 0; i < 4; i++) Cloud(dc, (Rnd(i, 5) * (w + 160) + t * (4 + 3 * i)) % (w + 160) - 80, 12 + 16 * Rnd(i, 6), 0.8 + 0.5 * Rnd(i, 7));

        if (kind is Weather.Kind.Rain or Weather.Kind.Storm)
            for (var i = 0; i < 46; i++)
            {
                var near = i % 2 == 0;
                double len = near ? 11 : 7, y = (Rnd(i, 1) * (h + 30) + t * (near ? 210 : 140)) % (h + 30) - 15, x = Rnd(i, 2) * (w + 30) - y * 0.18;
                dc.DrawLine(near ? Drop : FarDrop, new Point(x, y), new Point(x - len * 0.18, y + len));
            }
        if (kind == Weather.Kind.Snow)
            for (var i = 0; i < 40; i++)
            {
                double r = 1 + 1.4 * Rnd(i, 3), y = (Rnd(i, 1) * (h + 10) + t * (12 + 14 * Rnd(i, 4))) % (h + 10) - 5;
                dc.DrawEllipse(Snow, null, new Point(Rnd(i, 2) * w + 7 * Math.Sin(t * 0.9 + i), y), r, r);
            }
        // Зірниця: м'яко, раз на 7 секунд, без різкого мерехтіння
        if (kind == Weather.Kind.Storm && t % 7 < 0.6) dc.DrawRectangle(White(0.22 * Math.Sin(t % 7 / 0.6 * Math.PI)), null, new Rect(0, 0, w, h));
        dc.Pop();
    }

    static void Cloud(DrawingContext dc, double x, double y, double s)
    {
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        g.Children.Add(new EllipseGeometry(new Point(x, y + 8 * s), 26 * s, 13 * s));
        g.Children.Add(new EllipseGeometry(new Point(x + 24 * s, y), 24 * s, 19 * s));
        g.Children.Add(new EllipseGeometry(new Point(x + 52 * s, y + 7 * s), 27 * s, 14 * s));
        dc.DrawGeometry(CloudBrush, null, g);
    }
}

/// <summary>Маленький значок погоди для години.</summary>
sealed class WeatherIcon : FrameworkElement
{
    readonly Weather.Kind _kind;
    readonly bool _day;
    public WeatherIcon(Weather.Kind kind, bool day) { _kind = kind; _day = day; Width = 22; Height = 20; }

    protected override void OnRender(DrawingContext dc)
    {
        var yellow = new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A));
        var blue = new Pen(new SolidColorBrush(Color.FromRgb(0x8F, 0xD0, 0xFF)), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_kind == Weather.Kind.Clear)
        {
            var c = new Point(11, 10);
            if (!_day) { dc.DrawGeometry(Brushes.White, null, new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(c, 7, 7), new EllipseGeometry(c + new Vector(4, -3), 6, 6))); return; }
            dc.DrawEllipse(yellow, null, c, 4.6, 4.6);
            for (var i = 0; i < 8; i++)
            {
                var d = new Vector(Math.Cos(i * Math.PI / 4), Math.Sin(i * Math.PI / 4));
                dc.DrawLine(new Pen(yellow, 1.6), c + d * 6.6, c + d * 9);
            }
            return;
        }
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        g.Children.Add(new EllipseGeometry(new Point(6.5, 9), 4.5, 3.8));
        g.Children.Add(new EllipseGeometry(new Point(11.5, 6.5), 5, 4.8));
        g.Children.Add(new EllipseGeometry(new Point(16, 9), 4.5, 3.8));
        dc.DrawGeometry(Brushes.White, null, g);
        for (var i = 0; i < 3; i++)
        {
            double x = 6.5 + i * 5;
            if (_kind == Weather.Kind.Snow) dc.DrawEllipse(Brushes.White, null, new Point(x, 16.5), 1.3, 1.3);
            else if (_kind == Weather.Kind.Fog) dc.DrawLine(new Pen(Brushes.White, 1.4), new Point(4, 15 + i * 2.2), new Point(18, 15 + i * 2.2));
            else if (_kind == Weather.Kind.Storm && i == 1) dc.DrawLine(new Pen(yellow, 2), new Point(12.5, 13.5), new Point(10, 19));
            else if (_kind is Weather.Kind.Rain or Weather.Kind.Storm) dc.DrawLine(blue, new Point(x + 0.6, 14.5), new Point(x - 0.6, 18));
        }
    }
}
