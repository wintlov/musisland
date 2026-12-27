using System.Windows;
using System.Windows.Media.Imaging;

namespace Musisland;

[Flags] public enum ShotEdge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, All = 15 }

/// <summary>Геометрія вибору ділянки знімка — без вікон, щоб перевіряти тестом.</summary>
static class ShotMath
{
    public const double Least = 4; // менше — це просто клік

    static double In(double v, double max) => Math.Clamp(v, 0, Math.Max(0, max));

    public static Rect Between(Point a, Point b, Size room) =>
        new(new Point(In(a.X, room.Width), In(a.Y, room.Height)), new Point(In(b.X, room.Width), In(b.Y, room.Height)));

    /// <summary>За що взялися: край, кут, середина (All) чи повз (None).</summary>
    public static ShotEdge Hit(Rect r, Point p, double reach)
    {
        if (r.IsEmpty || !Rect.Inflate(r, reach, reach).Contains(p)) return ShotEdge.None;
        var e = ShotEdge.None;
        if (Math.Abs(p.X - r.Left) <= reach) e |= ShotEdge.Left; else if (Math.Abs(p.X - r.Right) <= reach) e |= ShotEdge.Right;
        if (Math.Abs(p.Y - r.Top) <= reach) e |= ShotEdge.Top; else if (Math.Abs(p.Y - r.Bottom) <= reach) e |= ShotEdge.Bottom;
        return e == ShotEdge.None ? ShotEdge.All : e;
    }

    /// <summary>Нова ділянка: весь вибір їде, не виходячи за екран; край можна перетягти й через протилежний.</summary>
    public static Rect Drag(Rect r, ShotEdge e, Vector d, Size room)
    {
        if (e == ShotEdge.All) return new(In(r.X + d.X, room.Width - r.Width), In(r.Y + d.Y, room.Height - r.Height), r.Width, r.Height);
        return Between(new(r.Left + (e.HasFlag(ShotEdge.Left) ? d.X : 0), r.Top + (e.HasFlag(ShotEdge.Top) ? d.Y : 0)),
            new(r.Right + (e.HasFlag(ShotEdge.Right) ? d.X : 0), r.Bottom + (e.HasFlag(ShotEdge.Bottom) ? d.Y : 0)), room);
    }

    /// <summary>Панель — під вибором, якщо не влазить — над ним, інакше всередині внизу. Завжди вся на екрані.</summary>
    public static Point Bar(Rect sel, Size bar, Size room)
    {
        const double Gap = 10;
        var y = sel.Bottom + Gap + bar.Height <= room.Height ? sel.Bottom + Gap : sel.Top - Gap - bar.Height >= 0 ? sel.Top - Gap - bar.Height : sel.Bottom - Gap - bar.Height;
        return new(In(sel.Right - bar.Width, room.Width - bar.Width), In(y, room.Height - bar.Height));
    }

    /// <summary>Пікселі монітора; щонайменше один і не за межами знімка.</summary>
    public static Int32Rect Pixels(Rect r, double scale, int width, int height)
    {
        int x = Math.Clamp((int)Math.Round(r.Left * scale), 0, width - 1), y = Math.Clamp((int)Math.Round(r.Top * scale), 0, height - 1);
        return new(x, y, Math.Clamp((int)Math.Round(r.Right * scale) - x, 1, width - x), Math.Clamp((int)Math.Round(r.Bottom * scale) - y, 1, height - y));
    }

    /// <summary>
    /// Крихітна копія для розмиття: один піксель — середній колір цілої клітинки. Розтягнута назад, вона вже не містить літер.
    /// Випадкова домішка не дає підібрати текст, порівнюючи середні кольори з відомими шрифтами.
    /// </summary>
    public static BitmapSource Coarse(BitmapSource shot, int cell)
    {
        int w = shot.PixelWidth, h = shot.PixelHeight, cols = (w + cell - 1) / cell, rows = (h + cell - 1) / cell;
        var small = new byte[cols * rows * 4];
        var band = new byte[w * 4 * cell];
        for (var row = 0; row < rows; row++)
        {
            var high = Math.Min(cell, h - row * cell);
            shot.CopyPixels(new(0, row * cell, w, high), band, w * 4, 0);
            for (var col = 0; col < cols; col++)
            {
                var (from, to) = (col * cell, Math.Min(w, (col + 1) * cell));
                var noise = System.Security.Cryptography.RandomNumberGenerator.GetInt32(-Noise, Noise + 1); // одна на всі кольори, щоб сіре лишалося сірим
                for (var c = 0; c < 3; c++)
                {
                    long sum = 0;
                    for (var y = 0; y < high; y++) for (var x = from; x < to; x++) sum += band[(y * w + x) * 4 + c];
                    small[(row * cols + col) * 4 + c] = (byte)Math.Clamp(sum / (high * (to - from)) + noise, 0, 255);
                }
            }
        }
        var s = BitmapSource.Create(cols, rows, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, small, cols * 4);
        s.Freeze();
        return s;
    }
    public const int Noise = 5;

