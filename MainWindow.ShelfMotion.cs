using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

// Рухи полиці. Полиця щоразу будується наново, тож перед перебудовою запам'ятовуємо, де стояли плитки,
// а після неї кожна летить зі свого старого місця на нове: стос розсипається, збирається, сусіди зсуваються.
public partial class MainWindow
{
    static readonly Point RowPic = new(38, 32), GridPic = new(StackCell / 2, StackCell / 2); // центр картинки в плитці ряду й сітки
    const double RowStep = 78, GridScale = 52 / 76.0;

    bool ShelfMoves => Settings.Current.ShelfMotion && Rich && !_flowing;
    bool ShelfOpen => _shown && (_expanded || !_island) && ShelfPanel.Visibility == Visibility.Visible && !_dragOver && !_magnet;

    /// <summary>Плитка до перебудови: де була (у клітинці полиці) і де це на картці.</summary>
    sealed record OldTile(FrameworkElement View, List<ShelfItem> Items, Point At, Point OnCard);
    sealed record ShelfShot(List<OldTile> Tiles, bool Grid, Point Origin);

    ShelfShot? ShootShelf()
    {
        if (!ShelfMoves || !ShelfOpen || _shownTab != IslandTab.Shelf) return null;
        var grid = StackView.Visibility == Visibility.Visible;
        if (!grid && ShelfScroll.Visibility != Visibility.Visible) return new([], false, default);
        FrameworkElement view = grid ? StackScroll : ShelfScroll;
        var (inset, pic) = grid ? (new Vector(6, 6), GridPic) : (new Vector(6, 4), RowPic);
        var tiles = new List<OldTile>();
        foreach (FrameworkElement t in (grid ? StackItems : (Panel)ShelfItems).Children)
        {
            if (t.Tag is not List<ShelfItem> items || t.ActualWidth == 0) continue;
            var p = t.TranslatePoint(pic, view);
            if (p.X < -40 || p.Y < -40 || p.X > view.ActualWidth + 40 || p.Y > view.ActualHeight + 40) continue; // за межами видимого
            tiles.Add(new(t, items, p + inset, t.TranslatePoint(new Point(0, 0), Card)));
        }
        return new(tiles, grid, view.TranslatePoint(new Point(0, 0), Card) - inset);
    }

    void MoveShelf(ShelfShot? was)
    {
        if (was == null || !ShelfOpen || _shownTab != IslandTab.Shelf) return;
        var grid = StackAsGrid;
        var old = new Dictionary<ShelfItem, OldTile>();
        foreach (var t in was.Tiles) foreach (var i in t.Items) old.TryAdd(i, t);
        var target = new Dictionary<ShelfItem, Point>();
        var children = (grid ? StackItems : (Panel)ShelfItems).Children;
        for (var n = 0; n < children.Count; n++)
        {
            var tile = (FrameworkElement)children[n];
            var at = grid ? new Point(6 + n % 4 * StackCell + GridPic.X, 6 + n / 4 * StackCell + GridPic.Y - (was.Grid ? StackScroll.VerticalOffset : 0))
                : new Point(6 + 1 + n * RowStep + RowPic.X - (was.Grid ? 0 : ShelfScroll.HorizontalOffset), 4 + RowPic.Y);
            if (tile.Tag is not List<ShelfItem> items) { if (was.Grid != grid) Arrive(tile, RowPic, default, 0.8, 0, 200); continue; }
            foreach (var i in items) target[i] = at;
            var pic = grid ? GridPic : RowPic;
            if (at.Y > 340 || at.X > 420) continue; // не видно
            if (!old.TryGetValue(items[0], out var from)) Arrive(tile, pic, default, was.Grid && !grid ? 0.85 : 0.3, was.Grid && !grid ? 60 : 0, 460, new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut }); // новий файл вистрибує
            else if (was.Grid && !grid) Arrive(tile, pic, default, 0.7, 200, 420, new BackEase { Amplitude = 0.9, EasingMode = EasingMode.EaseOut }); // стос, у який зібралися фото
            else if ((from.At - at).Length > 1)
                Arrive(tile, pic, from.At - at, grid && !was.Grid ? GridScale : 1, grid && !was.Grid ? n * 18 : 0, grid && !was.Grid ? 460 : 420,
                    new BackEase { Amplitude = grid ? 0.12 : 0.25, EasingMode = EasingMode.EaseOut }, fade: false);
        }

