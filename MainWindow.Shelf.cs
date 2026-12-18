using System.Collections.Specialized;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Musisland;

/// <summary>
/// ORBIT File Shelf в островку: вкладки «Медіа / Полиця», стоси файлів, швидкі дії,
/// кишеня під час перетягування, яка розкривається ще на підльоті до островка.
/// </summary>
public partial class MainWindow
{
    readonly Shelf _shelf = Settings.Current.ShelfRemember ? Shelf.Load(Shelf.FilePath) : new();
    readonly DispatcherTimer _shelfStatusTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    readonly DispatcherTimer _magnetTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    bool _dragOver, _draggingOut, _initDone, _menuOpen, _magnet, _shelfTab;
    bool? _pressBeganOutside;
    Point? _tileDown;
    string? _shelfStatus, _openStack;
    const double MagnetRadius = 120; // на якій відстані від капсули островок починає розкриватися
    static readonly Brush ShelfBorder = Frozen("#26FFFFFF"), ShelfBg = Frozen("#14FFFFFF"), TileHover = Frozen("#1FFFFFFF"),
        Dim = Frozen("#B3FFFFFF"), TabOn = Frozen("#40FFFFFF"), TabOffText = Frozen("#99FFFFFF"), CardBack = Frozen("#3A3A3C"),
        CardBack2 = Frozen("#2C2C2E"), MiniBtn = Frozen("#CC2C2C2E");

    /// <summary>Без музики островок лишається видимим як полиця — інакше файл нікуди перетягнути.</summary>
    bool WantVisible => _session != null || Settings.Current.Shelf;

