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
    bool _dragOver, _draggingOut, _initDone, _menuOpen, _magnet;
    IslandTab _tab, _shownTab;
    int _hoverPocket = -1, _releasedTicks;
    bool? _pressBeganOutside;
    System.Drawing.Point _pressAt;
    Point? _tileDown;
    string? _shelfStatus, _openStack;
    const double MagnetRadius = 120; // на якій відстані від капсули островок починає розкриватися
    static readonly Brush ShelfBorder = Frozen("#26FFFFFF"), ShelfBg = Frozen("#14FFFFFF"), TileHover = Frozen("#1FFFFFFF"),
        Dim = Frozen("#B3FFFFFF"), TabOffText = Frozen("#99FFFFFF"), CardBack = Frozen("#3A3A3C"),
        CardBack2 = Frozen("#2C2C2E"), MiniBtn = Frozen("#CC2C2C2E");

    /// <summary>Без музики островок лишається видимим як полиця — інакше файл нікуди перетягнути.</summary>
    bool WantVisible => _session != null || Settings.Current.ShelfOn || Settings.Current.AirBridgeOn || Settings.Current.WidgetsOn || Settings.Current.TimerEnd != null;

    void InitShelf()
    {
        Card.AllowDrop = true;
        Card.DragEnter += Shelf_DragEnter;
        Card.DragOver += Shelf_DragOver;
        Card.DragLeave += Shelf_DragLeave;
        Card.Drop += Shelf_Drop;
        _shelf.Changed += () => { if (Settings.Current.ShelfRemember) _shelf.Save(Shelf.FilePath); RefreshShelf(); };
        _shelfStatusTimer.Tick += (_, _) =>
        {
            _shelfStatusTimer.Stop();
            _shelfStatus = null;
            RefreshShelfTitle();
            if (_clipStatus != null) { _clipStatus = null; RefreshClipStatus(); }
        };
        _magnetTimer.Tick += (_, _) => MagnetTick();
        DropProbe.DragEnter += Probe_Drag;
        DropProbe.DragOver += Probe_Drag;
        _magnetTimer.Start();
        TabMedia.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowTab(IslandTab.Media); };
        TabShelf.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowTab(IslandTab.Shelf); };
        // Заголовок полиці тягне всі наявні файли разом
        ShelfTitle.MouseLeftButtonDown += (_, e) => { _tileDown = e.GetPosition(this); e.Handled = true; };
        ShelfTitle.MouseMove += (_, e) => DragOutIfMoved(ShelfTitle, e, _openStack == null ? _shelf.ExistingPaths()
            : OpenStackItems().Where(i => i.Exists && (_picked.Count == 0 || _picked.Contains(i))).Select(i => i.Path).ToArray(), false);
        ShelfTitle.MouseLeftButtonUp += (_, _) => _tileDown = null;
        // Колесо над полицею гортає її, а не міняє гучність плеєра
        ShelfScroll.PreviewMouseWheel += (_, e) =>
        {
            if (ShelfScroll.ScrollableWidth <= 0) return;
            Glide(ShelfScroll, -e.Delta / 2.0);
            e.Handled = true;
        };
        InitTabs();
        InitStack();
        _tab = _session == null ? IslandTab.Shelf : IslandTab.Media;
        RefreshShelf();
    }

    /// <summary>Медіасесія з'явилася або зникла.</summary>
    void UpdateMediaPart()
    {
        if (_session == null) PillCoverBrush.ImageSource = null;
        RefreshShelf();
    }

    /// <summary>Що видно в розгорнутому островку: вкладки, плеєр, полиця чи пристрої.</summary>
    void ApplyLayout()
    {
        var shelfOn = Settings.Current.ShelfOn;
        var media = _session != null;
        var dropping = _dragOver || _magnet;
        var tab = dropping ? IslandTab.Shelf : _incoming != null ? IslandTab.Devices : _timerAlert ? IslandTab.Widgets : _tab;
        // Вкладки, яких зараз немає, підміняємо доступною
        if (tab == IslandTab.Media && !media) tab = shelfOn ? IslandTab.Shelf : IslandTab.Devices;
        if (tab == IslandTab.Shelf && !shelfOn && !dropping) tab = media ? IslandTab.Media : IslandTab.Devices;
        TabBar.Visibility = Visibility.Visible;
        TabMedia.Visibility = media ? Visibility.Visible : Visibility.Collapsed;
        TabShelf.Visibility = shelfOn ? Visibility.Visible : Visibility.Collapsed;
        var hideOff = Settings.Current.HideOffTabs;
        var clipTab = Settings.Current.ClipboardHistory || !hideOff;
        var devTab = Settings.Current.AirBridgeOn || !hideOff || _incoming != null;
        TabClip.Visibility = clipTab ? Visibility.Visible : Visibility.Collapsed;
        TabDevices.Visibility = devTab ? Visibility.Visible : Visibility.Collapsed;
        TabWidgets.Visibility = WidgetsOn ? Visibility.Visible : Visibility.Collapsed;
        if (tab == IslandTab.Widgets && !WidgetsOn) tab = media ? IslandTab.Media : shelfOn ? IslandTab.Shelf : IslandTab.Devices;
        // Вкладка вимкненої функції схована — показуємо першу доступну
        if ((tab == IslandTab.Clip && !clipTab) || (tab == IslandTab.Devices && !devTab))
            tab = media ? IslandTab.Media : shelfOn ? IslandTab.Shelf : clipTab ? IslandTab.Clip : IslandTab.Devices;
        // Набір вкладок міг змінитися (з'явилась музика) — WPF інакше лишає стару ширину панелі вкладок
        ((UIElement)TabMedia.Parent).InvalidateMeasure();
        TabBar.InvalidateMeasure();
        MediaPart.Visibility = tab == IslandTab.Media ? Visibility.Visible : Visibility.Collapsed;
        ShelfPanel.Visibility = tab == IslandTab.Shelf ? Visibility.Visible : Visibility.Collapsed;
        DevicesPanel.Visibility = tab == IslandTab.Devices ? Visibility.Visible : Visibility.Collapsed;
        ClipPanel.Visibility = tab == IslandTab.Clip ? Visibility.Visible : Visibility.Collapsed;
        WidgetsPanel.Visibility = tab == IslandTab.Widgets ? Visibility.Visible : Visibility.Collapsed;
        var count = _shelf.Items.Count;
        PillShelfChip.Visibility = Settings.Current.ShelfChip && shelfOn && media && count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PillShelfCount.Text = count.ToString();
        PillGlyph.Visibility = media ? Visibility.Collapsed : Visibility.Visible;
        PillStateHost.Visibility = media ? Visibility.Visible : Visibility.Collapsed; // пауза/еквалайзер — лише коли є музика
        PillGlyph.Text = ActiveTransfer != null ? "\uE8EA" : shelfOn ? "\uE7B8" : "\uE8EA";
        if (tab != _shownTab)
        {
            var was = _shownTab;
            _shownTab = tab;
            // Зсув — до ShowTabs: його розкладка міняє розмір вікна, і воно одразу малює кадр
            SlideTab(was, tab);
            ShowTabs(tab, animate: _expanded);
            WatchTabs();
        }
        else ShowTabs(tab, animate: false);
        if (!media && (Settings.Current.TimerEnd != null || _timerAlert) && WidgetsOn && Settings.Current.WidgetTimer) ApplyTimerPill(); // таймер важливіший за назву полиці
        else if (!media) SetPillText(ActiveTransfer is { State: TransferState.Running } cur ? $"{(cur.Incoming ? "Отримую" : "Надсилаю")} · {cur.Fraction * 100:0}%"
            : shelfOn ? (count > 0 ? $"Полиця · {count}" : "Полиця") : "AirBridge", lyric: false);
        UpdateNotch();
    }

    // ---------- Розкриття на підльоті (як у полиць, що чекають наближення до краю екрана) ----------

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    void MagnetTick()
    {
        // Перетягування скасували над острівцем або джерело зникло: Drop не прийде, а кишеня «Відпустіть» висіла б далі
        if (!_dragOver || ((GetAsyncKeyState(0x01) | GetAsyncKeyState(0x02)) & 0x8000) != 0) _releasedTicks = 0;
        else if (++_releasedTicks > 12) EndDragOver(); // секунда
        if (!Settings.Current.ShelfMagnet || !CanDrop || !_shown || !_island || _draggingOut) { ShowProbe(false); if (_magnet) EndMagnet(); return; }
        var down = (GetAsyncKeyState(0x01 /* VK_LBUTTON */) & 0x8000) != 0;
        if (!down) { _pressBeganOutside = null; ShowProbe(false); if (_magnet) EndMagnet(); return; }
        // Натиск почався на самому островку — це клік чи рух вікна, а не перетягування файлу
        var p = System.Windows.Forms.Cursor.Position;
        if (_pressBeganOutside == null) { _pressBeganOutside = !CursorOverCard(); _pressAt = p; }
        if (_magnet || _pressBeganOutside != true || _expanded) return;
        // Кнопку тримають і тягнуть поруч — підставляємо зону. Клік чи виділення тексту острівець не відкриє:
        // розкриває його лише DragEnter з файлами.
        var pill = PillRect;
        pill.Inflate(MagnetRadius, MagnetRadius);
        ShowProbe(Math.Abs(p.X - _pressAt.X) + Math.Abs(p.Y - _pressAt.Y) > 12 && pill.Contains(CursorInCard()));
    }

    void ShowProbe(bool on) => DropProbe.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    void Probe_Drag(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None; // сюди не кидають — лише на острівець, що розкривається
        if (_magnet || _draggingOut) return;
        // Тягнуть не файл (посилання, текст) — прибираємо зону до кінця перетягування, щоб не заважати вкладкам браузера
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { _pressBeganOutside = false; ShowProbe(false); return; }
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
        if (!CanDrop || _draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; return; }
        _dragOver = true;
        _collapseTimer.Stop();
        _openStack = null;
        SetExpanded(true);
        RefreshShelf();
        Shelf_DragOver(sender, e);
    }

    /// <summary>Куди можна кинути файл: на полицю або на знайдений пристрій.</summary>
    bool CanDrop => Settings.Current.ShelfOn || (BridgeOn && _bridge.Peers.Count > 0);

    void Shelf_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        HoverPocket(PocketIndexAt(e));
        LeanTo(e.GetPosition(Card));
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
        if (!CanDrop || _draggingOut) return;
        string[] paths;
        try { paths = e.Data.GetData(DataFormats.FileDrop) as string[] ?? []; }
        catch (Exception x) when (x is ExternalException or OutOfMemoryException) { paths = []; } // джерело не віддало файл
        var at = e.GetPosition(Card);
        var peer = PocketIndexAt(e) is var i and >= 0 ? (PocketRow.Children[i] as FrameworkElement)?.Tag as Peer : null;
        // Провідник тримає картинку файлу на екрані, доки ми не відповімо, — тож відповідаємо одразу, а працюємо потім
        Dispatcher.BeginInvoke(() => TakeDrop(paths, at, peer));
    }

    void TakeDrop(string[] paths, Point at, Peer? peer)
    {
        try
        {
            if (paths.Length == 0) return;
            SwallowFile(paths[0], at);
            if (peer != null) { SendTo(peer, paths); return; }
            if (!Settings.Current.ShelfOn) return;
            var added = _shelf.Add(paths);
            _tab = IslandTab.Shelf;
            ShelfSay(added > 1 ? $"Додано стос: {added}" : added == 1 ? "Додано" : "Це вже на полиці");
        }
        finally { EndDragOver(); }
    }

    void EndDragOver()
    {
        _dragOver = false;
        LeanTo(null);
        RefreshShelf();
        if (_island && !CursorOverCard()) _collapseTimer.Start();
    }

    Point CursorInCard()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("MUSISLAND_CURSOR") is { } fake) return Point.Parse(fake); // перевірки без справжньої миші
