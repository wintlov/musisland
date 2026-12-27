using System.Windows;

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

    public static string FileName(DateTime at) => $"Знімок {at:yyyy-MM-dd HH-mm-ss}.png";
}
