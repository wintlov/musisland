using System.Windows.Media.Animation;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Musisland;

// Приклади в налаштуваннях: стоять просто в рядку, по одному на варіант; вибраний обведено. Клік по прикладу вибирає його.
// Грають, поки їх видно, і ніколи не міняють розмірів сторінки.
public partial class SettingsWindow
{
    readonly DispatcherTimer _previewTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(25) }; // нижчий пріоритет поступався б рухам мишки, і приклади йшли б ривками
    readonly List<Control> _previewable = [];
    readonly List<PreviewTile> _tiles = [];

    void InitPreviews()
    {
        foreach (var c in Previewable(Pages).ToList())
        {
            _previewable.Add(c);
            if (c is ComboBox box) ShowChoices(box); else ShowOnOff((CheckBox)c);
        }
        if (Tiles) ArrangeTiles();
#if DEBUG
        // MUSISLAND_LAYOUT_LOG=файл — хто й коли міняє розмір: шукаємо «смикання» сторінки
        if (Environment.GetEnvironmentVariable("MUSISLAND_LAYOUT_LOG") is { } trace)
        {
            void Log(string s) => System.IO.File.AppendAllText(trace, $"{Environment.TickCount64 % 1000000} {s}\n");
            foreach (var t in _tiles.Take(12)) t.SizeChanged += (_, e) => Log($"{t.Value} {e.PreviousSize.Width:0.##}x{e.PreviousSize.Height:0.##} -> {e.NewSize.Width:0.##}x{e.NewSize.Height:0.##}");
            PageScroll.ScrollChanged += (_, e) => Log($"scroll off {e.VerticalOffset:0.#} extent {e.ExtentHeight:0.#} view {e.ViewportWidth:0.#}");
            _previewTimer.Tick += (_, _) => Log("tick");
            PreviewMouseMove += (_, e) => Log($"mouse {e.GetPosition(this)} over {(Mouse.DirectlyOver as FrameworkElement)?.GetType().Name}");
        }
#endif
        if (!SystemParameters.ClientAreaAnimation) return; // анімації вимкнено в Windows — приклади стоять
        _previewTimer.Tick += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) return;
            // Малюємо лише те, що зараз видно у вікні
            foreach (var p in _tiles)
                if (p.IsVisible && p.TranslatePoint(default, PageScroll).Y is var y && y < PageScroll.ActualHeight && y + p.ActualHeight > 0) p.InvalidateVisual();
        };
        _previewTimer.Start();
        Closed += (_, _) => _previewTimer.Stop();
    }

    static bool Tiles => Settings.Current.SettingsLook == "Tiles";

    /// <summary>Візуальні налаштування виходять зі своєї картки в сітку плиток поруч, решта рядків лишається карткою.</summary>
    void ArrangeTiles()
    {
        NavColumn.Width = new GridLength(104);
        Nav.ItemContainerStyle = (Style)Resources["RailItem"];
        Brand.Orientation = Orientation.Vertical;
        Brand.Margin = new Thickness(0, 0, 0, 12);
        BrandText.Margin = new Thickness(0, 6, 0, 0);
        foreach (TextBlock t in BrandText.Children) { t.HorizontalAlignment = HorizontalAlignment.Center; t.FontSize = 13; }

        foreach (var page in Pages.Children.OfType<StackPanel>())
            foreach (var card in page.Children.OfType<Border>().ToList())
            {
                if (card.Child is not StackPanel rows) continue;
                var boxes = rows.Children.OfType<CheckBox>().Where(_previewable.Contains).ToList();
                if (boxes.Count == 0) continue;
                var lead = rows.Children[0] == boxes[0];
                foreach (var b in boxes)
                {
                    var i = rows.Children.IndexOf(b);
                    if (i > 0 && rows.Children[i - 1] is System.Windows.Shapes.Rectangle) rows.Children.RemoveAt(--i); // лінія над рядком іде разом з ним
                    rows.Children.RemoveAt(i);
                }
                if (rows.Children.Count > 0 && rows.Children[0] is System.Windows.Shapes.Rectangle) rows.Children.RemoveAt(0);
                var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-5) };
                foreach (var b in boxes) grid.Children.Add(b);
                grid.SizeChanged += (_, e) => grid.Columns = Math.Clamp((int)(e.NewSize.Width / 350), 1, 4);
                grid.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(IsEnabled)) { Source = card }); // картка могла залежати від головного перемикача
                if (rows.Children.Count == 0) card.Visibility = Visibility.Collapsed;
                else if (lead) grid.Margin = new Thickness(-5, -5, -5, 5);
                else grid.Margin = new Thickness(-5, 5, -5, -5);
                page.Children.Insert(page.Children.IndexOf(card) + (lead ? 0 : 1), grid);
            }
    }

    /// <summary>Перемикач: замість повзунка — два приклади, «вимкнено» та «увімкнено».</summary>
    void ShowOnOff(CheckBox box)
    {
        var off = Choice(box.Name, "False", "Вимкнено", Tiles ? double.NaN : 58);
        var on = Choice(box.Name, "True", "Увімкнено", Tiles ? double.NaN : 58);
        void Mark() { MarkChoice(off, box.IsChecked != true); MarkChoice(on, box.IsChecked == true); }
        foreach (var tile in new[] { off, on })
            tile.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true; // інакше клік по вже вибраному перемкнув би назад
                if (box.IsChecked == (tile == on)) return;
                box.IsChecked = tile == on;
                box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); // зберігає так само, як клік по рядку
            };
        box.Checked += (_, _) => Mark();
        box.Unchecked += (_, _) => Mark();
        Mark();
        if (Tiles)
        {
            box.Style = (Style)Resources["TileBox"];
            Row.SetArt(box, new UniformGrid { Rows = 1, Children = { off, on } });
            return;
        }
        off.Width = on.Width = 120;
        Row.SetArt(box, new StackPanel { Orientation = Orientation.Horizontal, Children = { off, on } });
    }

    /// <summary>Список стилів: замість нього під назвою видно всі варіанти одразу.</summary>
    void ShowChoices(ComboBox box)
    {
        var row = (Grid)box.Parent;
        box.Visibility = Visibility.Collapsed;
        row.Background = Brushes.Transparent;
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var items = box.Items.OfType<ComboBoxItem>().ToArray();
        var tiles = new UniformGrid { Rows = 1, Columns = Math.Max(3, items.Length), Margin = new Thickness(-6, 8, -4, 0) };
        Grid.SetRow(tiles, 1);
        Grid.SetColumnSpan(tiles, 2);
        foreach (var i in items)
        {
            var tile = Choice(box.Name, (string)i.Tag, (string)i.Content, double.NaN);
            tile.Focusable = true; // сам список сховано, тож клавіатурою вибирають тут
            tile.MouseLeftButtonDown += (_, _) => box.SelectedItem = i;
            tile.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; box.SelectedItem = i; } };
            tiles.Children.Add(tile);
        }
        void Mark() { foreach (Border b in tiles.Children) MarkChoice(b, ((PreviewTile)b.Tag).Value == box.SelectedValue as string); }
        box.SelectionChanged += (_, _) => Mark();
        Mark();
        row.Children.Add(tiles);
    }

    Border Choice(string key, string value, string label, double height)
    {
        var art = new PreviewTile(key, value) { Height = height };
        _tiles.Add(art);
        var text = new TextBlock { Text = label, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 1) };
        var tile = new Border { Tag = art, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2), Padding = new Thickness(2), Margin = new Thickness(2, 0, 2, 0),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = new StackPanel { Children = { art, text } } };
        System.Windows.Automation.AutomationProperties.SetName(tile, label);
        // Під мишкою картинка трохи підростає; розмітка при цьому не рухається
        var size = new ScaleTransform(1, 1);
        (art.RenderTransform, art.RenderTransformOrigin) = (size, new Point(0.5, 0.5));
        void Grow(double to)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 240 : 1)) { EasingFunction = new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut } };
            size.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            size.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        tile.MouseEnter += (_, _) => Grow(1.03);
        tile.MouseLeave += (_, _) => Grow(1);
        tile.PreviewMouseLeftButtonDown += (_, _) => Grow(0.95);
        tile.PreviewMouseLeftButtonUp += (_, _) => Grow(1.03);
        return tile;
    }

    static void MarkChoice(Border tile, bool chosen)
    {
        if (chosen) tile.SetResourceReference(Border.BorderBrushProperty, "Link"); else tile.BorderBrush = Brushes.Transparent;
        var text = (TextBlock)((StackPanel)tile.Child).Children[1];
        text.SetResourceReference(TextBlock.ForegroundProperty, chosen ? "Link" : "Secondary");
        text.FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal;
    }