    void InitShelf()
    {
        Card.AllowDrop = true;
        Card.DragEnter += Shelf_DragEnter;
        Card.DragOver += Shelf_DragOver;
        Card.DragLeave += Shelf_DragLeave;
        Card.Drop += Shelf_Drop;
        _shelf.Changed += () => { if (Settings.Current.ShelfRemember) _shelf.Save(Shelf.FilePath); RefreshShelf(); };
        _shelfStatusTimer.Tick += (_, _) => { _shelfStatusTimer.Stop(); _shelfStatus = null; RefreshShelfTitle(); };
        _magnetTimer.Tick += (_, _) => MagnetTick();
        _magnetTimer.Start();
        TabMedia.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowShelfTab(false); };
        TabShelf.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowShelfTab(true); };
        // Заголовок полиці тягне всі наявні файли разом
        ShelfTitle.MouseLeftButtonDown += (_, e) => { _tileDown = e.GetPosition(this); e.Handled = true; };
        ShelfTitle.MouseMove += (_, e) => DragOutIfMoved(ShelfTitle, e, _shelf.ExistingPaths(), false);
        ShelfTitle.MouseLeftButtonUp += (_, _) => _tileDown = null;
        // Колесо над полицею гортає її, а не міняє гучність плеєра
        ShelfScroll.PreviewMouseWheel += (_, e) =>
        {
            if (ShelfScroll.ScrollableWidth <= 0) return;
            ShelfScroll.ScrollToHorizontalOffset(ShelfScroll.HorizontalOffset - e.Delta / 2.0);
            e.Handled = true;
        };
        _shelfTab = _session == null;
        RefreshShelf();
    }

    /// <summary>Медіасесія з'явилася або зникла.</summary>
    void UpdateMediaPart()
    {
        if (_session == null) PillCoverBrush.ImageSource = null;
        RefreshShelf();
    }

    void ShowShelfTab(bool shelf)
    {
        if (_shelfTab == shelf) return;
        _shelfTab = shelf;
        _openStack = null;
        RefreshShelf();
    }

    /// <summary>Що видно в розгорнутому островку: вкладки, плеєр чи полиця.</summary>
    void ApplyLayout()
    {
        var on = Settings.Current.Shelf;
        var media = _session != null;
        var shelf = on && (!media || _shelfTab || _dragOver || _magnet);
        TabBar.Visibility = on && media ? Visibility.Visible : Visibility.Collapsed;
        MediaPart.Visibility = media && !shelf ? Visibility.Visible : Visibility.Collapsed;
        ShelfPanel.Visibility = shelf ? Visibility.Visible : Visibility.Collapsed;
        TabMedia.Background = shelf ? Brushes.Transparent : TabOn;
        TabShelf.Background = shelf ? TabOn : Brushes.Transparent;
        TabMediaText.Foreground = shelf ? TabOffText : Brushes.White;
        TabShelfText.Foreground = shelf ? Brushes.White : TabOffText;
        var count = _shelf.Items.Count;
        PillShelfChip.Visibility = on && media && count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PillShelfCount.Text = count.ToString();
        if (!media) SetPillText(count > 0 ? $"Полиця · {count}" : "Полиця", lyric: false);
    }

    // ---------- Розкриття на підльоті (як у полиць, що чекають наближення до краю екрана) ----------

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    void MagnetTick()
    {
        if (!Settings.Current.Shelf || !_shown || !_island || _draggingOut) { if (_magnet) EndMagnet(); return; }
        var down = (GetAsyncKeyState(0x01 /* VK_LBUTTON */) & 0x8000) != 0;
        if (!down) { _pressBeganOutside = null; if (_magnet) EndMagnet(); return; }
        // Натиск почався на самому островку — це клік чи рух вікна, а не перетягування файлу
        _pressBeganOutside ??= !CursorOverCard();
        if (_magnet || _pressBeganOutside != true || _expanded) return;
        var p = CursorInCard();
        var pill = PillRect;
        pill.Inflate(MagnetRadius, MagnetRadius);
        if (!pill.Contains(p)) return;
        _magnet = true;
        _collapseTimer.Stop();
        _openStack = null;
        SetExpanded(true);
        RefreshShelf();
    }

    void EndMagnet()
    {
        _magnet = false;
        if (_dragOver) return; // курсор уже над островком — далі веде OLE-перетягування
        RefreshShelf();
        if (_island && !CursorOverCard()) _collapseTimer.Start();
    }

    // ---------- Перетягування на полицю ----------

    void Shelf_DragEnter(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!Settings.Current.Shelf || _draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; return; }
        _dragOver = true;
        _collapseTimer.Stop();
        _openStack = null;
        SetExpanded(true);
        RefreshShelf();
        Shelf_DragOver(sender, e);
    }

    void Shelf_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        // Зберігаємо посилання: просимо Link, а якщо джерело не вміє — Copy. Move ніколи: оригінал лишається на місці.
        e.Effects = !_dragOver ? DragDropEffects.None
            : e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
    }

    void Shelf_DragLeave(object sender, DragEventArgs e)
    {
        // DragLeave приходить і при переході між дочірніми елементами — справжній вихід лише за межами видимої частини
        if (_mask.Rect.Contains(e.GetPosition(Card))) return;
        EndDragOver();
    }

    void Shelf_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!_dragOver) return;
        var paths = e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];
        var added = _shelf.Add(paths);
        _shelfTab = true;
        ShelfSay(added > 1 ? $"Додано стос: {added}" : added == 1 ? "Додано" : "Це вже на полиці");
        EndDragOver();
    }

    void EndDragOver()
    {
        _dragOver = false;
        RefreshShelf();
        if (_island && !CursorOverCard()) _collapseTimer.Start();
    }

    Point CursorInCard()
    {
        var p = System.Windows.Forms.Cursor.Position; // під час OLE-перетягування WPF не оновлює Mouse
        return Card.PointFromScreen(new Point(p.X, p.Y));
    }

    bool CursorOverCard() => _mask.Rect.Contains(CursorInCard());

    // ---------- Перетягування з полиці назовні ----------

    void DragOutIfMoved(FrameworkElement source, MouseEventArgs e, string[] paths, bool missing)
    {
        if (_tileDown is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - start;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _tileDown = null;
        if (paths.Length == 0) { ShelfSay(missing ? "Оригінал зник — нічого переносити" : "Немає файлів"); RefreshShelf(); return; }
        _draggingOut = true;
        try
        {
            // Тільки Copy/Link: Провідник не зможе «перемістити» оригінал з його папки
            DragDrop.DoDragDrop(source, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy | DragDropEffects.Link);
        }
        finally { _draggingOut = false; }
    }

    // ---------- Вигляд полиці ----------

    void RefreshShelf()
    {
        var stacks = _shelf.Stacks();
        var open = _openStack == null ? null : stacks.FirstOrDefault(s => s[0].Group == _openStack);
        if (open == null) _openStack = null;
        var count = _shelf.Items.Count;
        var pocket = _dragOver || _magnet;
        DropPocket.Visibility = pocket ? Visibility.Visible : Visibility.Collapsed;
        PocketDash.Brush = _dragOver ? new SolidColorBrush(AccentBrush.Color) : Dim;
        PocketText.Text = _dragOver ? "Відпустіть — на полицю" : "Сюди — на полицю";
        ShelfPanel.BorderBrush = ShelfBorder;
        ShelfPanel.Background = ShelfBg;
        ShelfHint.Visibility = count == 0 && !pocket ? Visibility.Visible : Visibility.Collapsed;
        ShelfScroll.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfClearBtn.Visibility = _shelf.Items.Any(i => !i.Pinned) && open == null ? Visibility.Visible : Visibility.Collapsed;
        ShelfItems.Children.Clear();
        if (open != null)
        {
            ShelfItems.Children.Add(BackTile());
            foreach (var item in open) ShelfItems.Children.Add(Tile([item], insideStack: true));
        }
        else foreach (var s in stacks) ShelfItems.Children.Add(Tile(s, insideStack: false));
        RefreshShelfTitle();
        ApplyLayout();
    }

    void RefreshShelfTitle()
    {
        var missing = _shelf.Items.Count(i => !i.Exists);
        int? open = _openStack == null ? null : _shelf.Items.Count(i => i.Group == _openStack);
        ShelfTitle.Text = _shelfStatus ?? (open is { } n ? $"Стос · {n}"
            : _shelf.Items.Count == 0 ? "Полиця"
            : $"Полиця · {_shelf.Items.Count}" + (missing > 0 ? $" · зникло {missing}" : ""));
    }

    void ShelfSay(string text)
    {
        _shelfStatus = text;
        RefreshShelfTitle();
        _shelfStatusTimer.Stop();
        _shelfStatusTimer.Start();
    }

    static TextBlock Glyph(string g, double size, Brush fg) => new()
    {
        Text = g, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = size, Foreground = fg,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    FrameworkElement BackTile()
    {
        var t = TileFrame(new StackPanel
        {
            Children = { new Grid { Width = 44, Height = 44, Children = { Glyph("\uE72B", 18, Dim) } }, TileName("Назад") },
        }, "Повернутися до полиці");
        t.MouseLeftButtonDown += (_, e) => { e.Handled = true; _openStack = null; RefreshShelf(); };
        return t;
    }

    static TextBlock TileName(string text) => new()
    {
        Text = text, FontSize = 11, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
        TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
    };

    static Border TileFrame(UIElement child, object tip) => new()
    {
        Child = child, Width = 72, Padding = new Thickness(4, 6, 4, 4), Margin = new Thickness(2, 0, 2, 0),
        CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip,
    };

    /// <summary>Плитка файлу або стосу. Стос — «віяло» з двох карток під верхньою мініатюрою і лічильник.</summary>
    FrameworkElement Tile(List<ShelfItem> items, bool insideStack)
    {
        var first = items[0];
        var stack = items.Count > 1;
        var existing = items.Where(i => i.Exists).Select(i => i.Path).ToArray();
        var allMissing = existing.Length == 0;

        var pic = new Grid { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Center };
        if (stack)
        {
            pic.Children.Add(new Border { Background = CardBack2, CornerRadius = new CornerRadius(8), Margin = new Thickness(6, 0, 0, 6),
                RenderTransform = new RotateTransform(10, 22, 22) });
            pic.Children.Add(new Border { Background = CardBack, CornerRadius = new CornerRadius(8), Margin = new Thickness(3, 2, 3, 4),
                RenderTransform = new RotateTransform(-6, 22, 22) });
        }
        pic.Children.Add(Glyph(first.IsFolder ? "\uE8B7" : "\uE8A5", 24, Dim));
        var img = new Image { Stretch = Stretch.Uniform, Margin = stack ? new Thickness(5) : default };
        pic.Children.Add(img);
        if (first.Exists) _ = LoadThumb(img, first.Path);

        var root = new Grid();
        root.Children.Add(new StackPanel { Children = { pic, TileName(stack ? $"{items.Count} файли" : first.Name) } });
        if (stack)
            root.Children.Add(new Border
            {
                Background = new SolidColorBrush(AccentBrush.Color), CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 0, 5, 1),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, 4, 0),
                Child = new TextBlock { Text = items.Count.ToString(), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black },
            });
        else if (first.Pinned)
            root.Children.Add(new TextBlock
            {
                Text = "\uE718", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 10, Foreground = new SolidColorBrush(AccentBrush.Color),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            });

        // Швидкі дії при наведенні: закріпити і прибрати — без правого кліку
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-2, -4, 0, 0), Visibility = Visibility.Collapsed,
        };
        actions.Children.Add(MiniButton(items.All(i => i.Pinned) ? "\uE77A" : "\uE718", items.All(i => i.Pinned) ? "Відкріпити" : "Закріпити",
            () => _shelf.TogglePin(items)));
        actions.Children.Add(MiniButton("\uE711", stack ? "Прибрати стос з полиці" : "Прибрати з полиці", () => _shelf.Remove(items)));
        if (!insideStack || !stack) root.Children.Add(actions);

        var tip = allMissing ? $"Оригінал не знайдено:\n{first.Path}"
            : stack ? $"Стос з {items.Count} файлів · клацніть, щоб розгорнути · тягніть, щоб перенести всі"
            : $"{first.Path}\nПосилання на оригінал · двічі клацніть, щоб відкрити";
        var tile = TileFrame(root, tip);
        tile.Opacity = allMissing ? 0.4 : 1;
        tile.ContextMenu = TileMenu(items);
        tile.MouseEnter += (_, _) => { tile.Background = TileHover; actions.Visibility = Visibility.Visible; };
        tile.MouseLeave += (_, _) => { tile.Background = Brushes.Transparent; actions.Visibility = Visibility.Collapsed; };
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // інакше вікно почне рухатися
            if (e.ClickCount == 2 && !stack) { _tileDown = null; Open(first); return; }
            _tileDown = e.GetPosition(this);
        };
        tile.MouseMove += (_, e) => DragOutIfMoved(tile, e, existing, allMissing);
        tile.MouseLeftButtonUp += (_, _) =>
        {
            // Клік без перетягування по стосу розгортає його
            if (_tileDown != null && stack) { _openStack = first.Group; RefreshShelf(); }
            _tileDown = null;
        };
        return tile;
    }

    static FrameworkElement MiniButton(string glyph, string tip, Action action)
    {
        var b = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = MiniBtn, Margin = new Thickness(0, 0, 2, 0),
            Child = Glyph(glyph, 9, Brushes.White), ToolTip = tip, Cursor = Cursors.Hand,
        };
        b.MouseLeftButtonDown += (_, e) => e.Handled = true; // не починати перетягування плитки
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; action(); };
        return b;
    }

    static async Task LoadThumb(Image img, string path) => img.Source = await ShelfThumbs.GetAsync(path, 96);

    ContextMenu TileMenu(List<ShelfItem> items)
    {
        var first = items[0];
        var stack = items.Count > 1;
        var menu = new ContextMenu();
        void Add(string header, string icon, Action action)
        {
            var mi = new MenuItem { Header = header, Tag = icon };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        if (stack) Add("Розгорнути стос", "\uE8A9", () => { _openStack = first.Group; RefreshShelf(); });
        else Add("Відкрити", "\uE8E5", () => Open(first));
        Add("Показати в папці", "\uE838", () => Reveal(first));
        Add(stack ? "Копіювати всі" : "Копіювати", "\uE8C8", () => CopyToClipboard(items));
        if (!stack) Add("Копіювати шлях", "\uE71B", () => { if (TrySetClipboard(() => Clipboard.SetText(first.Path))) ShelfSay("Шлях скопійовано"); });
        Add(items.All(i => i.Pinned) ? "Відкріпити" : "Закріпити", "\uE718", () => _shelf.TogglePin(items));
        if (stack) Add("Розібрати стос", "\uE8C6", () => _shelf.Ungroup(items));
        menu.Items.Add(new Separator());
        Add(stack ? "Прибрати стос з полиці" : "Прибрати з полиці", "\uE711", () => _shelf.Remove(items));
        TrackMenu(menu);
        return menu;
    }

    /// <summary>Поки меню відкрите, островок не згортається (меню — окреме спливне вікно, курсор «виходить» з островка).</summary>
    void TrackMenu(ContextMenu menu)
    {
        menu.Opened += (_, _) => { _menuOpen = true; _collapseTimer.Stop(); };
        menu.Closed += (_, _) => { _menuOpen = false; if (_island && !CursorOverCard()) _collapseTimer.Start(); };
    }

    bool CheckExists(ShelfItem item)
    {
        if (item.Exists) return true;
        ShelfSay("Оригінал не знайдено");
        RefreshShelf();
        return false;
    }

    void Open(ShelfItem item)
    {
        if (!CheckExists(item)) return;
        try { Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true }); }
        catch (Exception) { ShelfSay("Не вдалося відкрити"); } // немає програми для цього типу файлу
    }

    void Reveal(ShelfItem item)
    {
        if (!CheckExists(item)) return;
        Process.Start("explorer.exe", $"/select,\"{item.Path}\"");
    }

    void CopyToClipboard(List<ShelfItem> items)
    {
        var paths = new StringCollection();
        foreach (var i in items.Where(i => i.Exists)) paths.Add(i.Path);
        if (paths.Count == 0) { ShelfSay("Оригінал не знайдено"); RefreshShelf(); return; }
        if (TrySetClipboard(() => Clipboard.SetFileDropList(paths)))
            ShelfSay("Скопійовано — вставте через Ctrl+V");
    }

    bool TrySetClipboard(Action set)
    {
        try { set(); return true; }
        catch (COMException) { ShelfSay("Буфер обміну зайнятий, спробуйте ще"); return false; }
    }

    void ShelfClear_Click(object sender, RoutedEventArgs e)
    {
        var removed = _shelf.Clear();
        ShelfSay(removed > 0 ? $"Прибрано {removed} · файли на диску не змінено" : "Закріплені лишаються");
    }

    static Brush Frozen(string hex)
    {
        var b = (Brush)new BrushConverter().ConvertFrom(hex)!;
        b.Freeze();
        return b;
    }
}
