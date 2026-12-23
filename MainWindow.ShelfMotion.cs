using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

// Рухи полиці. Полиця щоразу будується наново, тож перед перебудовою запам'ятовуємо, де стояли плитки,
// а після неї кожна їде зі свого старого місця на нове. Стос відкривається й закривається однією цілою сіткою, як тека на iPhone.
public partial class MainWindow
{
    static readonly Point RowPic = new(38, 32), GridPic = new(StackCell / 2, StackCell / 2); // центр картинки в плитці ряду й сітки
    const double RowStep = 78;

    bool ShelfMoves => Settings.Current.ShelfMotion && Rich && !_flowing;
    bool ShelfOpen => _shown && (_expanded || !_island) && ShelfPanel.Visibility == Visibility.Visible && !_dragOver && !_magnet;

    /// <summary>Плитка до перебудови: де була (у клітинці полиці) і де це на картці.</summary>
    sealed record OldTile(FrameworkElement View, List<ShelfItem> Items, Point At, Point OnCard);
    sealed record ShelfShot(List<OldTile> Tiles, bool Grid, Image? Whole); // Whole — знімок сітки, коли стос закривають

    ShelfShot? ShootShelf()
    {
        if (!ShelfMoves || !ShelfOpen || _shownTab != IslandTab.Shelf) return null;
        var grid = StackView.Visibility == Visibility.Visible;
        if (!grid && ShelfScroll.Visibility != Visibility.Visible) return new([], false, null);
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
        var closing = grid && !_shelf.Items.Any(i => i.Group == _openStack && _openStack != null);
        return new(tiles, grid, closing ? Ghost(StackScroll, 1) : null);
    }

    void MoveShelf(ShelfShot? was)
    {
        if (was == null || !ShelfOpen || _shownTab != IslandTab.Shelf) return;
        var grid = StackAsGrid;
        var old = new Dictionary<ShelfItem, OldTile>();
        foreach (var t in was.Tiles) foreach (var i in t.Items) old.TryAdd(i, t);
        var target = new Dictionary<ShelfItem, Point>();
        var children = (grid ? StackItems : (Panel)ShelfItems).Children;
        if (grid && !was.Grid)
        {
            foreach (var t in was.Tiles)
            {
                var opened = t.Items[0].Group == _openStack;
                if (opened) ZoomGrid(t.At - new Vector(6, 6), GridSize(t.Items.Count));
                Leave(t, false, default, opened ? 1.15 : 0.9, 0, opened ? 90 : 140);
            }
            return;
        }
        for (var n = 0; n < children.Count; n++)
        {
            var tile = (FrameworkElement)children[n];
            var at = grid ? new Point(6 + n % 4 * StackCell + GridPic.X, 6 + n / 4 * StackCell + GridPic.Y - (was.Grid ? StackScroll.VerticalOffset : 0))
                : new Point(6 + 1 + n * RowStep + RowPic.X - (was.Grid ? 0 : ShelfScroll.HorizontalOffset), 4 + RowPic.Y);
            if (tile.Tag is not List<ShelfItem> items) { if (was.Grid != grid) Arrive(tile, RowPic, default, 0.8, 0, 200); continue; }
            foreach (var i in items) target[i] = at;
            var pic = grid ? GridPic : RowPic;
            if (at.Y > 340 || at.X > 420) continue; // не видно
            var spring = new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut };
            if (was.Grid && !grid) Arrive(tile, pic, default, 0.8, old.ContainsKey(items[0]) ? 190 : 120, 380, spring); // стос приймає сітку, сусіди повертаються
            else if (!old.TryGetValue(items[0], out var from)) Arrive(tile, pic, default, 0.3, 0, 460, spring); // новий файл вистрибує
            else if ((from.At - at).Length > 1)
                Arrive(tile, pic, from.At - at, 1, 0, 420, new BackEase { Amplitude = grid ? 0.12 : 0.25, EasingMode = EasingMode.EaseOut }, fade: false);
        }