#if DEBUG
    /// <summary>Усі приклади одним аркушем — для перевірки очима: рядки — налаштування, стовпці — варіанти в три моменти часу.</summary>
    internal void PreviewSheet(string path)
    {
        var all = _previewable.ToList();
        if (!Tiles)
        {
        // Клік по прикладу: вибирає, повторний нічого не міняє, список теж слухається
        string Click(Border b) { b.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = MouseLeftButtonDownEvent }); return ""; }
        var (off, on) = ((Border)((StackPanel)ShelfChipBox.GetValue(Row.ArtProperty)).Children[0], (Border)((StackPanel)ShelfChipBox.GetValue(Row.ArtProperty)).Children[1]);
        var log = "";
        foreach (var b in new[] { on, on, off, off }) log += Click(b) + Settings.Current.ShelfChip + " ";
        var hover = ((Grid)ShelfHoverBox.Parent).Children.OfType<UniformGrid>().Single().Children.OfType<Border>().ToArray();
        foreach (var i in new[] { 2, 0 }) log += Click(hover[i]) + Settings.Current.ShelfHover + " ";
        System.IO.File.WriteAllText(path + ".txt", log);
        }
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
            for (var i = 0; i < all.Count; i++)
            {
                var values = all[i] is ComboBox b ? b.Items.OfType<ComboBoxItem>().Select(x => (string)x.Tag).ToArray() : ["False", "True"];
                var n = 0;
                foreach (var time in all[i] is ComboBox ? new[] { Preview.Still(all[i].Name) } : [Preview.Still(all[i].Name), 1.7])
                    foreach (var val in values)
                    {
                        dc.PushTransform(new TranslateTransform(i % 2 * 850 + n++ * 206, i / 2 * 122));
                        dc.PushClip(new RectangleGeometry(new Rect(0, 0, 200, 104)));
                        new Preview(dc, time, 1).Draw(all[i].Name, val);
                        dc.Pop();
                        dc.DrawText(new FormattedText($"{all[i].Name} {val}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, Brushes.Black, 1), new(0, 105));
                        dc.Pop();
                    }
            }
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1700, (all.Count + 1) / 2 * 122, 96, 96, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var dc = back.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1700, 9999));
        bmp.Render(back);
        bmp.Render(v);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(bmp) } };
        using var f = System.IO.File.Create(path);
        png.Save(f);
    }
#endif

    static IEnumerable<Control> Previewable(DependencyObject root)
    {
        foreach (var o in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            if (o is Control { Name.Length: > 0 } c && Preview.Has(c.Name)) yield return c;
            else foreach (var inner in Previewable(o)) yield return inner;
    }
}

/// <summary>Один приклад: сцена 200×104, намальована кодом.</summary>
sealed class PreviewTile(string key, string value) : FrameworkElement
{
    public string Value => value;
    public string Key => key;
    static readonly long Start = Environment.TickCount64; // спільний годинник: «вимкнено» й «увімкнено» йдуть у ногу
    double Now => Preview.Still(key) + (SystemParameters.ClientAreaAnimation ? (Environment.TickCount64 - Start) / 1000.0 : 0);

    // Без заданої висоти — у пропорціях сцени, щоб нічого не обрізалось
    protected override Size MeasureOverride(Size room) => double.IsInfinity(room.Width) ? default : new(room.Width, room.Width * 0.52);

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0) return;
        var k = Math.Max(ActualWidth / 200, ActualHeight / 104); // заповнює всю плитку
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), 9, 9));
        k *= Preview.Zoom(key);
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, (ActualWidth - 200 * k) / 2, 0));
        new Preview(dc, Now, VisualTreeHelper.GetDpi(this).PixelsPerDip * k).Draw(key, value);
        dc.Pop();
        dc.Pop();
    }
}

/// <summary>Сцени прикладів. Форми хвиль, смужки й перетікання — ті самі, що в острівці.</summary>
sealed class Preview(DrawingContext dc, double t, double ppd)
{
    /// <summary>Де дія лише в маленькому острівці вгорі, показуємо ближче.</summary>
    public static double Zoom(string key) => key is "IdleNotchBox" or "StripVolumeBox" or "StripTrackBox" or "LiquidIslandBox" or "PillEqualizer" or "LyricsInPill"
        or "ShelfChipBox" or "TransferGlowBox" or "TransferPopBox" or "TimerOutlineBox" ? 1.6 : 1;

    /// <summary>Нерухомий приклад має показувати різницю, тож у кожної сцени свій момент.</summary>
    public static double Still(string key) => key switch
    {
        "TitleRollBox" or "CoverFlipBox" => 0.2, "ButtonSpringBox" => 0.09, "CoverFlyBox" => 0.22, "TabSlideBox" or "ShelfMotionBox" => 0.3, "BeatPulse" => 0.62,
        "StayOpenBox" => 2.2, "ClipMotionBox" => 0.76, "ClipMultiBox" => 2.6, "SearchBox" => 2.4, "SearchLookBox" => 2.4, "ShotsBox" => 1.7, "ShotTextBox" => 2.6, "UpdateNewsBox" => 2, "TransferGlowBox" => 1.5, "TimerOutlineBox" => 1.6, "DropFallBox" => 0.85, "LyricWave" => 1.4, _ => 0.95,
    };

