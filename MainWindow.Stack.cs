using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

// Розгорнутий стос: сітка мініатюр, де можна позначити кілька файлів і працювати лише з ними.
public partial class MainWindow
{
    readonly HashSet<ShelfItem> _picked = [];
    readonly List<Action> _paintPicks = []; // перефарбувати позначки, не перебудовуючи сітку
    string? _stackShown;                    // який стос уже розкрито: анімація розльоту лише раз
    const double StackCell = 81;            // чотири в ряд

    bool StackAsGrid => _openStack != null && Settings.Current.StackGrid;

    void InitStack()
    {
        ShelfBackBtn.Click += (_, _) => { _openStack = null; RefreshShelf(); };
        ShelfAllBtn.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            var all = OpenStackItems();
            if (_picked.Count == all.Count) _picked.Clear(); else _picked.UnionWith(all);
            PicksChanged();
        };
        // Колесо гортає фото, а не міняє гучність плеєра
        StackScroll.PreviewMouseWheel += (_, e) => { StackScroll.ScrollToVerticalOffset(StackScroll.VerticalOffset - e.Delta / 2.0); e.Handled = true; };
    }

    List<ShelfItem> OpenStackItems() => _shelf.Items.Where(i => i.Group == _openStack).ToList();

    void OpenStack(string? group)
    {
        CaptureTab();
        _openStack = group;
        _tab = IslandTab.Shelf;
        RefreshShelf();
    }

    void RefreshStack(List<ShelfItem>? items)
    {
        _picked.IntersectWith(items ?? []);
        _paintPicks.Clear();
        StackItems.Children.Clear();
        ShelfBackBtn.Visibility = ShelfAllBtn.Visibility = StackView.Visibility = items != null ? Visibility.Visible : Visibility.Collapsed;
        var fresh = items != null && _stackShown != _openStack;
        _stackShown = items != null ? _openStack : null;
        if (items == null) return;
        if (fresh) StackScroll.ScrollToTop();
        for (var i = 0; i < items.Count; i++)
        {
            var tile = StackTile(items[i]);
            StackItems.Children.Add(tile);
            if (fresh) FlyOut(tile, i);
        }
        PicksChanged();
    }

    /// <summary>Фото розлітаються зі стосу на свої місця.</summary>
    static void FlyOut(FrameworkElement tile, int index)
    {
        if (index >= 16) return; // нижче видимої частини
        var shift = new TranslateTransform();
        var scale = new ScaleTransform(1, 1);
        tile.RenderTransformOrigin = new Point(0.5, 0.5);
        tile.RenderTransform = new TransformGroup { Children = { scale, shift } };
        var begin = TimeSpan.FromMilliseconds(index * 16);
        DoubleAnimation To(double from, double to) => new(from, to, Ms(360))
            { BeginTime = begin, FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        shift.X = (1.5 - index % 4) * StackCell;
        shift.Y = -(index / 4) * StackCell;
        scale.ScaleX = scale.ScaleY = 0.55;
        tile.Opacity = 0;
        void Run(Animatable a, DependencyProperty p, double from, double to)
        {
            var anim = To(from, to);
            anim.Completed += (_, _) => a.SetValue(p, to);
            a.BeginAnimation(p, anim);
        }
        Run(shift, TranslateTransform.XProperty, shift.X, 0);
        Run(shift, TranslateTransform.YProperty, shift.Y, 0);
        Run(scale, ScaleTransform.ScaleXProperty, 0.55, 1);
        Run(scale, ScaleTransform.ScaleYProperty, 0.55, 1);
        var fade = To(0, 1);
        fade.Completed += (_, _) => tile.Opacity = 1;
        tile.BeginAnimation(OpacityProperty, fade);
    }

    FrameworkElement StackTile(ShelfItem item)
    {
        var photo = IsVisual(item.Path);
        var accent = new SolidColorBrush(AccentBrush.Color);
        var thumb = new Border { CornerRadius = new CornerRadius(photo ? 11 : 0), Margin = photo ? default : new Thickness(16, 7, 16, 23) };
        var ring = new Border { CornerRadius = new CornerRadius(11), BorderBrush = accent, BorderThickness = new Thickness(3) };
        var check = Glyph("\uE73E", 10, Brushes.Black);
        var mark = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5), Child = check,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 5, 5),
        };
        var pic = new Grid { RenderTransformOrigin = new Point(0.5, 0.5) };
        pic.Children.Add(new Border { CornerRadius = new CornerRadius(11), Background = Row });
        if (!item.Exists || !photo) pic.Children.Add(Glyph(item.IsFolder ? "\uE8B7" : "\uE8A5", 24, Dim));
        pic.Children.Add(thumb);
        if (!photo) // документи без назви не відрізнити
            pic.Children.Add(new TextBlock { Text = item.Name, FontSize = 10, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(5, 0, 5, 5) });
        pic.Children.Add(ring);
        pic.Children.Add(mark);
        if (item.Exists) _ = LoadThumb(thumb, item.Path, photo);

        var tile = new Border
        {
            Width = StackCell, Height = StackCell, Padding = new Thickness(2.5), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = pic,
            Opacity = item.Exists ? 1 : 0.4, ToolTip = item.Exists ? $"{item.Name}\nКлацніть — вибрати · двічі — відкрити · потягніть — перенести" : $"Оригінал не знайдено:\n{item.Path}",
        };
        void Paint()
        {
            var on = _picked.Contains(item);
            ring.Visibility = check.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            mark.Background = on ? accent : Frozen("#59000000");
            // Порожні кружечки — коли вже щось вибрано або мишу наведено
            mark.Visibility = on || _picked.Count > 0 || tile.IsMouseOver ? Visibility.Visible : Visibility.Collapsed;
            pic.RenderTransform = on ? new ScaleTransform(0.92, 0.92) : Transform.Identity;
        }
        _paintPicks.Add(Paint);
        tile.MouseEnter += (_, _) => Paint();
        tile.MouseLeave += (_, _) => Paint();
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2) Open(item);
            _tileDown = e.GetPosition(this);
        };
        tile.MouseMove += (_, e) =>
        {
            // Тягнуть вибраний файл — їдуть усі вибрані; невибраний — лише він
            var move = _picked.Contains(item) ? OpenStackItems().Where(_picked.Contains).ToList() : [item];
            var paths = move.Where(i => i.Exists).Select(i => i.Path).ToArray();
            DragOutIfMoved(tile, e, paths, paths.Length == 0);
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            if (_tileDown == null) return; // це було перетягування
            _tileDown = null;
            e.Handled = true;
            if (!_picked.Remove(item)) _picked.Add(item); // подвійний клік перемикає двічі, тож вибір не міняється
            PicksChanged();
        };
        tile.MouseRightButtonDown += (_, _) =>
            tile.ContextMenu = TileMenu(_picked.Contains(item) ? OpenStackItems().Where(_picked.Contains).ToList() : [item]);
        return tile;
    }

    void PicksChanged()
    {
        foreach (var paint in _paintPicks) paint();
        RefreshShelfTitle();
        var all = OpenStackItems();
        ShelfAllText.Text = _picked.Count > 0 && _picked.Count == all.Count ? "Зняти" : "Вибрати всі";
        StackBar.Children.Clear();
        StackBar.Visibility = _picked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_picked.Count == 0) return;
        List<ShelfItem> Picked() => all.Where(_picked.Contains).ToList();
        StackBar.Children.Add(PillButton("Копіювати", accent: true, () => CopyToClipboard(Picked())));
        if (BridgeOn && _bridge.Peers.OrderByDescending(p => p.IsPhone).FirstOrDefault() is { } peer)
            StackBar.Children.Add(PillButton(peer.IsPhone ? "На телефон" : "На ПК", accent: false,
                () => SendTo(peer, Picked().Where(i => i.Exists).Select(i => i.Path).ToArray())));
        StackBar.Children.Add(PillButton("Прибрати з полиці", accent: false, () => _shelf.Remove(Picked())));
    }
}
