using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Musisland;

/// <summary>
/// Окреме вікно буфера обміну: поводиться як Win+V, а виглядає в дусі macOS.
/// Фокус не забирає, тому спливні вікна інших програм (наприклад, розширення браузера) лишаються відкритими.
/// Стрілки, Enter і Esc приходять через KeyHook. Пошуку тут немає навмисно: він потребував би фокуса (пошук є на вкладці «Буфер»).
/// </summary>
sealed class ClipboardWindow : Window
{
    readonly MainWindow _owner;
    readonly StackPanel _list = new();
    readonly ScrollViewer _scroll = new();
    readonly Border _preview = new();
    readonly StackPanel _previewPart = new();
    readonly Dictionary<string, BitmapSource> _pictures = []; // лише поки вікно відкрите
    System.Drawing.Point _mouseAt;
    long _wheelUntil;
    readonly Grid _body = new();
    readonly StackPanel _off = new();
    readonly Canvas _leaving = new() { IsHitTestVisible = false, ClipToBounds = true };
    readonly ListMotion _motion;
    readonly ClipMarks _marks;
    readonly WrapPanel _keys = new() { Margin = new Thickness(14, 8, 14, 10) };
    readonly ContentControl _markBar = new() { Margin = new Thickness(18, 0, 14, 0), Visibility = Visibility.Collapsed };
    List<ClipItem> _items = [];
    int _sel;
    IntPtr _target;
    System.Drawing.Point? _dragFrom; // перетягування: точка курсора відносно кута вікна, у пікселях
    readonly DispatcherTimer _outside = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly List<Border> _rows = [];

    // Тема фіксується при створенні; MainWindow перестворює вікно, коли тема змінилась
    public readonly bool Light = Theme.IsLight;
    readonly Brush White = Theme.Ink(0xFF), Muted = Theme.Ink(0x8C), Faint = Theme.Ink(0x59), Line = Theme.Ink(0x1F),
        Selection = Theme.Pick("#E60A84FF", "#470A84FF"), IconBg = Theme.Ink(0x33), Key = Theme.Ink(0x26);
    const double W = 440, H = 520;

