using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Musisland;

/// <summary>ORBIT File Shelf в островку: перетягнути файли сюди (посилання), звідси — копія куди завгодно.</summary>
public partial class MainWindow
{
    readonly Shelf _shelf = Settings.Current.ShelfRemember ? Shelf.Load(Shelf.FilePath) : new();
    readonly DispatcherTimer _shelfStatusTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    bool _dragOver, _draggingOut, _initDone, _menuOpen;
    Point? _tileDown;
    string? _shelfStatus;
    static readonly Brush ShelfBorder = Frozen("#26FFFFFF"), ShelfBg = Frozen("#14FFFFFF"), ShelfDropBg = Frozen("#29FFFFFF"),
        TileHover = Frozen("#1FFFFFFF"), Dim = Frozen("#B3FFFFFF");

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
        // Заголовок полиці тягне всі наявні файли разом
        ShelfTitle.MouseLeftButtonDown += (_, e) => { _tileDown = e.GetPosition(this); e.Handled = true; };
        ShelfTitle.MouseMove += (_, e) => DragOutIfMoved(ShelfTitle, e, _shelf.ExistingPaths(), null);
        ShelfTitle.MouseLeftButtonUp += (_, _) => _tileDown = null;
        // Колесо над полицею гортає її, а не міняє гучність плеєра
        ShelfScroll.PreviewMouseWheel += (_, e) =>
        {
            if (ShelfScroll.ScrollableWidth <= 0) return;
            ShelfScroll.ScrollToHorizontalOffset(ShelfScroll.HorizontalOffset - e.Delta / 2.0);
            e.Handled = true;
        };
        RefreshShelf();
    }

    /// <summary>Плеєр видно, лише поки є медіасесія; без неї островок — це полиця.</summary>
    void UpdateMediaPart()
    {
        var media = _session != null;
        MediaPart.Visibility = media ? Visibility.Visible : Visibility.Collapsed;
        if (!media) PillCoverBrush.ImageSource = null;
        RefreshShelf();
    }

    // ---------- Перетягування на полицю ----------

    void Shelf_DragEnter(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!Settings.Current.Shelf || _draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; return; }
        _dragOver = true;
        _collapseTimer.Stop();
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
        ShelfSay(added > 0 ? $"Додано: {added}" : "Це вже на полиці");
        EndDragOver();
    }

    void EndDragOver()
    {
        _dragOver = false;
        RefreshShelf();
        if (_island && !CursorOverCard()) _collapseTimer.Start();
    }

    bool CursorOverCard()
    {
        var p = System.Windows.Forms.Cursor.Position; // під час OLE-перетягування WPF не оновлює Mouse
        return _mask.Rect.Contains(Card.PointFromScreen(new Point(p.X, p.Y)));
    }

    // ---------- Перетягування з полиці назовні ----------

    void DragOutIfMoved(FrameworkElement source, MouseEventArgs e, string[] paths, ShelfItem? item)
    {
        if (_tileDown is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - start;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _tileDown = null;
        if (paths.Length == 0) { ShelfSay(item != null ? "Оригінал зник — нічого переносити" : "Немає файлів"); RefreshShelf(); return; }
        _draggingOut = true;
        try
        {
            // Тільки Copy/Link: Провідник не зможе «перемістити» оригінал з його папки
            DragDrop.DoDragDrop(source, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy | DragDropEffects.Link);
        }
        finally { _draggingOut = false; }
    }

    // ---------- Вигляд ----------

    void RefreshShelf()
    {
        var on = Settings.Current.Shelf;
        var count = _shelf.Items.Count;
        ShelfPanel.Visibility = on && (count > 0 || _dragOver || _session == null) ? Visibility.Visible : Visibility.Collapsed;
        ShelfPanel.BorderBrush = _dragOver ? new SolidColorBrush(AccentBrush.Color) : ShelfBorder;
        ShelfPanel.Background = _dragOver ? ShelfDropBg : ShelfBg;
        ShelfHint.Text = _dragOver ? "Відпустіть, щоб додати на полицю" : "Перетягніть файли сюди";
        ShelfHint.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfScroll.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfClearBtn.Visibility = _shelf.Items.Any(i => !i.Pinned) ? Visibility.Visible : Visibility.Collapsed;
        ShelfItems.Children.Clear();
        foreach (var item in _shelf.Items) ShelfItems.Children.Add(Tile(item));
        RefreshShelfTitle();
        if (_session == null) SetPillText(count > 0 ? $"Полиця · {count}" : "Полиця", lyric: false);
    }

    void RefreshShelfTitle()
    {
        var missing = _shelf.Items.Count(i => !i.Exists);
        ShelfTitle.Text = _shelfStatus ?? (_shelf.Items.Count == 0 ? "Полиця"
            : $"Полиця · {_shelf.Items.Count}" + (missing > 0 ? $" · зникло {missing}" : ""));
    }

    void ShelfSay(string text)
    {
        _shelfStatus = text;
        RefreshShelfTitle();
        _shelfStatusTimer.Stop();
        _shelfStatusTimer.Start();
    }

    FrameworkElement Tile(ShelfItem item)
    {
        var exists = item.Exists;
        var glyph = new TextBlock
        {
            Text = item.IsFolder ? "\uE8B7" : "\uE8A5", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 26,
            Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var img = new Image { Width = 44, Height = 44, Stretch = Stretch.Uniform };
        var pic = new Grid { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Center };
        pic.Children.Add(glyph);
        pic.Children.Add(img);
        var name = new TextBlock
        {
            Text = item.Name, FontSize = 11, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
        };
        var stack = new StackPanel();
        stack.Children.Add(pic);
        stack.Children.Add(name);
        var root = new Grid();
        root.Children.Add(stack);
        if (item.Pinned)
            root.Children.Add(new TextBlock
            {
                Text = "\uE718", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 10, Foreground = new SolidColorBrush(AccentBrush.Color),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            });
        var tile = new Border
        {
            Child = root, Width = 72, Padding = new Thickness(4, 6, 4, 4), Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, Opacity = exists ? 1 : 0.4,
            ToolTip = exists ? $"{item.Path}\nПосилання на оригінал · двічі клацніть, щоб відкрити" : $"Оригінал не знайдено:\n{item.Path}",
            ContextMenu = TileMenu(item),
        };
        tile.MouseEnter += (_, _) => tile.Background = TileHover;
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // інакше вікно почне рухатися
            if (e.ClickCount == 2) { _tileDown = null; Open(item); return; }
            _tileDown = e.GetPosition(this);
        };
        tile.MouseMove += (_, e) => DragOutIfMoved(tile, e, item.Exists ? [item.Path] : [], item);
        tile.MouseLeftButtonUp += (_, _) => _tileDown = null;
        if (exists) _ = LoadThumb(img, item.Path);
        return tile;
    }

    static async Task LoadThumb(Image img, string path) => img.Source = await ShelfThumbs.GetAsync(path, 96);

    ContextMenu TileMenu(ShelfItem item)
    {
        var menu = new ContextMenu();
        void Add(string header, string icon, Action action)
        {
            var mi = new MenuItem { Header = header, Tag = icon };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        Add("Відкрити", "\uE8E5", () => Open(item));
        Add("Показати в папці", "\uE838", () => Reveal(item));
        Add("Копіювати", "\uE8C8", () => CopyToClipboard(item));
        Add("Копіювати шлях", "\uE71B", () => { if (TrySetClipboard(() => Clipboard.SetText(item.Path))) ShelfSay("Шлях скопійовано"); });
        Add(item.Pinned ? "Відкріпити" : "Закріпити", "\uE718", () => _shelf.TogglePin(item));
        menu.Items.Add(new Separator());
        Add("Прибрати з полиці", "\uE711", () => _shelf.Remove(item));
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

    void CopyToClipboard(ShelfItem item)
    {
        if (!CheckExists(item)) return;
        if (TrySetClipboard(() => Clipboard.SetFileDropList(new StringCollection { item.Path })))
            ShelfSay("Скопійовано — вставте через Ctrl+V");
    }

    bool TrySetClipboard(Action set)
    {
        try { set(); return true; }
        catch (System.Runtime.InteropServices.COMException) { ShelfSay("Буфер обміну зайнятий, спробуйте ще"); return false; }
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