        // Те, чого вже немає: фото збираються у свій стос, прибране стискається й тане
        var k = 0;
        foreach (var t in was.Tiles)
        {
            if (t.Items.Any(i => _shelf.Items.Contains(i)) && was.Grid == grid) continue;
            var home = was.Grid && !grid && target.TryGetValue(t.Items[0], out var to) ? to - t.At : (Vector?)null;
            if (!was.Grid && grid) { if (!t.Items.Any(target.ContainsKey)) Leave(t, was.Grid, default, 0.9, 0, 140); continue; }
            Leave(t, was.Grid, home ?? default, home != null ? GridScale : 0.2, k++ * (home != null ? 12 : 30), home != null ? 340 : 240);
        }
        if (was.Grid && !grid) HoldHeight(420);
    }

    /// <summary>Плитка з'являється: з місця from (відносно свого) й розміру scale — у звичайний стан.</summary>
    void Arrive(FrameworkElement tile, Point pic, Vector from, double scale, int begin, int ms, IEasingFunction? ease = null, bool fade = true)
    {
        var size = new ScaleTransform(scale, scale, pic.X, pic.Y);
        var move = new TranslateTransform(from.X, from.Y);
        tile.RenderTransform = new TransformGroup { Children = { size, move } };
        DoubleAnimation To(double to)
        {
            var a = new DoubleAnimation(to, Ms(ms)) { BeginTime = TimeSpan.FromMilliseconds(begin), EasingFunction = ease };
            Timeline.SetDesiredFrameRate(a, FlowRate);
            return a;
        }
        move.BeginAnimation(TranslateTransform.XProperty, To(0));
        move.BeginAnimation(TranslateTransform.YProperty, To(0));
        size.BeginAnimation(ScaleTransform.ScaleXProperty, To(1));
        size.BeginAnimation(ScaleTransform.ScaleYProperty, To(1));
        if (!fade) return;
        var full = tile.Opacity;
        tile.Opacity = 0;
        tile.BeginAnimation(OpacityProperty, new DoubleAnimation(full, Ms(180)) { BeginTime = TimeSpan.FromMilliseconds(begin) });
    }

    /// <summary>Стара плитка живе ще мить поверх картки: летить на to, зменшується й тане.</summary>
    void Leave(OldTile t, bool grid, Vector to, double scale, int begin, int ms)
    {
        var tile = t.View;
        var pic = grid ? GridPic : RowPic;
        var size = new ScaleTransform(1, 1, pic.X, pic.Y);
        var move = new TranslateTransform();
        tile.RenderTransform = new TransformGroup { Children = { size, move } };
        Canvas.SetLeft(tile, t.OnCard.X);
        Canvas.SetTop(tile, t.OnCard.Y);
        FlyLayer.Children.Add(tile); // шар не ловить мишу
        DoubleAnimation To(double v) => new(v, Ms(ms)) { BeginTime = TimeSpan.FromMilliseconds(begin), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        move.BeginAnimation(TranslateTransform.XProperty, To(to.X));
        move.BeginAnimation(TranslateTransform.YProperty, To(to.Y));
        size.BeginAnimation(ScaleTransform.ScaleXProperty, To(scale));
        size.BeginAnimation(ScaleTransform.ScaleYProperty, To(scale));
        var fade = new DoubleAnimation(0, Ms(ms / 2)) { BeginTime = TimeSpan.FromMilliseconds(begin + ms / 2) };
        fade.Completed += (_, _) => FlyLayer.Children.Remove(tile);
        tile.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Полицю щойно відкрили: плитки з'являються одна за одною.</summary>
    void PlayShelf()
    {
        if (!Settings.Current.ShelfMotion || !Rich) return;
        var tiles = (StackAsGrid ? StackItems : (Panel)ShelfItems).Children;
        for (var i = 0; i < Math.Min(tiles.Count, StackAsGrid ? 16 : 5); i++)
            Arrive((FrameworkElement)tiles[i], StackAsGrid ? GridPic : RowPic, new Vector(0, 18), 0.7, 90 + i * (StackAsGrid ? 20 : 55), 460, new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut });
    }

    // ---------- Плитка під пальцем ----------

    /// <summary>Наведення піднімає плитку, натискання вдавлює, відпускання пружинить.</summary>
    /// <returns>Повернути плитку до її звичайного розміру (rest).</returns>
    Action Touchable(FrameworkElement tile, FrameworkElement face, Func<double> rest)
    {
        var size = new ScaleTransform(rest(), rest());
        face.RenderTransformOrigin = new Point(0.5, 0.5);
        face.RenderTransform = size;
        void Go(double to, int ms, IEasingFunction ease)
        {
            if (!Settings.Current.ShelfMotion || !Rich)
            {
                size.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                size.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                size.ScaleX = size.ScaleY = rest();
                return;
            }
            var a = new DoubleAnimation(to, Ms(ms)) { EasingFunction = ease };
            size.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            size.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        void Settle() => Go(rest() * (tile.IsMouseOver ? 1.06 : 1), 420, new ElasticEase { Oscillations = 1, Springiness = 5 });
        tile.MouseEnter += (_, _) => Settle();
        tile.MouseLeave += (_, _) => Go(rest(), 200, new CubicEase { EasingMode = EasingMode.EaseOut });
        tile.PreviewMouseLeftButtonDown += (_, _) => Go(rest() * 0.88, 110, new CubicEase { EasingMode = EasingMode.EaseOut });
        tile.PreviewMouseLeftButtonUp += (_, _) => Settle();
        return Settle;
    }

    /// <summary>Файл відкривається: його картинка виростає й розчиняється, як застосунок на iPhone.</summary>
    void ZoomOpen(FrameworkElement pic)
    {
        if (!Settings.Current.ShelfMotion || !Rich || pic.ActualWidth == 0 || !pic.IsDescendantOf(Card)) return;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX * 1.5;
        var (w, h) = (pic.ActualWidth, pic.ActualHeight);
        var shot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w * dpi), (int)(h * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        var draw = new DrawingVisual();
        using (var dc = draw.RenderOpen())
            dc.DrawRectangle(new VisualBrush(pic) { Viewbox = new Rect((Point)VisualTreeHelper.GetOffset(pic), new Size(w, h)), ViewboxUnits = BrushMappingMode.Absolute }, null, new Rect(0, 0, w, h));
        shot.Render(draw);
        var size = new ScaleTransform(1, 1);
        var ghost = new Image { Source = shot, Width = w, Height = h, RenderTransform = size, RenderTransformOrigin = new Point(0.5, 0.5) };
        var at = pic.TranslatePoint(new Point(0, 0), Card);
        Canvas.SetLeft(ghost, at.X);
        Canvas.SetTop(ghost, at.Y);
        FlyLayer.Children.Add(ghost);
        var grow = new DoubleAnimation(3.4, Ms(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        var fade = new DoubleAnimation(0.95, 0, Ms(420)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => FlyLayer.Children.Remove(ghost);
        ghost.BeginAnimation(OpacityProperty, fade);
    }

    // ---------- Плавна прокрутка ----------

    static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached("Offset", typeof(double), typeof(MainWindow), new PropertyMetadata(0.0, (d, e) =>
    {
        var v = (ScrollViewer)d;
        if (v.ScrollableWidth > 0) v.ScrollToHorizontalOffset((double)e.NewValue); else v.ScrollToVerticalOffset((double)e.NewValue);
    }));
    readonly Dictionary<ScrollViewer, double> _scrollTo = [];

    void Glide(ScrollViewer v, double by)
    {
        var (now, max) = v.ScrollableWidth > 0 ? (v.HorizontalOffset, v.ScrollableWidth) : (v.VerticalOffset, v.ScrollableHeight);
        var moving = _scrollTo.TryGetValue(v, out var aim);
        var to = Math.Clamp((moving ? aim : now) + by, 0, max); // швидкі оберти колеса додаються
        v.BeginAnimation(OffsetProperty, null);
        v.SetValue(OffsetProperty, now);
        if (!Settings.Current.ShelfMotion || !Rich) { v.SetValue(OffsetProperty, to); return; }
        _scrollTo[v] = to;
        var a = new DoubleAnimation(now, to, Ms(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        a.Completed += (_, _) => { if (_scrollTo.TryGetValue(v, out var last) && last == to) _scrollTo.Remove(v); };
        v.BeginAnimation(OffsetProperty, a);
    }
}
