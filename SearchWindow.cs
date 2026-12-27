using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Musisland;

/// <summary>Рядок швидкого пошуку посеред екрана: застосунки, файли, дії ORBIT, калькулятор, інтернет.</summary>
sealed class SearchWindow : Window
{
    /// <summary>Icon — гліф, поки (або якщо) немає справжнього значка за шляхом Picture. File — рядок має дії з файлом.</summary>
    sealed record Hit(string Title, string Note, string Icon, int Score, Action Run, string? Picture = null, string? File = null);

    readonly MainWindow _owner;
    readonly TextBox _box = new();
    readonly TextBlock _hint = new();
    readonly Panel _list;
    readonly StackPanel _results = new();
    readonly TextBlock _foot = new();
    readonly StackPanel _footTools = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 10, 0) };
    readonly Border _root;
    readonly List<(Border Row, StackPanel? Tools)> _rows = [];
    readonly Dictionary<string, BitmapSource?> _pictures = [];
    List<Hit> _hits = [];
    int _sel;
    bool _waiting, _goThen, _closing; // Enter натиснули раніше, ніж прийшли збіги для набраного
    IntPtr _before;
    CancellationTokenSource _asking = new();
    System.Drawing.Point _mouseAt;

    /// <summary>Вигляд і тема, з якими вікно створили; змінились — створюємо наново.</summary>
    public static (string Look, bool Light) SkinNow => (Settings.Current.SearchLook, Theme.IsLight);
    public readonly (string Look, bool Light) Skin = SkinNow;
    /// <summary>Island — чорний, як острівець, у будь-якій темі; Compact — рядки в один ряд; Tiles — великі значки сіткою; Glass — решта.</summary>
    bool Drop => Skin.Look == "Island";
    bool Compact => Skin.Look == "Compact";
    bool Grid4 => Skin.Look == "Tiles";
    readonly bool _light;
    readonly Brush Ink, Muted, Line, Selection, IconBg;
    readonly double W, Top0, RowH, FootH, TextSize;
    const int Max = 8, Columns = 4;
    Brush Shade(byte alpha) => Theme.Brush($"#{alpha:X2}{(_light ? "000000" : "FFFFFF")}");
    Brush Pick(string dark, string light) => Theme.Brush(_light ? light : dark);
    static readonly FontFamily Icons = new("Segoe Fluent Icons");

    public SearchWindow(MainWindow owner)
    {
        _owner = owner;
        _light = Skin.Light && !Drop;
        (Ink, Muted, Line, IconBg) = (Shade(0xFF), Shade(0x8C), Shade(0x1F), Shade(0x24));
        Selection = Drop ? Shade(0x2B) : Pick("#E60A84FF", "#470A84FF");
        (W, Top0, RowH, FootH, TextSize) = Skin.Look switch { "Island" => (600, 58, 46, 32, 19), "Compact" => (500, 46, 32, 28, 16), "Tiles" => (660, 62, 108, 42, 21), _ => (660, 62, 46, 30, 21) };
        _list = Grid4 ? new System.Windows.Controls.Primitives.UniformGrid { Columns = Columns } : new StackPanel();
        _list.Margin = new Thickness(8, 6, 8, 8);
        Title = "Пошук ORBIT";
        Width = W;
        Height = Top0;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        if (Drop)
        {
            AllowsTransparency = true; // своє велике заокруглення, як у острівця
            _root = new Border { Background = Theme.Brush("#FF08080A"), BorderBrush = Shade(0x26), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(29) };
        }
        else
        {
            WindowChrome.SetWindowChrome(this, new WindowChrome { GlassFrameThickness = new Thickness(-1), CaptionHeight = 0, ResizeBorderThickness = default, UseAeroCaptionButtons = false });
            _root = new Border { Background = Pick("#A6101012", "#B3F7F7F9") };
        }
        SourceInitialized += (_, _) => Glass();
        Content = _root;
        _root.Child = Build();
        Deactivated += (_, _) => { if (IsVisible && !_closing) Hide(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) { _asking.Cancel(); _pictures.Clear(); _hits = []; _list.Children.Clear(); _rows.Clear(); } };
        _box.TextChanged += (_, _) => { _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; Ask(); };
        PreviewKeyDown += Keys;
    }

    protected override void OnClosing(CancelEventArgs e) { _closing = true; _asking.Cancel(); base.OnClosing(e); }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    void Glass()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (!Drop)
        {
            HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
            int dark = _light ? 0 : 1, round = 2, acrylic = 3;
            DwmSetWindowAttribute(h, 20, ref dark, sizeof(int));
            DwmSetWindowAttribute(h, 33, ref round, sizeof(int));
            if (DwmSetWindowAttribute(h, 38, ref acrylic, sizeof(int)) != 0) _root.Background = Pick("#FA1C1C1E", "#FAF5F5F7"); // Windows без скла — щільний фон
        }
        // Alt+пробіл та Alt самі по собі відкривали б системне меню вікна
        HwndSource.FromHwnd(h).AddHook((IntPtr _, int msg, IntPtr w, IntPtr _, ref bool handled) => { if (msg == 0x0112 && ((int)w & 0xFFF0) == 0xF100) handled = true; return IntPtr.Zero; });
    }

    double Pad => Compact ? 44 : 56; // звідки починається текст

    UIElement Build()
    {
        var top = new Grid { Height = Top0 };
        top.Children.Add(new TextBlock { Text = "\uE721", FontFamily = Icons, FontSize = Compact ? 15 : 19, Foreground = Muted, Margin = new Thickness(Compact ? 17 : 22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left });
        _hint.Text = "Застосунок, файл або приклад";
        (_hint.FontSize, _hint.Foreground, _hint.Margin, _hint.VerticalAlignment, _hint.IsHitTestVisible) = (TextSize, Shade(0x59), new Thickness(Pad + 2, 0, 20, 2), VerticalAlignment.Center, false);
        top.Children.Add(_hint);
        (_box.FontSize, _box.Foreground, _box.CaretBrush, _box.Background, _box.BorderThickness, _box.Margin, _box.VerticalAlignment, _box.MaxLength) = (TextSize, Ink, Ink, Brushes.Transparent, default, new Thickness(Pad, 0, 20, 2), VerticalAlignment.Center, 200);
        System.Windows.Automation.AutomationProperties.SetName(_box, "Пошук");
        top.Children.Add(_box);
        (_foot.Foreground, _foot.FontSize, _foot.Margin) = (Muted, 10.5, new Thickness(18, 7, 18, 0));
        _foot.Height = FootH - 7;
        if (Grid4) _foot.Margin = new Thickness(18, 13, 140, 0);
        _results.Children.Add(new Border { Height = 1, Background = Line });
        _results.Children.Add(_list);
        _results.Children.Add(new Border { Height = 1, Background = Line });
        _results.Children.Add(new Grid { Height = FootH, Children = { _foot, _footTools } });
        _results.Visibility = Visibility.Collapsed;
        return new StackPanel { Children = { top, _results } };
    }

    // ---------- показ ----------

    public void Open(IntPtr before)
    {
        _before = before;
        _box.Text = "";
        _mouseAt = System.Windows.Forms.Cursor.Position;
        Fill([]);
        var screen = System.Windows.Forms.Screen.FromPoint(_mouseAt);
        var (wa, k) = (screen.WorkingArea, MainWindow.MonitorScale(screen));
        SetWindowPos(new WindowInteropHelper(this).EnsureHandle(), IntPtr.Zero, wa.Left + (int)((wa.Width - W * k) / 2), wa.Top + (int)(Drop ? 10 * k : wa.Height * 0.2), 0, 0, 0x0001 | 0x0004 | 0x0010);
        Show();
        Activate();
        _box.Focus();
        if (!_owner.ClipMoves) return;
        _root.Child.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(130)));
        if (!Drop) return;
        // Виростає з острівця: від його ширини до своєї
        var grow = new ScaleTransform();
        (_root.RenderTransform, _root.RenderTransformOrigin) = (grow, new Point(0.5, 0));
        var spring = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut };
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = spring });
        grow.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.5, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = spring });
    }

    /// <summary>Сховати й повернути людину туди, де вона була.</summary>
    public void Leave()
    {
        Hide();
        if (_before != IntPtr.Zero) SetForegroundWindow(_before);
    }

    // ---------- запит ----------

    async void Ask()
    {
        _asking.Cancel();
        var stop = (_asking = new CancellationTokenSource()).Token;
        var text = _box.Text.Trim();
        (_waiting, _goThen) = (text.Length > 0, false);
        if (!_waiting) { Fill([]); return; }
        var (apps, files, actions) = (_owner.Apps.All, _owner.Files, _owner.OrbitActions(text));
        List<Hit> hits;
        try { hits = await Task.Run(() => Find(text, apps, files, actions, stop)); }
        catch (OperationCanceledException) { return; }
        if (stop.IsCancellationRequested || !IsVisible) return; // вже набрали далі
        _waiting = false;
        Fill(hits);
        if (_goThen) Go();
    }

    List<Hit> Find(string text, AppEntry[] apps, FileIndex? files, List<OrbitAction> actions, CancellationToken stop)
    {
        var hits = new List<Hit>();
        if (SearchMath.Calc(text) is { } n)
        {
            var answer = SearchMath.Show(n);
            hits.Add(new(answer, "Enter — скопіювати відповідь", "\uE8EF", 1000, () => { try { Clipboard.SetText(answer.Replace("\u00A0", "")); } catch (COMException) { } }));
        }
        // Спершу як набрано; інша розкладка — з невеликим мінусом
        foreach (var (q, minus) in SearchMath.OtherLayouts(text).Select(o => (o, 15)).Prepend((text, 0)))
        {
            foreach (var a in apps)
                if (SearchApps.Score(a, q) is > 0 and var score)
                    hits.Add(new(a.Name, "Застосунок", "\uECAA", 60 + score - minus + _owner.SearchBonus(a.Id), () => { _owner.SearchUsed(a.Id); Start(@"shell:AppsFolder\" + a.Id); }, @"shell:AppsFolder\" + a.Id));
            foreach (var a in actions)
                if (Math.Max(SearchMath.Match(a.Name, q), a.Words.Split(' ').Any(w => q.Length > 1 && w.StartsWith(q.Split(' ')[0], StringComparison.OrdinalIgnoreCase)) ? 70 : 0) is > 0 and var score)
                    hits.Add(new(a.Name, "Дія ORBIT", a.Icon, 45 + score - minus + _owner.SearchBonus("orbit:" + a.Icon), () => { _owner.SearchUsed("orbit:" + a.Icon); a.Run(); }));
            if (files == null || q.Length < 2) continue;
            foreach (var f in files.Search(q, Max, _owner.SearchBonus, stop))
                hits.Add(new(Path.GetFileName(f.Path) is { Length: > 0 } name ? name : f.Path, Path.GetDirectoryName(f.Path) ?? "", f.Folder ? "\uE8B7" : "\uE8A5", f.Score - minus,
                    () => { _owner.SearchUsed(f.Path); Start(f.Path); }, f.Path, f.Path));
        }
        stop.ThrowIfCancellationRequested();
        hits = [.. hits.OrderByDescending(h => h.Score).DistinctBy(h => h.Picture ?? h.Icon + h.Title)];
        var web = Settings.Current.SearchWeb;
        hits = [.. hits.Take(web ? Max - 1 : Max)];
        if (web) hits.Add(new($"Шукати «{text}» в інтернеті", "Відкриє браузер", "\uE774", 0, () => Start("https://www.google.com/search?q=" + Uri.EscapeDataString(text))));
        return hits;
    }

    static void Start(string what)
    {
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException) { System.Media.SystemSounds.Beep.Play(); } // людина відмовилась від запиту прав або файл щойно зник
    }

    // ---------- список ----------

    void Fill(List<Hit> hits)
    {
        _hits = hits;
        _rows.Clear();
        _list.Children.Clear();
        for (var i = 0; i < hits.Count; i++) _list.Children.Add(Row(hits[i], i));
        _results.Visibility = hits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Height = Top0 + (hits.Count > 0 ? (Grid4 ? (hits.Count + Columns - 1) / Columns : hits.Count) * RowH + 14 + 2 + FootH : 0) + (Drop ? 2 : 0);
        Select(0);
    }

    Border Row(Hit hit, int index)
    {
        var icon = Grid4 ? 44 : Compact ? 20 : 30;
        var glyph = new Border { Width = icon, Height = icon, CornerRadius = new CornerRadius(icon * 0.24), Background = IconBg, HorizontalAlignment = Grid4 ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            Child = new TextBlock { Text = hit.Icon, FontFamily = Icons, FontSize = icon * 0.47, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        if (hit.Picture != null) Picture(glyph, hit.Picture);
        var big = hit.Score == 1000; // відповідь калькулятора
        var name = new TextBlock { Text = (big ? "= " : "") + hit.Title, Foreground = Ink, FontSize = big && !Compact ? 17 : Compact ? 13 : 13.5, FontWeight = big ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new Border { Height = RowH - 2, Margin = new Thickness(0, 0, 0, 2), CornerRadius = new CornerRadius(Drop ? 14 : Grid4 ? 12 : 8), Padding = new Thickness(8, 0, 6, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent, Tag = hit.Title };
        StackPanel? tools = null;
        if (Grid4)
        {
            // Дії з файлом — унизу вікна, тут для них немає місця
            (name.FontSize, name.TextAlignment, name.TextWrapping, name.MaxHeight, name.Margin) = (big ? 17 : 12, TextAlignment.Center, TextWrapping.Wrap, 34, new Thickness(0, 6, 0, 0));
            row.Margin = new Thickness(1, 0, 1, 2);
            row.Child = new StackPanel { Margin = new Thickness(0, 11, 0, 0), Children = { glyph, name } };
        }
        else
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(icon + (Compact ? 10 : 14)) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var note = new TextBlock { Text = hit.Note, Foreground = Muted, FontSize = Compact ? 11 : 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
            FrameworkElement text;
            if (Compact)
            {
                // Папка — праворуч і тихо; довга назва важливіша за неї
                note.Text = hit.File != null ? Path.GetFileName(hit.Note) is { Length: > 0 } folder ? folder : hit.Note : hit.Note;
                (note.VerticalAlignment, note.MaxWidth, note.Margin) = (VerticalAlignment.Center, 150, new Thickness(10, 0, 4, 0));
                DockPanel.SetDock(note, Dock.Right);
                text = new DockPanel { Children = { note, name }, VerticalAlignment = VerticalAlignment.Center };
            }
            else text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, note } };
            Grid.SetColumn(text, 1);
            grid.Children.Add(glyph);
            grid.Children.Add(text);
            if (hit.File is { } file)
            {
                tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 2, 0), Visibility = Visibility.Collapsed };
                AddTools(tools, file);
                Grid.SetColumn(tools, 2);
                grid.Children.Add(tools);
            }
            row.Child = grid;
        }
        System.Windows.Automation.AutomationProperties.SetName(row, hit.Title);
        row.MouseMove += (_, _) =>
        {
            var at = System.Windows.Forms.Cursor.Position;
            if (at == _mouseAt) return; // список оновився під нерухомою мишкою
            _mouseAt = at;
            if (_sel != index) Select(index);
        };
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Select(index); Go(); };
        _rows.Add((row, tools));
        return row;
    }

    void AddTools(Panel to, string file)
    {
        to.Children.Add(Tool("\uE838", "Показати в папці", () => Reveal(file)));
        to.Children.Add(Tool("\uE8C8", "Скопіювати файл", () => { _owner.SearchCopy(file); Leave(); }));
        if (Settings.Current.ShelfOn) to.Children.Add(Tool("\uE7B8", "На полицю", () => { _owner.SearchToShelf(file); Leave(); }));
    }

    Border Tool(string icon, string name, Action action)
    {
        var side = Compact ? 24 : 28;
        var b = new Border { Width = side, Height = side, CornerRadius = new CornerRadius(7), Margin = new Thickness(3, 0, 0, 0), Background = IconBg, Cursor = Cursors.Hand,
            Child = new TextBlock { Text = icon, FontFamily = Icons, FontSize = 12, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.MouseEnter += (_, _) => _foot.Text = name;
        b.MouseLeave += (_, _) => Foot();
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; action(); };
        return b;
    }

    async void Picture(Border glyph, string path)
    {
        if (!_pictures.TryGetValue(path, out var image))
        {
            image = await Task.Run(() => ShelfThumbs.Get(path, Grid4 ? 96 : 48)); // не GetAsync: його кеш не чиститься, а тут набігли б тисячі
            if (IsVisible) _pictures[path] = image;
        }
        if (image != null) (glyph.Background, glyph.Child) = (Brushes.Transparent, new Image { Source = image, Stretch = Stretch.Uniform });
    }

    void Select(int index)
    {
        _sel = Math.Clamp(index, 0, Math.Max(0, _rows.Count - 1));
        for (var i = 0; i < _rows.Count; i++)
        {
            _rows[i].Row.Background = i == _sel ? Selection : Brushes.Transparent;
            if (_rows[i].Tools is { } t) t.Visibility = i == _sel ? Visibility.Visible : Visibility.Collapsed;
        }
        if (Grid4)
        {
            _footTools.Children.Clear();
            if (_hits.ElementAtOrDefault(_sel)?.File is { } file) AddTools(_footTools, file);
        }
        Foot();
    }

    void Foot() => _foot.Text = Grid4 && _hits.ElementAtOrDefault(_sel) is { File: not null } at ? at.Note
        : _owner.Files is { Ready: false } ? "Перший раз збираю список файлів, застосунки вже шукаю"
        : _hits.ElementAtOrDefault(_sel)?.File != null ? "↵ відкрити    Ctrl ↵ показати в папці    Ctrl C скопіювати файл" + (Settings.Current.ShelfOn ? "    Ctrl S на полицю" : "")
        : "↵ виконати    ↑ ↓ вибрати    Esc закрити";

    // ---------- клавіші ----------

    void Keys(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var file = _hits.ElementAtOrDefault(_sel)?.File;
        switch (e.Key)
        {
            case Key.Escape when _box.Text.Length > 0: _box.Text = ""; break; // перший Esc чистить, другий закриває
            case Key.Escape: Leave(); break;
            case Key.Down when Grid4: Select(_sel + Columns < _rows.Count ? _sel + Columns : _sel / Columns < (_rows.Count - 1) / Columns ? _rows.Count - 1 : _sel % Columns); break;
            case Key.Up when Grid4: Select(_sel >= Columns ? _sel - Columns : _sel); break;
            case Key.Right when Grid4 && _box.CaretIndex == _box.Text.Length: Select(_sel + 1 < _rows.Count ? _sel + 1 : 0); break;
            case Key.Left when Grid4 && _sel > 0 && _box.CaretIndex == _box.Text.Length: Select(_sel - 1); break;
            case Key.Down: Select(_sel + 1 < _rows.Count ? _sel + 1 : 0); break;
            case Key.Up: Select(_sel > 0 ? _sel - 1 : _rows.Count - 1); break;
            case Key.Enter when ctrl && file != null: Reveal(file); break;
            case Key.Enter: Go(); break;
            case Key.C when ctrl && file != null && _box.SelectionLength == 0: _owner.SearchCopy(file); Leave(); break;
            case Key.S when ctrl && file != null && Settings.Current.ShelfOn: _owner.SearchToShelf(file); Leave(); break;
            default: return;
        }
        e.Handled = true;
    }

    void Go()
    {
        if (_waiting) { _goThen = true; return; }
        if (_hits.ElementAtOrDefault(_sel) is not { } hit) return;
        Hide(); // фокус піде тому, що відкривається
        hit.Run();
    }

    void Reveal(string file)
    {
        Hide();
        Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose();
    }

#if DEBUG
    internal IReadOnlyList<string> Titles => [.. _hits.Select(h => h.Title)];
    internal void Type(string text) => _box.Text = text;
#endif
}