    /// <summary>Знайдене на знімку — згори донизу, а що на одній висоті — в один рядок.</summary>
    public static string Rows(IEnumerable<(Rect Box, string Text)> found)
    {
        var all = found.ToList();
        if (Gutter(all) is { } x) return Rows(all.Where(f => f.Box.Left < x)) + Environment.NewLine + Environment.NewLine + Rows(all.Where(f => f.Box.Left >= x));
        var rows = new List<List<(Rect Box, string Text)>>();
        foreach (var f in all.OrderBy(f => f.Box.Top + f.Box.Height / 2))
        {
            var mid = f.Box.Top + f.Box.Height / 2;
            if (rows.LastOrDefault() is { } row && row.Any(r => mid > r.Box.Top + r.Box.Height * 0.25 && mid < r.Box.Bottom - r.Box.Height * 0.25)) row.Add(f);
            else rows.Add([f]);
        }
        return string.Join(Environment.NewLine, rows.Select(r => string.Join(" ", r.OrderBy(f => f.Box.Left).Select(f => f.Text))));
    }

    /// <summary>Порожня смуга між колонками. Якщо рядки обабіч стоять врівень — це таблиця, її читаємо впоперек.</summary>
    static double? Gutter(List<(Rect Box, string Text)> all)
    {
        if (all.Count < 6) return null;
        var gap = all.Select(f => f.Box.Height).Order().ElementAt(all.Count / 2) * 1.5;
        var right = double.MinValue;
        foreach (var f in all.OrderBy(f => f.Box.Left))
        {
            var x = f.Box.Left;
            if (right > double.MinValue && x - right >= gap)
            {
                var (a, b) = (all.Where(o => o.Box.Left < x).ToList(), all.Where(o => o.Box.Left >= x).ToList());
                var (few, many) = a.Count < b.Count ? (a, b) : (b, a);
                var level = few.Count(o => many.Any(p => Math.Abs(o.Box.Top + o.Box.Height / 2 - p.Box.Top - p.Box.Height / 2) < o.Box.Height * 0.2));
                if (few.Count >= 3 && level < few.Count * 0.6) return x;
            }
            right = Math.Max(right, f.Box.Right);
        }
        return null;
    }

    const string Latin = "ABCEHIKMOPTXYaceiopxy", Cyrillic = "АВСЕНІКМОРТХУасеіорху";

    /// <summary>Слово з двох абеток водночас — це сплутані схожі літери: «Qw3rtу» з українською «у» паролем уже не буде.</summary>
    public static string OneScript(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\w+", m =>
    {
        static bool Lat(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
        static bool Cyr(char c) => c is >= '\u0400' and <= '\u052F';
        var w = m.Value;
        if (!w.Any(Lat) || !w.Any(Cyr)) return w;
        // Вирішують літери, які є лише в одній абетці; якщо таких порівну — кого більше
        int lat = w.Count(c => Lat(c) && !Latin.Contains(c)), cyr = w.Count(c => Cyr(c) && !Cyrillic.Contains(c));
        if (lat == cyr) (lat, cyr) = (w.Count(Lat), w.Count(Cyr));
        var (from, to) = lat >= cyr ? (Cyrillic, Latin) : (Latin, Cyrillic);
        return string.Concat(w.Select(c => from.IndexOf(c) is >= 0 and var i ? to[i] : c));
    });

    public static string FileName(DateTime at) => $"Знімок {at:yyyy-MM-dd HH-mm-ss}.png";
}