    static readonly HashSet<string> Keys =
    [
        "IdleNotchBox", "StayOpenBox", "ExpandOnTrackChange", "TabIconsBox", "TabSlideBox", "HideOffTabsBox", "MusicStripBox", "StripStyleBox", "FlowStyleBox",
        "StripRimBox", "StripVolumeBox", "StripTrackBox", "LiquidIslandBox", "LookBox", "AnimatedBackground", "AccentFromCover", "BeatPulse",
        "PauseShrink", "ButtonSpringBox", "TitleRollBox", "CoverFlyBox", "CoverFlipBox", "LiveBarBox", "DropFallBox", "ShowTimes", "ShowButtons", "ShuffleRepeat",
        "MarqueeBox", "PillEqualizer", "LyricsInPill", "LyricWave", "KaraokeWords", "ShelfMotionBox", "StackGridBox", "TransferGlowBox", "TransferPopBox", "LiveLogoBox", "WeatherMotionBox", "TimerOutlineBox",
        "TipsBox", "SettingsLookBox", "ShelfHoverBox", "ShelfChipBox", "ClipMotionBox", "ClipPreviewBox", "ClipMultiBox", "SearchBox", "SearchLookBox", "ShotsBox", "ShotTextBox", "UpdateNewsBox",
    ];
    public static bool Has(string name) => Keys.Contains(name);