#endif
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
        var was = ShootShelf();
        var stacks = _shelf.Stacks();
        var open = _openStack == null ? null : stacks.FirstOrDefault(s => s[0].Group == _openStack);
        if (open == null) _openStack = null;
        var count = _shelf.Items.Count;
        var pocket = _dragOver || _magnet;
        BuildPockets(pocket);
        ShelfHint.Visibility = count == 0 && !pocket ? Visibility.Visible : Visibility.Collapsed;
        ShelfScroll.Visibility = count > 0 && !StackAsGrid ? Visibility.Visible : Visibility.Collapsed;
        ShelfClearBtn.Visibility = _shelf.Items.Any(i => !i.Pinned) && open == null ? Visibility.Visible : Visibility.Collapsed;
        ShelfItems.Children.Clear();
        RefreshStack(StackAsGrid ? open : null);
        if (StackAsGrid) { }
        else if (open != null)
        {
            ShelfItems.Children.Add(BackTile());
            foreach (var item in open) ShelfItems.Children.Add(Tile([item], insideStack: true));
        }
        else foreach (var s in stacks) ShelfItems.Children.Add(Tile(s, insideStack: false));
        RefreshShelfTitle();
        ApplyLayout();
        MoveShelf(was);
    }

    // ---------- Кишені: «На полицю» і «На <пристрій>» ----------

    void BuildPockets(bool show)
    {
        PocketRow.Children.Clear();
        _hoverPocket = -1;
        PocketRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        if (Settings.Current.ShelfOn) PocketRow.Children.Add(Pocket("\uE7B8", _dragOver ? "Відпустіть — на полицю" : "Сюди — на полицю", null));
        if (BridgeOn)
            foreach (var p in _bridge.Peers.OrderByDescending(p => p.IsPhone).Take(2))
                PocketRow.Children.Add(Pocket(p.IsPhone ? "\uE8EA" : "\uE7F8", $"На {p.Info.Alias}", p));
        PocketRow.Columns = Math.Max(1, PocketRow.Children.Count);
    }

    static Border Pocket(string glyph, string text, Peer? peer) => new()
    {
        Tag = peer, MinHeight = 64, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Margin = new Thickness(4, 0, 4, 0),
        Background = Frozen("#E6141416"), BorderBrush = Dashed(Dim),
        Child = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                Glyph(glyph, 20, Brushes.White),
                new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(6, 4, 6, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center },
            },
        },
    };

    static Brush Dashed(Brush color)
    {
        var g = new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 5, 5)), new RectangleGeometry(new Rect(5, 5, 5, 5)) } };
        return new DrawingBrush(new GeometryDrawing(color, null, g)) { Viewport = new Rect(0, 0, 10, 10), ViewportUnits = BrushMappingMode.Absolute, TileMode = TileMode.Tile };
    }

    int PocketIndexAt(DragEventArgs e)
    {
        for (var i = 0; i < PocketRow.Children.Count; i++)
            if (PocketRow.Children[i] is FrameworkElement el && el.IsVisible)
            {
                var p = e.GetPosition(el);
                if (p.X >= 0 && p.Y >= 0 && p.X < el.ActualWidth && p.Y < el.ActualHeight) return i;
            }
        return -1;
    }

    void HoverPocket(int index)
    {
        if (index == _hoverPocket) return;
        _hoverPocket = index;
        for (var i = 0; i < PocketRow.Children.Count; i++)
            if (PocketRow.Children[i] is Border b) b.BorderBrush = Dashed(i == index ? new SolidColorBrush(AccentBrush.Color) : Dim);
    }

    void RefreshShelfTitle()
    {
        var missing = _shelf.Items.Count(i => !i.Exists);
        int? open = _openStack == null ? null : _shelf.Items.Count(i => i.Group == _openStack);
        ShelfTitle.Margin = new Thickness(StackAsGrid ? 32 : 0, 0, 0, 0);
        ShelfTitle.Text = _shelfStatus ?? (open is { } n ? _picked.Count > 0 ? $"Вибрано {_picked.Count} з {n}" : $"Стос · {n}"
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
            Children = { new Grid { Width = 52, Height = 52, Children = { Glyph("\uE72B", 18, Dim) } }, TileName("Назад") },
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
        Child = child, Width = 76, Padding = new Thickness(4, 6, 4, 4), Margin = new Thickness(1, 0, 1, 0),
        CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip,
    };

    /// <summary>Плитка файлу або стосу. Стос — «віяло» з двох карток під верхньою мініатюрою і лічильник.</summary>
    FrameworkElement Tile(List<ShelfItem> items, bool insideStack)
    {
        var first = items[0];
        var stack = items.Count > 1;
        var existing = items.Where(i => i.Exists).Select(i => i.Path).ToArray();
        var allMissing = existing.Length == 0;

        var pic = new Grid { Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Center };
        static TransformGroup Card(double angle) => new() { Children = { new RotateTransform(angle, 26, 26), new TranslateTransform() } };
        if (stack)
        {
            pic.Children.Add(new Border { Background = CardBack2, CornerRadius = new CornerRadius(11), Margin = new Thickness(7, 0, 0, 7),
                RenderTransform = Card(10) });
            pic.Children.Add(new Border { Background = CardBack, CornerRadius = new CornerRadius(11), Margin = new Thickness(3, 2, 3, 4),
                RenderTransform = Card(-6) });
        }
        var cards = pic.Children.OfType<Border>().ToArray();
        pic.Children.Add(Glyph(first.IsFolder ? "\uE8B7" : "\uE8A5", 26, Dim));
        // Фото й відео — заповнюють заокруглений квадрат, як у «Фото»; документи й папки — значок цілком
        var photo = IsVisual(first.Path);
        var inset = stack ? new Thickness(6) : new Thickness(photo ? 2 : 4);
        var thumb = new Border { Margin = inset, CornerRadius = new CornerRadius(photo ? 10 : 0) };
        pic.Children.Add(thumb);
        if (first.Exists) _ = LoadThumb(thumb, first.Path, photo);

        var root = new Grid();
        var name = TileName(stack ? WidgetMath.Files(items.Count) : first.Name);
        root.Children.Add(new StackPanel { Children = { pic, name } });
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

        ContextMenu? tileMenu = null;
        // Швидкі дії при наведенні: закріпити і прибрати — без правого кліку
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed,
        };
        var hover = Settings.Current.ShelfHover;
        if (hover == "Focus") actions.Children.Add(MiniButton("\uE712", "Дії", () => { if (tileMenu is { } m) { m.PlacementTarget = actions; m.IsOpen = true; } }));
        else actions.Children.Add(MiniButton(items.All(i => i.Pinned) ? "\uE77A" : "\uE718", items.All(i => i.Pinned) ? "Відкріпити" : "Закріпити",
            () => _shelf.TogglePin(items)));
        if (hover != "Focus") actions.Children.Add(MiniButton("\uE711", stack ? "Прибрати стос з полиці" : "Прибрати з полиці", () => _shelf.Remove(items)));
        FrameworkElement bar = actions;
        if (hover == "Photo")
            bar = new Border { Child = actions, Background = Frozen("#A6000000"), CornerRadius = new CornerRadius(0, 0, 9, 9), Width = 48, Height = 22, Margin = new Thickness(0, 28, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        else if (hover == "Focus") (actions.HorizontalAlignment, actions.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        else (actions.VerticalAlignment, actions.Margin) = (VerticalAlignment.Bottom, new Thickness(2, 0, 0, -2));
        if (hover == "Photo") (actions.Visibility, actions.VerticalAlignment, actions.Margin) = (Visibility.Visible, VerticalAlignment.Center, new Thickness(2, 0, 0, 0));
        bar.Visibility = Visibility.Collapsed;
        root.Children.Add(bar);

        var tip = allMissing ? $"Оригінал не знайдено:\n{first.Path}"
            : stack ? $"Стос · {WidgetMath.Files(items.Count)} · клацніть, щоб вибрати потрібні · тягніть, щоб перенести всі"
            : $"{first.Path}\nПосилання на оригінал · двічі клацніть, щоб відкрити";
        var tile = TileFrame(root, tip);
        tile.Tag = items;
        Touchable(tile, pic, () => 1, hover == "Focus" ? 1.16 : 1.06);
        HoverStyle(tile, pic, name, bar, cards, items);
        tile.Opacity = allMissing ? 0.4 : 1;
        tile.ContextMenu = tileMenu = TileMenu(items);
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // інакше вікно почне рухатися
            if (e.ClickCount == 2 && !stack) { _tileDown = null; if (first.Exists) ZoomOpen(pic); Open(first); return; }
            _tileDown = e.GetPosition(this);
        };
        tile.MouseMove += (_, e) => DragOutIfMoved(tile, e, existing, allMissing);
        tile.MouseLeftButtonUp += (_, _) =>
        {
            // Клік без перетягування по стосу розгортає його
            if (_tileDown != null && stack) OpenStack(first.Group);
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

    static readonly HashSet<string> VisualExt = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".heic", ".webp", ".gif", ".bmp", ".tif", ".tiff", ".mp4", ".mov", ".mkv", ".avi", ".webm" };

    static bool IsVisual(string path) => VisualExt.Contains(System.IO.Path.GetExtension(path));

    static async Task LoadThumb(Border target, string path, bool fill)
    {
        if (await ShelfThumbs.GetAsync(path, 160) is not { } src) return;
        target.Background = new ImageBrush(src) { Stretch = fill ? Stretch.UniformToFill : Stretch.Uniform };
        target.Child = null;
    }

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
        if (stack && _openStack == null) Add("Розгорнути стос", "\uE8A9", () => OpenStack(first.Group));
        else if (!stack) Add("Відкрити", "\uE8E5", () => Open(first));
        Add("Показати в папці", "\uE838", () => Reveal(first));
        Add(stack && _openStack == null ? "Копіювати всі" : "Копіювати", "\uE8C8", () => CopyToClipboard(items));
        if (!stack) Add("Копіювати шлях", "\uE71B", () => { if (TrySetClipboard(() => Clipboard.SetText(first.Path))) ShelfSay("Шлях скопійовано"); });
        if (BridgeOn)
            foreach (var p in _bridge.Peers.OrderByDescending(p => p.IsPhone).Take(3))
                Add($"Надіслати на {p.Info.Alias}", p.IsPhone ? "\uE8EA" : "\uE7F8", () => SendTo(p, items.Where(i => i.Exists).Select(i => i.Path).ToArray()));
        Add(items.All(i => i.Pinned) ? "Відкріпити" : "Закріпити", "\uE718", () => _shelf.TogglePin(items));
        if (stack) Add(_openStack == null ? "Розібрати стос" : "Вийняти зі стосу", "\uE8C6", () => _shelf.Ungroup(items));
        AddQuickActions(menu, items);
        menu.Items.Add(new Separator());
        Add(stack && _openStack == null ? "Прибрати стос з полиці" : "Прибрати з полиці", "\uE711", () => _shelf.Remove(items));
        TrackMenu(menu);
        return menu;
    }

    /// <summary>Поки меню відкрите, островок не згортається (меню — окреме спливне вікно, курсор «виходить» з островка).</summary>
    void TrackMenu(ContextMenu menu)
    {
        menu.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((_, _) =>
        {
            if (!Settings.Current.StayOpen) return;
            var p = CursorInCard();
            _stay.Chose(CardWidth, _fullHeight, p.X, p.Y, Environment.TickCount64);
        }));
        menu.Opened += (_, _) => { _menuOpen = true; _collapseTimer.Stop(); };
        menu.Closed += (_, _) => { _menuOpen = false; if (_island && _incoming == null && !CursorOverCard()) _collapseTimer.Start(); };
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