    public ClipboardWindow(MainWindow owner)
    {
        _owner = owner;
        Title = "Буфер обміну";
        Width = W;
        Height = H;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        // Без рамки, але з тінню й заокругленням від Windows; скло малює DWM (Acrylic у Windows 11)
        WindowChrome.SetWindowChrome(this, new WindowChrome { GlassFrameThickness = new Thickness(-1), CaptionHeight = 0, ResizeBorderThickness = default, UseAeroCaptionButtons = false });
        SourceInitialized += (_, _) => { ApplyBackdrop(); Native.MakeNoActivate(new WindowInteropHelper(this).Handle); };
        _motion = new ListMotion(_list, _scroll, _leaving, () => IsVisible && _owner.ClipMoves);
        _marks = new ClipMarks(ShowMarks);
        Content = Build();
        _outside.Tick += (_, _) => HideOnOutsideClick();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _owner.Clips.Changed += OnChanged;
            else
            {
                _owner.Clips.Changed -= OnChanged;
                _outside.Stop();
                _dragFrom = null;
                _pictures.Clear();
            }
            _owner.ClipWindowChanged();
        };
    }

    void OnChanged() => Dispatcher.BeginInvoke(Refresh);

    // ---------- скло ----------

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    UIElement? _tint;

    void ApplyBackdrop()
    {
        var h = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
        int dark = Light ? 0 : 1, round = 2, acrylic = 3;
        DwmSetWindowAttribute(h, 20, ref dark, sizeof(int));   // темна рамка
        DwmSetWindowAttribute(h, 33, ref round, sizeof(int));  // заокруглені кути Windows 11
        // 38 = DWMWA_SYSTEMBACKDROP_TYPE (Windows 11 22H2+). Немає — лишаємо щільний темний фон.
        if (DwmSetWindowAttribute(h, 38, ref acrylic, sizeof(int)) != 0 && _tint is Border b) b.Background = Theme.Pick("#F21C1C1E", "#F2F5F5F7");
    }

    // ---------- розмітка ----------

    UIElement Build()
    {
        var root = new Border { Background = Theme.Pick("#8C101012", "#99F7F7F9") }; // легкий тон поверх скла — для контрасту тексту
        _tint = root;
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Child = grid;

        var top = new StackPanel();
        top.Children.Add(TitleBar());
        top.Children.Add(new Border { Height = 1, Background = Line });
        grid.Children.Add(top);

        // Список + запрошення увімкнути
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        _scroll.Content = _list;
        _scroll.PreviewMouseWheel += (_, _) => _wheelUntil = Environment.TickCount64 + 400;
        _scroll.Padding = new Thickness(8, 6, 8, 6);
        _body.Children.Add(_scroll);
        _off.HorizontalAlignment = HorizontalAlignment.Center;
        _off.VerticalAlignment = VerticalAlignment.Center;
        _body.Children.Add(_off);
        _body.Children.Add(_leaving);
        Grid.SetRow(_body, 1);
        grid.Children.Add(_body);

        // Перегляд вибраного + підказки клавіш
        var bottom = new StackPanel();
        _previewPart.Children.Add(new Border { Height = 1, Background = Line });
        _preview.Padding = new Thickness(18, 10, 18, 8);
        _preview.Height = 132; // стала: інакше список стрибав би під мишкою від запису до запису
        _previewPart.Children.Add(_preview);
        bottom.Children.Add(_previewPart);
        bottom.Children.Add(new Border { Height = 1, Background = Line });
        bottom.Children.Add(new Grid { Children = { _keys, _markBar } });
        Grid.SetRow(bottom, 2);
        grid.Children.Add(bottom);
        return root;
    }

    void ShowKeys()
    {
        _keys.Children.Clear();
        (string, string)[] keys = [("↵", "вставити"), ("Ctrl ↵", "копія"), .. Settings.Current.ClipMulti ? [("Пробіл", "вибрати")] : Array.Empty<(string, string)>(), ("Ctrl P", "закріпити"), ("Shift Del", "видалити")];
        foreach (var (k, what) in keys)
        {
            _keys.Children.Add(new Border { Background = Key, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(0, 0, 4, 0),
                Child = new TextBlock { Text = k, Foreground = White, FontSize = 10.5 } });
            _keys.Children.Add(new TextBlock { Text = what, Foreground = Muted, FontSize = 10.5, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
        }
    }

    /// <summary>Поки щось позначено, замість підказок клавіш — «Вибрано N» і кнопки.</summary>
    void ShowMarks()
    {
        var on = _marks.Items.Count > 0;
        _keys.Visibility = on ? Visibility.Hidden : Visibility.Visible; // Hidden: висота вікна не стрибає
        _markBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _markBar.Content = on ? _marks.Bar(White, IconBg, () => Paste(paste: true)) : null;
    }

    /// <summary>Смужка вгорі: за неї вікно перетягують; праворуч — закрити.</summary>
    Grid TitleBar()
    {
        var bar = new Grid { Height = 32, Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        bar.Children.Add(new Border { Width = 40, Height = 4, CornerRadius = new CornerRadius(2), Background = IconBg, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
        var close = new Border { Width = 34, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.Hand, ToolTip = "Закрити (Esc)",
            Child = new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 10, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        close.MouseLeftButtonDown += (_, e) => e.Handled = true;
        close.MouseLeftButtonUp += (_, e) => { e.Handled = true; Hide(); };
        bar.Children.Add(close);
        // Рухаємо самі, а не DragMove: системне перетягування активувало б вікно
        bar.MouseLeftButtonDown += (_, _) =>
        {
            GetWindowRect(new WindowInteropHelper(this).Handle, out var r);
            var c = System.Windows.Forms.Cursor.Position;
            _dragFrom = new System.Drawing.Point(c.X - r.Left, c.Y - r.Top);
            bar.CaptureMouse();
        };
        bar.MouseMove += (_, _) =>
        {
            if (_dragFrom is not { } d) return;
            var c = System.Windows.Forms.Cursor.Position;
            MoveToPixels(c.X - d.X, c.Y - d.Y);
        };
        bar.MouseLeftButtonUp += (_, _) => bar.ReleaseMouseCapture();
        bar.LostMouseCapture += (_, _) => _dragFrom = null;
        return bar;
    }

    void MoveToPixels(int x, int y) =>
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE

    /// <summary>Клік деінде або перехід в іншу програму закриває вікно, як у Win+V. Фокуса ми не маємо, тому Deactivated про це не скаже.</summary>
    void HideOnOutsideClick()
    {
        if (GetForegroundWindow() != _target) { Hide(); return; } // інакше Enter вставив би запис не туди
        var pressed = false;
        foreach (var vk in new[] { 0x01, 0x02, 0x04 }) pressed |= GetAsyncKeyState(vk) != 0; // молодший біт — «натискали відтоді, як питали»
        if (!pressed || _dragFrom != null) return;
        GetWindowRect(new WindowInteropHelper(this).Handle, out var r);
        var c = System.Windows.Forms.Cursor.Position;
        if (c.X < r.Left || c.X >= r.Right || c.Y < r.Top || c.Y >= r.Bottom) Hide();
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // ---------- показ біля курсора ----------

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);

    public void ShowNearCaret(IntPtr target)
    {
        _target = target;
        _sel = 0;
        _mouseAt = System.Windows.Forms.Cursor.Position;
        _marks.Clear();
        ShowKeys();
        _previewPart.Visibility = Settings.Current.ClipPreview ? Visibility.Visible : Visibility.Collapsed;
        // Де текстовий курсор програми; якщо програма його не показує — біля миші
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        System.Drawing.Point anchor;
        var thread = GetWindowThreadProcessId(target, out _);
        if (target != IntPtr.Zero && GetGUIThreadInfo(thread, ref info) && info.hwndCaret != IntPtr.Zero)
        {
            var p = new POINT { X = info.rcCaret.Left, Y = info.rcCaret.Bottom };
            ClientToScreen(info.hwndCaret, ref p);
            anchor = new System.Drawing.Point(p.X, p.Y + 6);
        }
        else anchor = System.Windows.Forms.Cursor.Position;

        new WindowInteropHelper(this).EnsureHandle();
        // У пікселях і з масштабом того монітора, де курсор: DIP між моніторами не збігаються
        var screen = System.Windows.Forms.Screen.FromPoint(anchor);
        var wa = screen.WorkingArea;
        var k = MainWindow.MonitorScale(screen);
        int Px(double dip) => (int)Math.Round(dip * k);
        var y = anchor.Y + Px(H) > wa.Bottom - Px(8) ? anchor.Y - Px(H + 30) : anchor.Y; // не влазить знизу — над курсором
        Refresh();
        MoveToPixels(Math.Clamp(anchor.X - Px(24), wa.Left + Px(8), Math.Max(wa.Left + Px(8), wa.Right - Px(W + 8))),
            Math.Clamp(y, wa.Top + Px(8), Math.Max(wa.Top + Px(8), wa.Bottom - Px(H + 8))));
        Show();
        _motion.Cascade();
        _scroll.ScrollToTop();
        foreach (var vk in new[] { 0x01, 0x02, 0x04 }) GetAsyncKeyState(vk); // забути кліки, зроблені до показу
        _outside.Start();
    }

    // ---------- вміст ----------

    void Refresh()
    {
        var on = Settings.Current.ClipboardHistory;
        _scroll.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _off.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (!on) { BuildInvite(); _preview.Child = null; return; }

        _items = _owner.Clips.Items.Take(80).OrderByDescending(i => i.Pinned).ToList();
        _sel = Math.Clamp(_sel, 0, Math.Max(0, _items.Count - 1));
        _motion.Shoot();
        _list.Children.Clear();
        _rows.Clear();
        _marks.Rebuild(_items);
        ShowMarks();
        string? section = null;
        for (var i = 0; i < _items.Count; i++)
        {
            var it = _items[i];
            var s = it.Pinned ? "Закріплені" : it.When.Date == DateTime.Today ? "Сьогодні" : it.When.Date == DateTime.Today.AddDays(-1) ? "Учора" : "Раніше";
            if (s != section)
            {
                section = s;
                _list.Children.Add(new TextBlock { Text = s, Tag = s, Foreground = Muted, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, i == 0 ? 2 : 10, 0, 4) });
            }
            var row = Row(it, i);
            _rows.Add(row);
            _list.Children.Add(row);
        }
        if (_items.Count == 0)
            _list.Children.Add(new TextBlock
            {
                Text = "Скопіюйте щось — і воно з'явиться тут",
                Foreground = Muted, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 0),
            });
        Select(_sel);
        _motion.Play();
    }

    void BuildInvite()
    {
        if (_off.Children.Count > 0) return;
        _off.Children.Add(new TextBlock { Text = "\uE77F", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 30, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center });
        _off.Children.Add(new TextBlock { Text = "Історія буфера вимкнена", Foreground = White, FontSize = 15, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 4) });
        _off.Children.Add(new TextBlock { Text = "Зашифрована, лише на цьому ПК. Паролі з менеджерів паролів не записуються.", Foreground = Muted, FontSize = 12,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 300, Margin = new Thickness(0, 0, 0, 14) });
        var btn = new Border { Background = Selection, CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 6, 16, 7), HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = Cursors.Hand, Child = new TextBlock { Text = "Увімкнути", Foreground = White, FontSize = 13, FontWeight = FontWeights.SemiBold } };
        btn.MouseLeftButtonUp += (_, _) => { _owner.EnableClipHistoryFromWindow(); Refresh(); };
        _off.Children.Add(btn);
    }

    Border Row(ClipItem item, int index)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(7), Background = IconBg, HorizontalAlignment = HorizontalAlignment.Left };
        if (item.Kind == ClipKind.Image && _owner.ClipThumbFor(item) is { } src) icon.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
        else icon.Child = new TextBlock
        {
            Text = item.Kind switch { ClipKind.Link => "\uE71B", ClipKind.Files => "\uE8B7", ClipKind.Image => "\uE8B9", _ => "\uE8C8" },
            FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 13, Foreground = White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        grid.Children.Add(icon);

        var text = new TextBlock { Text = item.Preview, Foreground = White, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var meta = new TextBlock { Text = (item.Pinned ? "\uE718  " : "") + Ago(item.When), Foreground = Muted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 4, 0), FontFamily = new FontFamily("Segoe UI Variable Text, Segoe Fluent Icons") };
        Grid.SetColumn(meta, 2);
        grid.Children.Add(meta);

        var row = new Border { Child = grid, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand };
        row.Tag = item;
        _motion.Press(row);
        _marks.Attach(grid, row, item);
        // Виділення йде за мишкою. Стрілки прокручують список під нерухомим курсором, а вікно може відкритися просто під ним —
        // тож зважаємо лише на справжній рух або коліщатко
        row.MouseMove += (_, _) =>
        {
            var at = System.Windows.Forms.Cursor.Position;
            if (at == _mouseAt && Environment.TickCount64 > _wheelUntil) return;
            _mouseAt = at;
            if (_sel != index) Select(index, scroll: false);
        };
        row.MouseLeftButtonDown += (_, e) => { e.Handled = true; Select(index); };
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!_marks.Click(item, _items)) Paste(paste: true); };
        return row;
    }

    void Select(int index, bool scroll = true)
    {
        if (_rows.Count == 0) { _preview.Child = Hint("Тут з'явиться перегляд вибраного"); return; }
        _sel = Math.Clamp(index, 0, _rows.Count - 1);
        for (var i = 0; i < _rows.Count; i++) _rows[i].Background = i == _sel ? Selection : Brushes.Transparent;
        if (scroll) _rows[_sel].BringIntoView();
        if (Settings.Current.ClipPreview) _preview.Child = Preview(_items[_sel]);
    }

    TextBlock Hint(string t) => new() { Text = t, Foreground = Faint, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

    UIElement Preview(ClipItem item)
    {
        var stack = new StackPanel();
        switch (item.Kind)
        {
            case ClipKind.Image when item.Blob is { } blob:
                // Одразу мініатюра, чітка картинка — щойно прочитається у фоні
                var image = new Image { Height = 90, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Source = _pictures.GetValueOrDefault(blob) ?? _owner.ClipThumbFor(item) };
                stack.Children.Add(image);
                if (!_pictures.ContainsKey(blob)) Sharpen(image, item, blob);
                break;
            case ClipKind.Files:
                foreach (var f in (item.Files ?? []).Take(4))
                    stack.Children.Add(new TextBlock { Text = f, Foreground = File.Exists(f) || Directory.Exists(f) ? White : Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                break;
            default:
                stack.Children.Add(new TextBlock { Text = item.Text is { Length: > 600 } big ? big[..600] : item.Text ?? "", Foreground = item.Kind == ClipKind.Link ? Theme.Pick("#64D2FF", "#0066CC") : White, FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap, MaxHeight = 70, TextTrimming = TextTrimming.CharacterEllipsis });
                break;
        }
        var info = item.Kind switch
        {
            ClipKind.Image => $"{item.Width}×{item.Height}",
            ClipKind.Files => $"{item.Files?.Count ?? 0} файл(ів)",
            _ => $"{item.Text?.Length ?? 0} символів",
        };
        stack.Children.Add(new TextBlock { Text = $"{info} · {item.When:dd.MM HH:mm}" + (item.Source != null ? $" · {item.Source}" : ""), Foreground = Muted, FontSize = 10.5, Margin = new Thickness(0, 6, 0, 0) });
        return stack;
    }

    async void Sharpen(Image image, ClipItem item, string blob)
    {
        await Task.Delay(60); // мишка пролітає повз — не читаємо зайвого
        if (_items.ElementAtOrDefault(_sel) != item || !IsVisible) return;
        if (await _owner.ClipPicture(item) is not { } sharp) return;
        image.Source = sharp;
        if (IsVisible) _pictures[blob] = sharp;
    }

    // ---------- клавіатура ----------

    public void Command(HookKey key)
    {
        if (!IsVisible) return;
        var item = _items.Count > 0 && Settings.Current.ClipboardHistory ? _items[_sel] : null;
        switch (key)
        {
            case HookKey.Close when _marks.Items.Count > 0: _marks.Clear(); break; // перший Esc знімає вибір, другий закриває
            case HookKey.Close or HookKey.Typing: Hide(); break;
            case HookKey.Mark when item != null: _marks.Toggle(item); break;
            case HookKey.Mark: Hide(); break;
            case HookKey.Down: Select(_sel + 1); break;
            case HookKey.Up: Select(_sel - 1); break;
            case HookKey.Paste: Paste(paste: true); break;
            case HookKey.CopyOnly: Paste(paste: false); break;
            case HookKey.Pin when item != null: _owner.Clips.TogglePin(item); break;
            case HookKey.Delete when item != null: _owner.Clips.Remove(item); break;
        }
    }

    void Paste(bool paste)
    {
        if (_items.Count == 0 || !Settings.Current.ClipboardHistory) return;
        if (_marks.Items.Count > 0)
        {
            if (!paste && ClipStore.Merge(_marks.Items).Count > 1) return; // буфер тримає щось одне: текст із картинкою разом не скопіювати
            var many = _marks.Items.ToList();
            Hide();
            _owner.PasteMany(many, paste);
            return;
        }
        var item = _items[_sel];
        Hide();
        _owner.PasteFromWindow(item, paste);
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 1 ? "щойно" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} хв" : t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("dd.MM");
    }

    static Brush Frozen(string hex)
    {
        var b = (Brush)new BrushConverter().ConvertFrom(hex)!;
        b.Freeze();
        return b;
    }
}