        if (was.Grid && !grid)
        {
            if (was.Whole is { } whole)
            {
                var home = was.Tiles.Count > 0 && target.TryGetValue(was.Tiles[0].Items[0], out var to) ? to - new Vector(6, 6) : (Point?)null;
                ShrinkGrid(whole, home, GridSize(_shelf.Items.Count(i => i.Group != null && i.Group == was.Tiles.FirstOrDefault()?.Items[0].Group)));
            }
            HoldHeight(420);
            return;
        }
        // Прибране стискається й тане
        var k = 0;
        foreach (var t in was.Tiles)
            if (!t.Items.Any(_shelf.Items.Contains)) Leave(t, grid, default, 0.2, k++ * 30, 240);
    }

    // ---------- Стос як тека: уся сітка росте з нього й ховається в нього ----------

    /// <summary>Видимий розмір сітки з n файлів.</summary>
    static Size GridSize(int n) => new(Math.Clamp(n, 1, 4) * StackCell, Math.Min(284, (Math.Max(n, 1) + 3) / 4 * StackCell));

    /// <summary>Масштаб, за якого сітка має розмір стосу, і нерухома точка, з якою вона при цьому лягає рівно на нього.</summary>
    static (double Scale, Point Fixed) IntoStack(Point stack, Size grid)
    {
        var s = 46 / Math.Max(grid.Width, grid.Height);
        return (s, new((stack.X - s * grid.Width / 2) / (1 - s), (stack.Y - s * grid.Height / 2) / (1 - s)));
    }

    void ZoomGrid(Point stack, Size grid)
    {
        var (s, c) = IntoStack(stack, grid);
        GrowGrid(s, c, 460);
    }

    void GrowGrid(double from, Point fixedAt, int ms)
    {
        var size = new ScaleTransform(1, 1, fixedAt.X, fixedAt.Y);
        StackScroll.RenderTransform = size;
        StackScroll.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX); // рухається одна картинка, а не 16
        var grow = new DoubleAnimation(from, 1, Ms(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(grow, FlowRate);
        size.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        grow.Completed += (_, _) =>
        {
            if (StackScroll.RenderTransform != size) return; // вже відкривають інший
            StackScroll.RenderTransform = Transform.Identity;
            StackScroll.CacheMode = null;
        };
        size.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        StackScroll.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(150)) { FillBehavior = FillBehavior.Stop });
    }

    void ShrinkGrid(Image ghost, Point? stack, Size grid)
    {
        var (s, c) = stack is { } p ? IntoStack(p, grid) : (0.9, new Point(162, 142));
        var size = new ScaleTransform(1, 1, c.X, c.Y);
        ghost.RenderTransform = size;
        FlyLayer.Children.Add(ghost);
        var shrink = new DoubleAnimation(s, Ms(340)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(shrink, FlowRate);
        size.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        var fade = new DoubleAnimation(0, Ms(stack == null ? 200 : 140)) { BeginTime = TimeSpan.FromMilliseconds(stack == null ? 0 : 200) };
        fade.Completed += (_, _) => FlyLayer.Children.Remove(ghost);
        ghost.BeginAnimation(OpacityProperty, fade);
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
        tile.BeginAnimation(OpacityProperty, ListMotion.Show(begin, 180, tile.Opacity));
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
        if (StackAsGrid) { GrowGrid(0.92, new Point(162, 142), 460); return; }
        for (var i = 0; i < Math.Min(ShelfItems.Children.Count, 5); i++)
            Arrive((FrameworkElement)ShelfItems.Children[i], RowPic, new Vector(0, 18), 0.7, 90 + i * 55, 460, new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut });
    }

    // ---------- Плитка під пальцем ----------

    /// <summary>Наведення піднімає плитку, натискання вдавлює, відпускання пружинить.</summary>
    /// <returns>Повернути плитку до її звичайного розміру (rest).</returns>
    Action Touchable(FrameworkElement tile, FrameworkElement face, Func<double> rest, double lift = 1.06)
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
        void Settle() => Go(rest() * (tile.IsMouseOver ? lift : 1), 420, new ElasticEase { Oscillations = 1, Springiness = 5 });
        tile.MouseEnter += (_, _) => Settle();
        tile.MouseLeave += (_, _) => Go(rest(), 200, new CubicEase { EasingMode = EasingMode.EaseOut });
        tile.PreviewMouseLeftButtonDown += (_, _) => Go(rest() * 0.88, 110, new CubicEase { EasingMode = EasingMode.EaseOut });
        tile.PreviewMouseLeftButtonUp += (_, _) => Settle();
        return Settle;
    }

    /// <summary>
    /// Наведення на плитку полиці, стиль — Settings.ShelfHover: Fan — стос розкривається віялом, Buttons — картинка підіймається
    /// (в обох кнопки стають на місце назви), Focus — сусіди тьмяніють, Photo — кнопки прямо на картинці.
    /// </summary>
    void HoverStyle(FrameworkElement tile, Grid pic, TextBlock name, FrameworkElement actions, Border[] cards, List<ShelfItem> items)
    {
        var style = Settings.Current.ShelfHover;
        var lift = new TranslateTransform();
        foreach (var part in pic.Children.OfType<FrameworkElement>().Except(cards)) part.RenderTransform = lift;
        var rise = new TranslateTransform();
        actions.RenderTransform = rise;
        var filled = false;
        void Go(IAnimatable what, DependencyProperty p, double to, bool spring = true) => what.BeginAnimation(p, new DoubleAnimation(to, Ms(!Settings.Current.ShelfMotion || !Rich ? 1 : spring ? 340 : 160))
            { EasingFunction = spring ? new BackEase { Amplitude = 0.8, EasingMode = EasingMode.EaseOut } : null });

        void Set(bool on)
        {
            actions.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on)
            {
                actions.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(140)));
                rise.Y = 8;
                Go(rise, TranslateTransform.YProperty, 0);
            }
            else rise.BeginAnimation(TranslateTransform.YProperty, null);
            if (style is "Fan" or "Buttons") Go(name, OpacityProperty, on ? 0 : 1, spring: false);
            if (style != "Focus") Go(lift, TranslateTransform.YProperty, on ? -3 : 0);
            if (style == "Fan")
            {
                if (on && !filled)
                {
                    // На картках — справжні сусідні фото зі стосу, вантажимо лише коли навели
                    filled = true;
                    foreach (var (card, item) in cards.Zip(items.Skip(1).Where(i => IsVisual(i.Path) && i.Exists))) _ = LoadThumb(card, item.Path, true);
                }
                for (var i = 0; i < cards.Length; i++)
                {
                    var side = i == 0 ? 1 : -1;
                    var parts = (TransformGroup)cards[i].RenderTransform;
                    Go(parts.Children[0], RotateTransform.AngleProperty, on ? 17 * side : i == 0 ? 10 : -6);
                    Go(parts.Children[1], TranslateTransform.XProperty, on ? 11 * side : 0);
                }
            }
            if (style == "Focus")
                foreach (var other in ShelfItems.Children.OfType<FrameworkElement>().Where(o => o != tile))
                    Go(other, OpacityProperty, (double)other.GetAnimationBaseValue(OpacityProperty) * (on ? 0.35 : 1), spring: false);
        }
        tile.MouseEnter += (_, _) => Set(true);
        tile.MouseLeave += (_, _) => Set(false);
    }

    /// <summary>Знімок елемента для шару поверх картки, на тому самому місці.</summary>
    Image Ghost(FrameworkElement pic, double sharp)
    {
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX * sharp;
        var (w, h) = (pic.ActualWidth, pic.ActualHeight);
        var shot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w * dpi), (int)(h * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        var draw = new DrawingVisual();
        using (var dc = draw.RenderOpen())
            dc.DrawRectangle(new VisualBrush(pic) { Viewbox = new Rect((Point)VisualTreeHelper.GetOffset(pic), new Size(w, h)), ViewboxUnits = BrushMappingMode.Absolute }, null, new Rect(0, 0, w, h));
        shot.Render(draw);
        var ghost = new Image { Source = shot, Width = w, Height = h };
        var at = pic.TranslatePoint(new Point(0, 0), Card);
        Canvas.SetLeft(ghost, at.X);
        Canvas.SetTop(ghost, at.Y);
        return ghost;
    }

    /// <summary>Файл відкривається: його картинка виростає й розчиняється, як застосунок на iPhone.</summary>
    void ZoomOpen(FrameworkElement pic)
    {
        if (!Settings.Current.ShelfMotion || !Rich || pic.ActualWidth == 0 || !pic.IsDescendantOf(Card)) return;
        var ghost = Ghost(pic, 1.5);
        var size = new ScaleTransform(1, 1);
        (ghost.RenderTransform, ghost.RenderTransformOrigin) = (size, new Point(0.5, 0.5));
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