    static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFrom(hex)!; b.Freeze(); return b; }
    static Brush Grad(string a, string b, double angle) { var g = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), angle); g.Freeze(); return g; }
    static readonly Brush Wall = Grad("#5B7C99", "#C9A48B", 35), Black = B("#0B0B0D"), White = B("#FFFFFF"), Dim = B("#99FFFFFF"), Faint = B("#33FFFFFF"),
        Purple = B("#A66BFF"), Green = B("#30D158"), Tab = B("#66FFFFFF"), Sky = Grad("#3E6FB0", "#7FA8D6", 90), Cloud = B("#E6FFFFFF"),
        CoverA = Grad("#B65CFF", "#FF7A59", 60), CoverB = Grad("#1FB6A6", "#2F6BFF", 60), TintB = Grad("#FFB13D", "#FF5E7A", 60), TintA = Grad("#00A66BFF", "#806B2FB0", 20), Back = B("#3A3A3E");
    static readonly Pen RimPen = P(B("#40FFFFFF"), 0.8), GreenPen = P(Green, 2), PurplePen = P(Purple, 1.8), RainPen = P(B("#B3FFFFFF"), 1);
    static Pen P(Brush b, double w) { var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
    static readonly Typeface Text1 = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Icons = new("Segoe Fluent Icons");

    static double S(double a, double b, double p) => IslandFlow.S(a, b, p);
    static double Spring(double p) => p <= 0 ? 0 : 1 - Math.Exp(-6 * p) * Math.Cos(10 * p);
    double Loop(double seconds) => t % seconds;
    /// <summary>Туди й назад: 0 → 1 на 0,5 с, пауза, 1 → 0, пауза.</summary>
    double Swing(double hold = 1.2, double move = 0.6) { var x = Loop(2 * (hold + move)); return x < move ? S(0, move, x) : x < move + hold ? 1 : 1 - S(move + hold, 2 * move + hold, x); }
    WaveState Wave => new(t, 1, 0.55 + 0.35 * Math.Sin(t * 4), 0.5 + 0.3 * Math.Sin(t * 6.3), Math.Exp(-5 * Loop(0.6)), Math.Min(1, Loop(0.6) / 0.6));

    // ---------- Деталі ----------

    void Box(double x, double y, double w, double h, double r, Brush b, Pen? p = null) { if (w > 0 && h > 0) dc.DrawRoundedRectangle(b, p, new Rect(x, y, w, h), r, r); }
    FormattedText F(string s, double size, Brush b, Typeface f) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, f, size, b, ppd);
    void Say(string s, double x, double y, double size = 10, Brush? b = null) => dc.DrawText(F(s, size, b ?? White, Text1), new(x, y));
    void Icon(string s, double cx, double cy, double size = 11, Brush? b = null) { var f = F(s, size, b ?? White, Icons); dc.DrawText(f, new(cx - f.Width / 2, cy - f.Height / 2)); }
    /// <summary>Квадрат, повернутий навколо вертикальної осі: ближчий край більший. Вузькими смужками, бо справжньої перспективи тут немає.</summary>
    void Turned(double angle, double cx, double cy, double size, Action draw)
    {
        double cos = Math.Abs(Math.Cos(angle)), sin = Math.Sin(angle) * (Math.Cos(angle) < 0 ? -1 : 1), step = size / 12, lift = 1 + 0.12 * Math.Sin(angle);
        for (var at = -size / 2; at < size / 2 - 0.01; at += step)
        {
            var near = lift / (1 - at * sin / 75);
            dc.PushTransform(new MatrixTransform(Math.Max(0.02, cos) * near, 0, 0, near, cx * (1 - Math.Max(0.02, cos) * near), cy * (1 - near)));
            dc.PushClip(new RectangleGeometry(new Rect(cx + at, cy - size, step + 0.3, size * 2)));
            draw();
            dc.Pop();
            dc.Pop();
        }
    }
    void Faded(double opacity, Action draw) { dc.PushOpacity(Math.Clamp(opacity, 0, 1)); draw(); dc.Pop(); }
    void Scaled(double sx, double sy, double cx, double cy, Action draw) { dc.PushTransform(new ScaleTransform(sx, sy, cx, cy)); draw(); dc.Pop(); }
    void Clipped(Rect r, double radius, Action draw) { dc.PushClip(new RectangleGeometry(r, radius, radius)); draw(); dc.Pop(); }

    static readonly Rect Card = new(14, 6, 172, 90);
    static readonly Rect PillBox = new(50, 6, 100, 24);
    void Island(Rect r, double radius = 16, Brush? b = null) => dc.DrawRoundedRectangle(b ?? Black, RimPen, r, radius, radius);
    void Cover(double x, double y, double size, Brush? b = null) => Box(x, y, size, size, size * 0.22, b ?? CoverA);
    void Bars(double x, double cy, Brush? b = null, bool live = true)
    {
        for (var i = 0; i < 4; i++) { var h = live ? 4 + 8 * Math.Abs(Math.Sin(t * (3 + i) + i)) : 3; Box(x + i * 4, cy - h / 2, 2.4, h, 1.2, b ?? Purple); }
    }
    void Pill(string title = "Нічне місто", Brush? cover = null, bool bars = true)
    {
        Island(PillBox, 12);
        Cover(56, 10, 16, cover);
        Say(title, 77, 12, 8.5);
        if (bars) Bars(130, 18);
    }
    void Strip(string style = "None", bool rim = false, double zoom = 1)
    {
        dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, 100 - LiquidEdge.StripWidth * zoom / 2, 0));
        LiquidEdge.DrawStrip(dc, style, Color.FromRgb(0xA6, 0x6B, 0xFF), style == "None" ? default : Wave, rim);
        dc.Pop();
    }
    void Browser()
    {
        Box(0, 0, 200, 20, 0, B("#DDE3EA"));
        for (var i = 0; i < 4; i++) { Box(6 + i * 48, 4, 45, 16, 4, B("#F7F9FB")); Box(12 + i * 48, 10, 26, 3, 1.5, B("#9AA5B1")); }
        Box(0, 20, 200, 84, 0, B("#F7F9FB"));
        for (var i = 0; i < 4; i++) Box(16, 38 + i * 13, 168 - i * 22, 5, 2.5, B("#D5DBE2"));
    }

    /// <summary>Відкрита картка з музикою; зайве можна не малювати.</summary>
    void Media(Brush? back = null, bool times = true, bool buttons = true, bool extra = false, Brush? accent = null, Action? cover = null, Action? title = null,
        bool wave = false, Action? play = null, double next = 0, bool playing = true)
    {
        Island(Card, 16, Black);
        if (back != null) Box(Card.X, Card.Y, Card.Width, Card.Height, 16, back);
        if (cover != null) cover(); else Cover(24, 15, 30);
        if (title != null) title(); else { Say("Нічне місто", 62, 16); Say("Перший гурт", 62, 30, 8, Dim); }
        Bars(166, 26, accent, playing);
        double x0 = times ? 46 : 26, x1 = times ? 154 : 174, y = 58, mid = x0 + (x1 - x0) * (0.35 + 0.02 * Loop(4));
        if (!wave) Box(x0, y - 1.5, x1 - x0, 3, 1.5, Faint);
        if (wave)
        {
            StreamGeometry Line(double a, double b, double side)
            {
                var g = new StreamGeometry();
                using var c = g.Open();
                for (var x = a; x <= b; x += 1.5) { var p = new Point(x, y + side * LiveWave.Y(x - x0, x1 - x0, mid - x0, t, 0.5) * 0.9); if (x == a) c.BeginFigure(p, false, false); else c.LineTo(p, true, true); }
                return g;
            }
            Faded(0.3, () => { dc.DrawGeometry(null, P(accent ?? Purple, 1.2), Line(x0, x1, -0.7)); dc.DrawGeometry(null, P(accent ?? Purple, 2), Line(mid, x1, 1)); });
            dc.DrawGeometry(null, P(accent ?? Purple, 2.4), Line(x0, mid, 1));
            dc.DrawEllipse(White, null, new(mid, y + LiveWave.Y(mid - x0, x1 - x0, mid - x0, t, 0.5) * 0.9), 2.4, 2.4);
        }
        else Box(x0, y - 1.5, mid - x0, 3, 1.5, accent ?? Purple);
        if (times) { Say("1:24", 24, 52, 8, Dim); Say("-2:31", 158, 52, 8, Dim); }
        if (!buttons) return;
        Icon("\uE892", 74, 79, 12);
        if (play != null) play(); else Icon(playing ? "\uE769" : "\uE768", 100, 79, 14);
        Icon("\uE893", 126 + next, 79, 12);
        if (extra) { Icon("\uE8B1", 46, 79, 10, Dim); Icon("\uE8EE", 154, 79, 10, Dim); }
    }

    static readonly string[] TabGlyphs = ["\uE8D6", "\uE7B8", "\uE77F", "\uE71D", "\uE8EA"];
    void Tabs(int count, double at)
    {
        double w = 24, x = 100 - count * w / 2;
        Box(x - 2, 12, count * w + 4, 17, 8.5, B("#1FFFFFFF"));
        Box(x + at * w, 13, w, 15, 7.5, Tab);
        for (var i = 0; i < count; i++) Icon(TabGlyphs[i], x + w * (i + 0.5), 20.5, 9);
    }
    void Files(double x, double y, int n, double size = 26, double gap = 32) { for (var i = 0; i < n; i++) Cover(x + i % 4 * gap, y + i / 4 * gap, size, i % 2 == 0 ? CoverA : CoverB); }
    void Stack(double x, double y, double turn = 1)
    {
        foreach (var a in new[] { 12.0, -8.0 }) { dc.PushTransform(new RotateTransform(a * turn, x + 15, y + 15)); Box(x + 1, y + 1, 28, 28, 7, Back); dc.Pop(); }
        Cover(x, y, 30);
    }
    void Cursor(double x, double y) => dc.DrawGeometry(White, P(B("#000000"), 0.8), Geometry.Parse(FormattableString.Invariant($"M{x},{y} l0,13 l3.2,-3 l2.2,4.8 l2.4,-1.1 l-2.1,-4.6 l4.3,-0.3 z")));

    // ---------- Сцени ----------

    public void Draw(string key, string value)
    {
        var on = value == "True";
        Box(0, 0, 200, 104, 0, Wall);
        double x;
        switch (key)
        {
            case "IdleNotchBox": Browser(); if (on) Strip(); else { Island(PillBox, 12); Icon("\uE7B8", 64, 18, 10); Say("Полиця", 76, 12, 8.5); } break;
            case "MusicStripBox":
                Browser();
                if (value == "Always" || value == "Auto" && Loop(4) < 2) Strip("Liquid"); else Pill();
                break;
            case "StripStyleBox": Strip(value, zoom: 1.7); break;
            case "StripRimBox": Strip("Liquid", on, 1.7); break;
            case "FlowStyleBox":
            {
                x = Loop(3.4);
                var p = x < 0.6 ? 0 : x < 1.5 ? (x - 0.6) / 0.9 : x < 2.2 ? 1 : x < 3.0 ? 1 - (x - 2.2) / 0.8 : 0;
                dc.PushTransform(new MatrixTransform(0.55, 0, 0, 0.55, 100 - 175 * 0.55, 3 * (1 - p)));
                dc.DrawGeometry(Black, null, IslandFlow.Shape(value, new Rect(0, 0, 350, 165), 26, new Rect(120, -6, 110, 12), p));
                dc.Pop();
                break;
            }
            case "StripVolumeBox" or "StripTrackBox":
            {
                var k = on ? Swing() : 0;
                if (k < 0.02) { Strip(); break; }
                double w = 110 + 20 * k, h = 6 + 22 * k;
                Clipped(new Rect(100 - w / 2, -10, w, h + 10), 10 * k + 3, () =>
                {
                    Box(0, 0, 200, 60, 0, Black);
                    Faded(k * 2 - 1, () =>
                    {
                        if (key == "StripTrackBox") { Cover(43, 6, 16, CoverB); Say("Ранкове світло", 64, 8, 9); return; }
                        Icon("\uE767", 48, 14, 10); Box(60, 12.5, 88, 3, 1.5, Faint); Box(60, 12.5, 30 + 40 * S(0.2, 1.6, Loop(3.6)), 3, 1.5, White);
                    });
                });
                break;
            }
            case "LiquidIslandBox":
                if (on) { dc.DrawGeometry(Black, RimPen, LiquidEdge.Outline(PillBox, 12, 5, Wave)); Cover(56, 10, 16); Say("Нічне місто", 77, 12, 8.5); Bars(130, 18); }
                else Pill();
                break;
            case "ExpandOnTrackChange":
            {
                var k = on ? Swing(1.4) : 0;
                if (k < 0.02) { Pill(Loop(4) < 0.2 || !on && Loop(4) > 2 ? "Нічне місто" : "Ранок", Loop(4) > 2 ? CoverA : CoverB); break; }
                var r = new Rect(50 - 36 * k, 6, 100 + 72 * k, 24 + 66 * k);
                Clipped(r, 12 + 4 * k, () => Media(cover: () => Cover(24, 15, 30, CoverB), title: () => { Say("Ранок", 62, 16); Say("Другий гурт", 62, 30, 8, Dim); }));
                break;
            }
            case "StayOpenBox":
            {
                x = Loop(4);
                double h = 90 - 42 * S(0.8, 1.1, x), k = on ? 0 : S(1.5, 1.9, x);
                if (k > 0.98) Pill(bars: false);
                else Clipped(new Rect(14 + 36 * k, 6, 172 - 72 * k, h - (h - 24) * k), 14, () => { Box(0, 0, 200, 104, 0, Black); Faded(1 - k * 2, () => { Files(24, 14, x < 0.8 ? 8 : 4, 30, 38); }); });
                Cursor(120, on && x > 2.4 ? 74 - 40 * S(2.4, 3, x) : 74);
                break;
            }
            case "TabIconsBox":
                Island(Card);
                if (on) { Tabs(5, 0); Files(30, 46, 4); break; }
                Box(20, 12, 160, 17, 8.5, B("#1FFFFFFF")); Box(21, 13, 34, 15, 7.5, Tab);
                x = 25;
                foreach (var s in new[] { "Медіа", "Полиця", "Буфер", "Віджети" }) { Say(s, x, 15.5, 8); x += F(s, 8, White, Text1).Width + 13; }
                Files(30, 46, 4);
                break;
            case "TabSlideBox":
            {
                var k = on ? Swing(0.9) : Loop(3) < 1.5 ? 1 : 0;
                Island(Card);
                Tabs(5, k);
                Clipped(Card, 16, () => { dc.PushTransform(new TranslateTransform(-172 * k, 0)); Cover(28, 42, 40); Say("Нічне місто", 78, 50); Files(204, 46, 4); dc.Pop(); });
                break;
            }
            case "HideOffTabsBox": Island(Card); Tabs(on ? 3 : 5, 0); Files(30, 46, 4); break;
            case "LookBox":
                if (value == "Cover") Media(Grad("#8A3FD1", "#C2543C", 30 + 25 * Math.Sin(t)));
                else if (value == "Tint") Media(TintA);
                else if (value == "Glass")
                {
                    foreach (var (c, i) in new[] { "#FF5A36", "#2F80FF", "#FFD400", "#18B36B" }.Select((c, i) => (c, i))) Box(i * 50, 0, 50, 104, 0, B(c));
                    var g = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
                    foreach (var (c, o) in new[] { ("#7A2B1A", 0.0), ("#7A2B1A", 0.12), ("#173F80", 0.3), ("#173F80", 0.42), ("#7A6600", 0.6), ("#7A6600", 0.7), ("#0C5733", 0.9) }) g.GradientStops.Add(new((Color)ColorConverter.ConvertFromString(c), o));
                    Media(g, accent: White);
                }
                else Media();
                break;
            case "AnimatedBackground": Media(Grad("#00A66BFF", "#99702FC0", on ? t * 70 % 360 : 20)); break;
            case "AccentFromCover": Media(accent: on ? Purple : White); break;
            case "BeatPulse": dc.PushOpacity(1); Media(TintA); if (on) Box(14, 6, 172, 90, 16, new SolidColorBrush(Color.FromArgb((byte)(80 * Wave.Beat), 0xC0, 0x80, 0xFF))); dc.Pop(); break;
            case "PauseShrink":
            {
                var k = Swing(); // 1 — пауза
                Media(playing: k < 0.5, cover: () => { var s = on ? 1 - 0.22 * k : 1; Scaled(s, s, 39, 30, () => Cover(24, 15, 30)); });
                break;
            }
            case "ButtonSpringBox":
            {
                x = Loop(2.4);
                double press = x < 1.2 ? x : x - 1.2, s = on ? 1 - 0.25 * Math.Exp(-7 * press) * Math.Cos(11 * press) : 1, k = S(0, on ? 0.22 : 0.01, press), tri = x < 1.2 ? k : 1 - k;
                Media(next: on ? 9 * Math.Exp(-6 * press) * Math.Cos(9 * press) : 0, play: () => Scaled(s, s, 100, 79, () =>
                {
                    // Дві риски перетікають у трикутник
                    Point M(double ax, double ay, double bx, double by) => new(ax + (bx - ax) * tri, ay + (by - ay) * tri);
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(M(94, 72, 95, 71), true, true); c.PolyLineTo([M(98, 72, 101, 75), M(98, 86, 101, 83), M(94, 86, 95, 87)], true, true);
                        c.BeginFigure(M(102, 72, 101, 75), true, true); c.PolyLineTo([M(106, 72, 108, 79), M(106, 86, 108, 79), M(102, 86, 101, 83)], true, true);
                    }
                    dc.DrawGeometry(White, null, g);
                }));
                break;
            }
            case "TitleRollBox":
            {
                x = Loop(4);
                double at = x < 2 ? x : x - 2, k = on ? S(0, 0.45, at) : 1;
                var (old, now) = x < 2 ? ("Нічне місто", "Ранкове світло") : ("Ранкове світло", "Нічне місто");
                Media(title: () => { Clipped(new Rect(60, 15, 100, 15), 0, () => { if (k < 1) Say(old, 62, 16 - 15 * k); Say(now, 62, 16 + 15 * (1 - k)); }); Say("Перший гурт", 62, 30, 8, Dim); });
                break;
            }
            case "CoverFlyBox":
            {
                var k = Swing(0.9);
                var r = new Rect(50 - 36 * k, 6, 100 + 72 * k, 24 + 66 * k);
                Clipped(r, 12 + 4 * k, () =>
                {
                    Box(0, 0, 200, 104, 0, Black);
                    Faded(k * 2 - 1, () => Media(cover: on ? () => { } : null));
                    Faded(1 - k * 2, () => { if (!on) Cover(56, 10, 16); Say("Нічне місто", 77, 12, 8.5); });
                    if (on) Cover(56 - 32 * k, 10 + 5 * k, 16 + 14 * k);
                });
                break;
            }
            case "CoverFlipBox":
            {
                x = Loop(4);
                double at = x < 2 ? x : x - 2, k = on ? S(0, 0.6, at) : 1;
                Media(cover: () => Turned(k * Math.PI, 39, 30, 30, () => Cover(24, 15, 30, k < 0.5 == x < 2 ? CoverA : CoverB)));
                break;
            }
            case "LiveBarBox": Media(wave: on); break;
            case "DropFallBox":
            {
                x = Loop(2.6);
                var k = S(0.5, on ? 1.15 : 0.51, x);
                Island(new Rect(14, 6, 172, 62 + (on ? 6 * Math.Exp(-5 * Math.Max(0, x - 1.1)) * Math.Sin(12 * Math.Max(0, x - 1.1)) : 0)));
                Files(28, 20, 2, 30, 38);
                double s = on ? 1 - 0.1 * Math.Sin(Math.PI * k) : 1;
                Scaled(s, on ? 2 - s : 1, 119, 35, () => Cover(104 + 30 * (1 - k), 20 + 58 * (1 - k), 30));
                if (x < 0.6) Cursor(155, 94);
                break;
            }
            case "ShowTimes": Media(times: on); break;
            case "ShowButtons": Media(buttons: on); break;
            case "ShuffleRepeat": Media(extra: on); break;
            case "MarqueeBox":
            {
                const string longName = "Дуже довга назва пісні, що не вміщується";
                var w = F(longName, 10, White, Text1).Width + 20;
                Media(title: () =>
                {
                    if (on) Clipped(new Rect(62, 14, 96, 16), 0, () => { Say(longName, 62 - t * 22 % w, 16); Say(longName, 62 + w - t * 22 % w, 16); });
                    else Say("Дуже довга наз…", 62, 16);
                    Say("Перший гурт", 62, 30, 8, Dim);
                });
                break;
            }
            case "PillEqualizer": Pill(bars: on); if (!on) Icon("\uE769", 137, 18, 9); break;
            case "LyricsInPill": Pill(on ? "Місто мріє" : "Нічне місто"); break;
            case "LyricWave" or "KaraokeWords":
            {
                Island(Card);
                Say("Попередній рядок", 28, 18, 9, Faint);
                Say("Наступний рядок", 28, 70, 9, Faint);
                x = Loop(3) / 2.6;
                Say("Місто сьогодні не спить", 28, 42, 12, on ? Dim : White);
                if (!on) break;
                var full = F("Місто сьогодні не спить", 12, White, Text1).Width;
                var parts = new[] { "Місто ", "Місто сьогодні ", "Місто сьогодні не ", "Місто сьогодні не спить" };
                var w = key == "KaraokeWords" ? F(parts[Math.Clamp((int)(x * 4), 0, 3)], 12, White, Text1).WidthIncludingTrailingWhitespace : full * Math.Min(1, x);
                Clipped(new Rect(28, 40, w, 20), 0, () => Say("Місто сьогодні не спить", 28, 42, 12));
                break;
            }
            case "ShelfMotionBox":
            {
                var k = on ? Swing(1) : Loop(3.2) < 1.6 ? 1 : 0;
                Island(new Rect(14, 6, 172, 48 + 42 * k));
                if (k < 0.99) Faded(1 - 3 * k, () => Stack(26, 14));
                if (k > 0.01) Faded(k * 3, () => Scaled(0.25 + 0.75 * k, 0.25 + 0.75 * k, 28, 16, () => Files(28, 16, 8, 32, 37)));
                break;
            }
            case "StackGridBox":
                Island(new Rect(14, 6, 172, on ? 90 : 52));
                if (!on) { Files(26, 16, 4, 32, 40); break; }
                Files(28, 16, 8, 32, 37);
                foreach (var i in new[] { 0, 2, 5 })
                {
                    double cx = 28 + i % 4 * 37, cy = 16 + i / 4 * 37;
                    dc.DrawRoundedRectangle(null, PurplePen, new Rect(cx, cy, 32, 32), 7, 7);
                    dc.DrawEllipse(Purple, null, new(cx + 25, cy + 25), 5, 5); Icon("\uE73E", cx + 25, cy + 25, 6);
                }
                break;
            case "TipsBox":
            {
                var k = Swing(1.4, 0.3);
                Island(Card);
                Files(28, 20, 4, 30, 38);
                if (on) Faded(k, () => { Box(62, 62 + 4 * (1 - k), 108, 28, 9, B("#FF2B2B33"), P(Faint, 1)); Say("Фото з пари.jpg", 71, 65 + 4 * (1 - k), 8.5); Say("2 клацання — відкрити", 71, 76 + 4 * (1 - k), 7.5, Dim); });
                Cursor(52, 42);
                break;
            }
            case "SettingsLookBox":
                Box(22, 10, 156, 90, 8, B("#FF0C0C0F"));
                for (var i = 0; i < 3; i++) dc.DrawEllipse(Back, null, new(148 + 10 * i, 19), 3, 3);
                if (value == "Tiles")
                {
                    for (var i = 0; i < 5; i++) Box(28, 28 + 13 * i, 11, 10, 3.5, i == 0 ? White : Faint);
                    for (var i = 0; i < 6; i++) { double tx = 47 + i % 3 * 43, ty = 28 + i / 3 * 34; Box(tx, ty, 39, 30, 6, B("#FF232329"), i == (int)Loop(6) ? P(Purple, 1.4) : null); Box(tx + 4, ty + 4, 31, 14, 3, i % 2 == 0 ? CoverA : CoverB); Box(tx + 4, ty + 22, 20, 3, 1.5, Dim); }
                }
                else
                    for (var i = 0; i < 5; i++) { Box(28, 28 + 13 * i, 32, 10, 3.5, i == 0 ? Back : Faint); Box(66, 28 + 13 * i, 105, 11, 3, B("#FF232329")); Box(71, 32 + 13 * i, 40, 3, 1.5, Dim); Box(155, 31 + 13 * i, 11, 5, 2.5, i == 2 ? Back : Green); }
                break;
            case "ShelfHoverBox":
            {
                var k = Swing(1.2, 0.35);
                Island(Card);
                dc.PushTransform(new ScaleTransform(1.35, 1.35, 66, 22));
                var c = new Point(66, 41);
                void At(double angle, double dx, Brush b) { dc.PushTransform(new TranslateTransform(dx, 0)); dc.PushTransform(new RotateTransform(angle, c.X, c.Y)); Box(c.X - 14, c.Y - 14, 28, 28, 7, b); dc.Pop(); dc.Pop(); }
                void Buttons(double y, double gap) { foreach (var (g, s) in new[] { ("\uE718", -1), ("\uE711", 1) }) { dc.DrawEllipse(Back, null, new(c.X + s * gap, y), 6.5, 6.5); Icon(g, c.X + s * gap, y, 6.5); } }
                var fan = value == "Fan" ? k : 0;
                var big = value == "Focus" ? 1 + 0.18 * k : 1;
                Scaled(big, big, c.X, c.Y, () =>
                {
                    At(10 + 9 * fan, 12 * fan, fan > 0.05 ? CoverB : Back);
                    At(-7 - 12 * fan, -12 * fan, fan > 0.05 ? TintB : Back);
                    Cover(c.X - 14, c.Y - 14 - (value == "Focus" ? 0 : 3 * k), 28);
                });
                Faded(value is "Fan" or "Buttons" ? 1 - k : 1, () => Say("16 файлів", c.X - 19, 61 + 3 * (big - 1) * 10, 8));
                if (value is "Fan" or "Buttons") Faded(k, () => Buttons(67 + 5 * (1 - k), 8));
                if (value == "Focus") Faded(k, () => { dc.DrawEllipse(Back, null, new(c.X - 17, c.Y - 17), 6, 6); Icon("\uE712", c.X - 17, c.Y - 17, 7); });
                if (value == "Photo") Faded(k, () => { Clipped(new Rect(c.X - 14, c.Y - 17, 28, 28), 7, () => Box(c.X - 14, c.Y - 1, 28, 13, 0, B("#A6000000"))); Icon("\uE718", c.X - 6, c.Y + 5, 7); Icon("\uE711", c.X + 6, c.Y + 5, 7); });
                Faded(value == "Focus" ? 1 - 0.65 * k : 1, () => { Cover(102, 27, 28, CoverB); Say("Фото", 107, 61, 8); });
                dc.Pop();
                Cursor(78 + 30 * (1 - k), 62 + 28 * (1 - k));
                break;
            }
            case "ShelfChipBox":
                Pill(on ? "Ніч…" : "Нічне місто");
                if (on) { Box(105, 12, 22, 12, 6, Faint); Icon("\uE7B8", 111, 18, 7); Say("16", 116, 12.5, 7.5); }
                break;
            case "ClipMotionBox":
            {
                x = Loop(3.4);
                double gone = S(0.6, on ? 0.9 : 0.61, x), close = S(on ? 0.7 : 0.6, on ? 1.05 : 0.61, x), back = S(2.2, on ? 2.6 : 2.21, x);
                Island(Card);
                void Line(double y, string s, Brush b, double dx = 0) { Box(24 + dx, y, 14, 14, 4, b); Say(s, 44 + dx, y + 1, 9); }
                Clipped(Card, 16, () =>
                {
                    Line(14 + 20 * back, "Зустріч у четвер", CoverB);
                    if (gone < 1) Faded(1 - gone, () => Line(34, "Старий запис", Back, -60 * gone));
                    Line(54 - 20 * close + 20 * back, "Посилання", CoverA);
                    Line(74 - 20 * close + 20 * back, "Фото з пари", TintB);
                    if (back > 0) Faded(back, () => Line(14 - 16 * (1 - back), "Новий запис", Green));
                });
                break;
            }
            case "SearchBox":
            {
                Browser();
                if (!on) break;
                x = Loop(4.2);
                const string Word = "теле";
                var typed = Word[..Math.Clamp((int)((x - 0.5) / 0.22), 0, 4)];
                var open = S(1.5, 1.7, x);
                Box(30, 20, 140, 22 + 52 * open, 8, Black, RimPen);
                Icon("\uE721", 42, 31, 9, Dim);
                Say(typed.Length > 0 ? typed : "Пошук", 52, 24.5, 10, typed.Length > 0 ? White : Dim);
                if (open < 1) break;
                Box(34, 43, 132, 14, 4, B("#0A84FF"));
                foreach (var (n, name, b) in new[] { (0, "Telegram", CoverB), (1, "Телефони.xlsx", Green), (2, "Телепорт.mp3", CoverA) }) { Box(38, 45 + 9.8 * n * 1.02, n == 0 ? 10 : 8, n == 0 ? 10 : 8, 3, b); Say(name, 53, 44 + 10 * n + (n > 0 ? 2.5 : 0), n == 0 ? 8.5 : 7); }
                break;
            }
            case "SearchLookBox":
            {
                Browser();
                (string, Brush)[] found = [("Telegram", CoverB), ("Телефони.xlsx", Green), ("Телепорт.mp3", CoverA), ("Телевізор.png", TintB)];
                var pick = (int)(Loop(4.8) / 1.2);
                if (value == "Tiles")
                {
                    Box(26, 12, 148, 82, 8, B("#EE1C1C20"), RimPen);
                    Icon("\uE721", 38, 22, 8, Dim); Say("теле", 47, 15.5, 9);
                    for (var n = 0; n < 8; n++)
                    {
                        double px = 30 + 35 * (n % 4), py = 32 + 30 * (n / 4);
                        if (n == pick) Box(px, py, 34, 28, 6, B("#0A84FF"));
                        Box(px + 9.5, py + 3, 15, 15, 4, found[n % 4].Item2);
                        Box(px + 7, py + 21, 20, 2.5, 1.2, Faint);
                    }
                    break;
                }
                var (left, top, wide, row, back, chosen) = value switch
                {
                    "Island" => (40.0, 4.0, 120.0, 15.0, Black, Faint),
                    "Compact" => (55.0, 20.0, 90.0, 10.5, B("#EE1C1C20"), B("#0A84FF")),
                    _ => (30.0, 14.0, 140.0, 15.0, B("#B3303038"), B("#0A84FF")),
                };
                var line = value == "Compact" ? 14 : 19;
                Box(left, top, wide, line + 4 * row + 5, value == "Island" ? 14 : 7, back, RimPen);
                Icon("\uE721", left + 11, top + line / 2.0, 8, Dim); Say("теле", left + 20, top + line / 2.0 - 6.2, 9);
                for (var n = 0; n < 4; n++)
                {
                    var at = top + line + 2 + n * row;
                    if (n == pick) Box(left + 4, at, wide - 8, row - 1, value == "Island" ? 6 : 3.5, chosen);
                    var side = row - 6;
                    Box(left + 8, at + 2.5, side, side, 2.5, found[n].Item2);
                    Say(found[n].Item1, left + 12 + side, at + (row - 1) / 2 - 5, 7);
                }
                break;
            }
            case "ShotsBox":
            {
                Browser();
                if (!on) break;
                x = Loop(4.6);
                double cut = S(0.4, 1.2, x), arrow = S(1.6, 2.2, x), done = S(3.4, 3.7, x);
                double w = 96 * cut, h = 46 * cut;
                var shade = B("#8C000000");
                Faded(1 - done, () =>
                {
                    Box(0, 0, 200, 22, 0, shade); Box(0, 22 + h, 200, 82 - h, 0, shade); Box(0, 22, 40, h, 0, shade); Box(40 + w, 22, 160 - w, h, 0, shade);
                    if (cut <= 0) return;
                    dc.DrawRectangle(null, P(White, 1), new Rect(40, 22, w, h));
                    if (cut < 1) return;
                    if (arrow > 0) { var pen = P(B("#FF3B30"), 2.4); Point a = new(58, 58), b = new(58 + 52 * arrow, 58 - 22 * arrow); dc.DrawLine(pen, a, b); dc.DrawLine(pen, b, b + new Vector(-8, -1)); dc.DrawLine(pen, b, b + new Vector(-3, 7)); }
                    Box(66, 74, 84, 17, 6, Black, RimPen);
                    foreach (var (n, g) in new[] { (0, "\uE70F"), (1, "\uE7E6"), (2, "\uE8D2"), (3, "\uE8C8"), (4, "\uE74E") }) Icon(g, 76 + 16 * n, 82.5, 8, n == 3 && x > 2.8 ? B("#0A84FF") : White);
                });
                if (done > 0) Faded(Math.Min(done, 4.6 - x < 0.3 ? (4.6 - x) / 0.3 : 1), () => { Box(66, 40, 68, 20, 10, Black, RimPen); Say("Скопійовано", 73, 43.5, 9); });
                else Cursor(cut < 1 ? 40 + w : x > 2.4 ? 124 : 58 + 52 * arrow, cut < 1 ? 22 + h : x > 2.4 ? 84 : 58 - 22 * arrow);
                break;
            }
            case "ShotTextBox":
            {
                x = Loop(4.2);
                double scan = S(0.6, 1.8, x), done = S(2.0, 2.3, x) * (1 - S(3.8, 4.1, x));
                Box(30, 14, 140, 40, 6, B("#3A5F7D"));
                Say("Привіт, світе!", 48, 25, 12);
                var frame = P(White, 1.6);
                foreach (var (cx, sx) in new[] { (26.0, 1), (174.0, -1) }) foreach (var (cy, sy) in new[] { (10.0, 1), (58.0, -1) }) { dc.DrawLine(frame, new(cx, cy), new(cx + 9 * sx, cy)); dc.DrawLine(frame, new(cx, cy), new(cx, cy + 9 * sy)); }
                if (!on) break;
                if (scan is > 0 and < 1) dc.DrawLine(P(B("#30D158"), 2), new(30 + 140 * scan, 12), new(30 + 140 * scan, 56));
                if (done > 0) Faded(done, () => { Box(34, 68, 132, 22, 11, Black, RimPen); Say("Привіт, світе!  ✓", 56, 73, 10); });
                break;
            }
            case "UpdateNewsBox":
            {
                Browser();
                x = Loop(4.6);
                var up = S(0.5, 0.95, x) * (1 - S(4.0, 4.3, x));
                if (!on || up <= 0) break;
                var top = 104 - 84 * up;
                Box(98, top, 94, 76, 8, Black, RimPen);
                Say("Що нового", 106, top + 7, 9.5);
                foreach (var (n, color, wide) in new[] { (0, "#30D158", 62), (1, "#0A84FF", 48), (2, "#FF9F0A", 56) }) { Box(106, top + 25 + 10 * n, 6, 6, 2, B(color)); Box(116, top + 26.5 + 10 * n, wide, 3, 1.5, Tab); }
                Box(152, top + 58, 32, 11, 4, B("#0A84FF"));
                break;
            }
            case "ClipMultiBox":
            {
                x = Loop(4.4);
                var at = 2 * S(1.1, 1.5, x) - 2 * S(4.0, 4.3, x); // мишка: рядок 0, клік, рядок 2, клік
                int[] order = [x is > 0.6 and < 3.9 ? 1 : 0, 0, x is > 1.9 and < 3.9 ? 2 : 0];
                Island(Card);
                Clipped(Card, 16, () =>
                {
                    foreach (var (n, name, b) in new[] { (0, "Зустріч у четвер", CoverB), (1, "Посилання", CoverA), (2, "Адреса: Київ", TintB) })
                    {
                        Box(23, 14 + 19 * n, 13, 13, 4, b); Say(name, 44, 14.5 + 19 * n, 9);
                        if (on && order[n] > 0) { dc.DrawEllipse(B("#0A84FF"), P(White, 0.8), new(36, 26 + 19 * n), 5, 5); Say($"{order[n]}", 33.8, 20.8 + 19 * n, 7.5); }
                    }
                    if (!on || order[0] == 0) return;
                    Box(108, 74, 72, 16, 6, B("#0A84FF")); Say($"Вставити {order.Max()}", 118, 75.5, 9);
                });
                Cursor(30, 20 + 19 * at);
                break;
            }
            case "ClipPreviewBox":
            {
                x = Loop(4.8);
                var at = S(1.2, 1.5, x) + S(2.8, 3.1, x) - 2 * S(4.4, 4.7, x); // мишка: рядок 0 → 1 → 2 → 0
                var row = (int)Math.Round(at);
                Island(Card);
                Clipped(Card, 16, () =>
                {
                    Box(19, 11 + 15 * row, 162, 14, 4, B("#0A84FF"));
                    foreach (var (n, name, b) in new[] { (0, "Знімок екрана", CoverA), (1, "Фото з пари", TintB), (2, "Зустріч у четвер", Back) }) { Box(23, 13 + 15 * n, 10, 10, 3, b); Say(name, 38, 12.5 + 15 * n, 8.5); }
                    if (on)
                    {
                        Box(14, 58, 172, 0.8, 0, Faint);
                        if (row == 2) Say("Зустріч у четвер о 14:00", 23, 68, 8.5); else Box(23, 63, 48, 28, 4, row == 0 ? CoverA : TintB);
                    }
                    else { Box(23, 58, 10, 10, 3, CoverB); Say("Посилання", 38, 57.5, 8.5); Box(23, 73, 10, 10, 3, Back); Say("Адреса", 38, 72.5, 8.5); }
                });
                Cursor(140, 15 + 15 * at);
                break;
            }
            case "TransferGlowBox":
            {
                var part = Math.Min(1, Loop(3.4) / 2.4);
                Island(PillBox, 12); Icon(part < 1 ? "\uE8EA" : "\uE73E", 64, 18, 10, part < 1 ? White : Green); Say(part < 1 ? $"Отримую {part * 100:0}%" : "Готово", 75, 12, 8.5);
                if (on) dc.DrawGeometry(null, GreenPen, LiquidEdge.Trace(PillBox, 12, part));
                break;
            }
            case "TransferPopBox":
            {
                x = Loop(2.8) - 0.9; // 0 — файл прийшов
                double Hop(double small, double big) => x <= 0 || x > 0.86 ? 1 : x < 0.17 ? 1 + (small - 1) * S(0, 0.17, x) : x < 0.36 ? small + (big - small) * S(0.17, 0.36, x) : 1 + (big - 1) * Math.Exp(-7 * (x - 0.36)) * Math.Cos(17 * (x - 0.36));
                Scaled(on ? Hop(0.74, 1.17) : 1, on ? Hop(0.86, 1.12) : 1, 100, 18, () =>
                {
                    Island(PillBox, 12);
                    Icon(x < 0.17 ? "\uE8EA" : "\uE73E", 64, 18, 10, x < 0.17 ? White : Green);
                    Say(x < 0.17 ? "Отримую…" : "Отримано", 75, 12, 8.5);
                });
                break;
            }
            case "LiveLogoBox":
            {
                // Виступи один за одним, наприкінці — сон
                x = Loop(15);
                LogoFace.Act act = LogoFace.Act.None;
                foreach (var (from, a) in new[] { (0.4, LogoFace.Act.Wink), (2.2, LogoFace.Act.Surprise), (4.5, LogoFace.Act.Laugh), (6.8, LogoFace.Act.Yawn), (10.6, LogoFace.Act.Sleep) })
                    if (on && x >= from && x < from + LogoFace.Length(a)) (act, x) = (a, x - from);
                dc.PushTransform(new TranslateTransform(66, 18));
                LogoFace.Draw(dc, 68, LogoFace.At(act, x, LogoFace.Rest));
                dc.Pop();
                break;
            }
            case "TimerOutlineBox":
            {
                var left = 1 - Loop(5) / 5;
                Island(PillBox, 12); Icon("\uE916", 64, 18, 10); Say($"{(int)(left * 25)}:{(int)(left * 25 * 60) % 60:00}", 76, 12, 8.5);
                if (on) dc.DrawGeometry(null, PurplePen, LiquidEdge.Trace(PillBox, 12, left));
                break;
            }
            case "WeatherMotionBox":
            {
                Island(Card); Clipped(new Rect(22, 14, 156, 74), 12, () =>
                {
                    Box(22, 14, 156, 74, 0, Sky);
                    var drift = on ? 5 * Math.Sin(t) : 0;
                    for (var i = 0; i < 22; i++)
                    {
                        double rx = 100 + i * 37 % 80, ry = 40 + (i * i * 17 % 50 + (on ? t * 75 : 0)) % 50;
                        dc.DrawLine(RainPen, new(rx, ry), new(rx - 1.5, ry + 6));
                    }
                    dc.DrawEllipse(Cloud, null, new(128 + drift, 32), 16, 9); dc.DrawEllipse(Cloud, null, new(146 + drift, 30), 18, 12); dc.DrawEllipse(Cloud, null, new(160 + drift, 34), 12, 7);
                    Say("+12°", 32, 22, 20); Say("Дощ", 33, 50, 9);
                });
                break;
            }
        }
    }
}
