using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Musisland;

enum ShotTool { None, Pen, Line, Arrow, Box, Marker, Text, Blur }

/// <summary>Одна позначка поверх знімка, у координатах вікна.</summary>
sealed record ShotMark(ShotTool Tool, Color Color, double Size, List<Point> Points, string Text = ""); // для Blur у Text — вид: Blur, Pixels, Black, White

/// <summary>Завмерлий екран одного монітора: вибір ділянки, позначки, панель дій.</summary>
sealed class ShotWindow : Window
{
    sealed class Layer(Action<DrawingContext> draw) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => draw(dc);
    }

    readonly MainWindow _owner;
    readonly BitmapSource _shot;
    readonly System.Drawing.Rectangle _bounds;
    readonly double _k;
    readonly Layer _ink, _shade;
    readonly Canvas _ui = new();
    readonly Border _bar, _hint, _size, _tip;
    readonly List<ShotMark> _marks = [];
    readonly Dictionary<ShotTool, Border> _tools = [];
    readonly List<Border> _dots = [], _covers = [];
    readonly StackPanel _dotRow = new() { Orientation = Orientation.Horizontal }, _coverRow = new() { Orientation = Orientation.Horizontal };
    Rect _sel = Rect.Empty, _from;
    Point _down;
    ShotEdge _edge;
    bool _selecting, _drawing;
    ShotTool _tool;
    double _width = 3;
    Color _color = Palette[0];
    TextBox? _typing;
    BitmapSource? _coarse;

    public readonly string Device;
    static readonly Color[] Palette = [Color.FromRgb(0xFF, 0x3B, 0x30), Color.FromRgb(0xFF, 0xCC, 0x00), Color.FromRgb(0x30, 0xD1, 0x58), Color.FromRgb(0x0A, 0x84, 0xFF), Colors.White, Colors.Black];
    static readonly Brush Panel = Theme.Brush("#F5101012"), Rim = Theme.Brush("#33FFFFFF"), Blue = Theme.Brush("#0A84FF"), Dark = Theme.Brush("#8C000000"), Hover = Theme.Brush("#24FFFFFF"), Quiet = Theme.Brush("#B3FFFFFF");
    static readonly FontFamily Icons = new("Segoe Fluent Icons"), Words = new("Segoe UI Variable Text, Segoe UI");
    const double Reach = 7;

    public ShotWindow(MainWindow owner, System.Windows.Forms.Screen screen, BitmapSource shot)
    {
        (_owner, _shot, _bounds, Device) = (owner, shot, screen.Bounds, screen.DeviceName);
        _k = MainWindow.MonitorScale(screen);
        Title = "Знімок ORBIT";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        FontFamily = Words;
        Cursor = Cursors.Cross;
        var image = new Image { Source = shot, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        _ink = new Layer(DrawInk);
        _shade = new Layer(DrawShade);
        _bar = Pill(BuildBar(), 14, new Thickness(6));
        _hint = Pill(new TextBlock { Text = "Виділіть ділянку мишкою      ↵  увесь екран      Esc  закрити", Foreground = Brushes.White, FontSize = 13 }, 17, new Thickness(18, 8, 18, 9));
        _size = Pill(new TextBlock { Foreground = Brushes.White, FontSize = 12 }, 8, new Thickness(8, 3, 8, 4));
        _tip = Pill(new TextBlock { Foreground = Brushes.White, FontSize = 12 }, 8, new Thickness(9, 4, 9, 5));
        foreach (var p in new[] { _hint, _size, _tip }) p.IsHitTestVisible = false;
        foreach (var p in new[] { _bar, _size, _tip, _hint }) { p.Visibility = Visibility.Collapsed; _ui.Children.Add(p); }
        _bar.Cursor = Cursors.Arrow;
        _bar.MouseLeftButtonDown += (_, e) => e.Handled = true; // клік між кнопками не починає новий вибір
        Content = new Grid { Background = Brushes.Transparent, Children = { image, _ink, _shade, _ui } };
        PreviewKeyDown += Keys;
        MouseWheel += (_, e) => { if (!_bar.IsVisible || _tool == ShotTool.Blur) return; _width = Math.Clamp(_width + Math.Sign(e.Delta), 1, 20); Tip($"Товщина {_width:0}", _bar); };
        SizeChanged += (_, _) => Place();
    }

    static Border Pill(UIElement child, double radius, Thickness pad) => new() { Child = child, CornerRadius = new CornerRadius(radius), Padding = pad, Background = Panel, BorderBrush = Rim, BorderThickness = new Thickness(1) };

    /// <summary>Пікселі екрана як є.</summary>
    public static BitmapSource Grab(System.Drawing.Rectangle b)
    {
        using var bmp = new System.Drawing.Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, default, b.Size);
        var d = bmp.LockBits(new(default, b.Size), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
        try
        {
            var s = BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Bgr32, null, d.Scan0, d.Stride * b.Height, d.Stride);
            s.Freeze();
            return s;
        }
        finally { bmp.UnlockBits(d); }
    }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr to, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    public void Open(bool first)
    {
        var h = new WindowInteropHelper(this).EnsureHandle();
        int on = 1;
        DwmSetWindowAttribute(h, 3, ref on, sizeof(int)); // без анімації появи: екран має завмерти одразу
        ShowActivated = first;
        void Fit() => SetWindowPos(h, -1, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, 0x0010);
        Fit();
        Show();
        Fit(); // на моніторі з іншим масштабом перший раз розмір перераховується
        // Без одного пікселя в куті: вікно, що суцільно накриває екран, змушує браузери й плеєри під ним вважати себе схованими.
        // Вони перестають малювати, і після закриття екран блимає чорним
        var shape = CreateRectRgn(0, 0, _bounds.Width, _bounds.Height);
        var corner = CreateRectRgn(_bounds.Width - 1, _bounds.Height - 1, _bounds.Width, _bounds.Height);
        CombineRgn(shape, shape, corner, 4); // RGN_DIFF
        DeleteObject(corner);
        SetWindowRgn(h, shape, false); // далі форма належить Windows
        if (first) { Activate(); Focus(); _hint.Visibility = Visibility.Visible; }
        if (SystemParameters.ClientAreaAnimation) _shade.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
    }

    Size Room => new(ActualWidth, ActualHeight);

    // ---------- малювання ----------

    void DrawShade(DrawingContext dc)
    {
        var all = new Rect(Room);
        if (_sel.IsEmpty) { dc.DrawRectangle(Dark, null, all); return; }
        dc.DrawRectangle(Dark, null, new Rect(0, 0, all.Width, _sel.Top));
        dc.DrawRectangle(Dark, null, new Rect(0, _sel.Bottom, all.Width, Math.Max(0, all.Height - _sel.Bottom)));
        dc.DrawRectangle(Dark, null, new Rect(0, _sel.Top, _sel.Left, _sel.Height));
        dc.DrawRectangle(Dark, null, new Rect(_sel.Right, _sel.Top, Math.Max(0, all.Width - _sel.Right), _sel.Height));
        dc.DrawRectangle(null, new Pen(Brushes.White, 1), Rect.Inflate(_sel, 0.5, 0.5));
        if (_selecting) return;
        foreach (var x in new[] { _sel.Left, _sel.Left + _sel.Width / 2, _sel.Right })
            foreach (var y in new[] { _sel.Top, _sel.Top + _sel.Height / 2, _sel.Bottom })
                if (x != _sel.Left + _sel.Width / 2 || y != _sel.Top + _sel.Height / 2) dc.DrawEllipse(Brushes.White, new Pen(Blue, 1.5), new(x, y), 4, 4);
    }

    void DrawInk(DrawingContext dc)
    {
        if (_sel.IsEmpty) return;
        dc.PushClip(new RectangleGeometry(_sel));
        DrawMarks(dc, _marks);
        dc.Pop();
    }

    static double FontOf(double width) => 13 + width * 2.4;

    /// <summary>Приховане — завжди під рештою: воно ховає екран, а не стрілки й підписи.</summary>
    void DrawMarks(DrawingContext dc, List<ShotMark> marks) { foreach (var m in marks.OrderBy(m => m.Tool != ShotTool.Blur)) Draw(dc, m); }

    /// <summary>Прихована ділянка повністю закриває оригінал, тож у готовій картинці його вже немає.</summary>
    void Cover(DrawingContext dc, Rect r, string kind)
    {
        if (kind is "Black" or "White") { dc.DrawRectangle(kind == "Black" ? Brushes.Black : Brushes.White, null, r); return; }
        var cell = (int)Math.Round(24 * _k);
        _coarse ??= ShotMath.Coarse(_shot, cell);
        var g = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(g, kind == "Pixels" ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
        g.Children.Add(new ImageDrawing(_coarse, new Rect(0, 0, _coarse.PixelWidth * cell / _k, _coarse.PixelHeight * cell / _k)));
        dc.PushClip(new RectangleGeometry(r));
        dc.DrawDrawing(g);
        dc.Pop();
    }

    void Draw(DrawingContext dc, ShotMark m)
    {
        var brush = new SolidColorBrush(m.Tool == ShotTool.Marker ? Color.FromArgb(0x66, m.Color.R, m.Color.G, m.Color.B) : m.Color);
        var pen = new Pen(brush, m.Tool == ShotTool.Marker ? m.Size * 5 : m.Size) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        Point a = m.Points[0], b = m.Points[^1];
        switch (m.Tool)
        {
            case ShotTool.Pen or ShotTool.Marker:
                dc.DrawGeometry(null, pen, new PathGeometry([new PathFigure(a, [new PolyLineSegment(m.Points, true)], false)]));
                break;
            case ShotTool.Line: dc.DrawLine(pen, a, b); break;
            case ShotTool.Box: dc.DrawRectangle(null, pen, new Rect(a, b)); break;
            case ShotTool.Blur: Cover(dc, new Rect(a, b), m.Text); break;
            case ShotTool.Arrow:
                var d = b - a;
                if (d.Length < 1) break;
                d.Normalize();
                var (head, side) = (8 + m.Size * 2.6, new Vector(-d.Y, d.X));
                dc.DrawLine(pen, a, b - d * head * 0.8);
                dc.DrawGeometry(brush, null, new PathGeometry([new PathFigure(b, [new PolyLineSegment([b - d * head + side * head * 0.5, b - d * head - side * head * 0.5], false)], true)]));
                break;
            case ShotTool.Text:
                dc.DrawText(new FormattedText(m.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Words, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), FontOf(m.Size), brush, 1), a);
                break;
        }
    }

    /// <summary>Готова картинка: пікселі екрана без змін, поверх них — позначки. Без ink — лише приховане: його не має видно ніколи.</summary>
    internal BitmapSource Render(bool ink = true)
    {
        FinishText();
        var r = ShotMath.Pixels(_sel.IsEmpty ? new Rect(Room) : _sel, _k, _shot.PixelWidth, _shot.PixelHeight);
        BitmapSource cut = new CroppedBitmap(_shot, r);
        var marks = _marks.Where(m => ink || m.Tool == ShotTool.Blur).ToList();
        if (marks.Count > 0)
        {
            var v = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.NearestNeighbor);
            using (var dc = v.RenderOpen())
            {
                dc.DrawImage(cut, new Rect(0, 0, r.Width, r.Height));
                dc.PushTransform(new MatrixTransform(_k, 0, 0, _k, -r.X, -r.Y));
                DrawMarks(dc, marks);
            }
            var bmp = new RenderTargetBitmap(r.Width, r.Height, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            cut = new FormatConvertedBitmap(bmp, PixelFormats.Bgr32, null, 0);
        }
        cut.Freeze();
        return cut;
    }

    public static void Write(BitmapSource image, string file)
    {
        BitmapEncoder enc = Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" ? new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        using var f = File.Create(file);
        enc.Save(f);
    }

    // ---------- панель ----------

    UIElement BuildBar()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Tool(ShotTool t, string name, UIElement icon)
        {
            var b = Knob(icon, name, () => Use(_tool == t ? ShotTool.None : t));
            _tools[t] = b;
            row.Children.Add(b);
        }
        void Gap() => row.Children.Add(new Border { Width = 1, Height = 20, Background = Rim, Margin = new Thickness(6, 0, 6, 0) });
        Tool(ShotTool.Pen, "Олівець", Glyph("\uE70F"));
        Tool(ShotTool.Line, "Лінія", Drawn("M2,14 L14,2"));
        Tool(ShotTool.Arrow, "Стрілка", Drawn("M2,14 L14,2 M7,2 L14,2 L14,9"));
        Tool(ShotTool.Box, "Рамка", Drawn("M1.5,3 L14.5,3 L14.5,13 L1.5,13 Z"));
        Tool(ShotTool.Marker, "Маркер", Glyph("\uE7E6"));
        Tool(ShotTool.Text, "Текст", Glyph("\uE8D2"));
        var grain = Drawn("M3,3 h.01 M8,3 h.01 M13,3 h.01 M3,8 h.01 M8,8 h.01 M13,8 h.01 M3,13 h.01 M8,13 h.01 M13,13 h.01");
        grain.StrokeThickness = 3;
        Tool(ShotTool.Blur, "Приховати", grain);
        Gap();
        foreach (var c in Palette)
        {
            var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2), Padding = new Thickness(2), Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = c,
                Child = new Border { CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(c), BorderBrush = Rim, BorderThickness = new Thickness(1) } };
            System.Windows.Automation.AutomationProperties.SetName(dot, "Колір " + c);
            dot.MouseLeftButtonDown += (_, e) => { e.Handled = true; _color = c; if (_typing != null) _typing.Foreground = _typing.CaretBrush = new SolidColorBrush(c); MarkBar(); };
            _dots.Add(dot);
            _dotRow.Children.Add(dot);
        }
        // Види приховування стоять на місці кольорів: разом ті самі 132, тож панель під мишкою не їде
        foreach (var (kind, name) in new[] { ("Blur", "Розмиття"), ("Pixels", "Пікселі"), ("Black", "Чорне"), ("White", "Біле") })
        {
            var b = Knob(new Border { Width = 25, Height = 25, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(2), Padding = new Thickness(2), Child = new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(4), Background = Sample(kind), BorderBrush = Rim, BorderThickness = new Thickness(1) } },
                name, () => { Settings.Current.ShotCover = kind; Settings.Current.Save(); MarkBar(); });
            (b.Width, b.Tag) = (33, kind);
            _covers.Add(b);
            _coverRow.Children.Add(b);
        }
        row.Children.Add(new Grid { Children = { _dotRow, _coverRow }, VerticalAlignment = VerticalAlignment.Center });
        Gap();
        row.Children.Add(Knob(Glyph("\uE7A7"), "Скасувати позначку   Ctrl Z", Undo));
        row.Children.Add(Knob(Glyph("\uE8C8"), "Копіювати   Enter", Copy));
        if (TextPack.On) row.Children.Add(Knob(Drawn("M1,5 V1 H5 M11,1 H15 V5 M15,11 V15 H11 M5,15 H1 V11 M5,5 H11 M8,5 V11.5"), "Текст зі знімка   Ctrl T", CopyText));
        row.Children.Add(Knob(Glyph("\uE74E"), "Зберегти у файл   Ctrl S", Save));
        if (Settings.Current.ShelfOn) row.Children.Add(Knob(Glyph("\uE7B8"), "На полицю", ToShelf));
        row.Children.Add(Knob(Glyph("\uE8BB"), "Закрити   Esc", _owner.CloseShots));
        MarkBar();
        return row;
    }

    /// <summary>Зразок виду для кнопки.</summary>
    static Brush Sample(string kind)
    {
        if (kind == "Black") return Brushes.Black;
        if (kind == "White") return Brushes.White;
        if (kind == "Blur") return new LinearGradientBrush(Color.FromRgb(0xE8, 0xE8, 0xED), Color.FromRgb(0x48, 0x48, 0x4A), 45);
        var g = new DrawingGroup();
        byte[] tone = [0xE8, 0x8E, 0x5A, 0x6C, 0xD0, 0x9C, 0x48, 0x7A, 0xB8];
        for (var i = 0; i < 9; i++) g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(tone[i], tone[i], tone[i])), null, new RectangleGeometry(new Rect(i % 3, i / 3, 1, 1))));
        return new DrawingBrush(g);
    }

    static TextBlock Glyph(string s) => new() { Text = s, FontFamily = Icons, FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    static System.Windows.Shapes.Path Drawn(string data) => new() { Data = Geometry.Parse(data), Stroke = Brushes.White, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    Border Knob(UIElement icon, string name, Action action)
    {
        var b = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = icon };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.MouseEnter += (_, _) => { if (b.Background != Blue) b.Background = Hover; Tip(name, b); };
        b.MouseLeave += (_, _) => { if (b.Background != Blue) b.Background = Brushes.Transparent; _tip.Visibility = Visibility.Collapsed; };
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; action(); };
        return b;
    }

    void Tip(string text, FrameworkElement at)
    {
        ((TextBlock)_tip.Child).Text = text;
        _tip.Visibility = Visibility.Visible;
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var p = at.TranslatePoint(new Point(at.ActualWidth / 2, 0), _ui);
        var top = Canvas.GetTop(_bar);
        Canvas.SetLeft(_tip, Math.Clamp(p.X - _tip.DesiredSize.Width / 2, 0, Math.Max(0, ActualWidth - _tip.DesiredSize.Width)));
        // Нижче панелі, щоб не закривати знімок; біля краю екрана — вище
        Canvas.SetTop(_tip, top + _bar.ActualHeight + 6 + _tip.DesiredSize.Height <= ActualHeight ? top + _bar.ActualHeight + 6 : top - _tip.DesiredSize.Height - 6);
    }

    void Use(ShotTool t) { FinishText(); _tool = t; MarkBar(); }

    void MarkBar()
    {
        foreach (var (t, b) in _tools) b.Background = t == _tool ? Blue : Brushes.Transparent;
        foreach (var d in _dots) d.BorderBrush = (Color)d.Tag == _color ? Brushes.White : Brushes.Transparent;
        (_dotRow.Visibility, _coverRow.Visibility) = _tool == ShotTool.Blur ? (Visibility.Hidden, Visibility.Visible) : (Visibility.Visible, Visibility.Hidden);
        foreach (var c in _covers) ((Border)c.Child).BorderBrush = (string)c.Tag == Settings.Current.ShotCover ? Brushes.White : Brushes.Transparent;
    }

    /// <summary>Розставити все навколо ділянки.</summary>
    void Place()
    {
        _shade.InvalidateVisual();
        _ink.InvalidateVisual();
        var any = !_sel.IsEmpty;
        if (any) _hint.Visibility = Visibility.Collapsed;
        _hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_hint, (ActualWidth - _hint.DesiredSize.Width) / 2);
        Canvas.SetTop(_hint, 64);
        _size.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _bar.Visibility = any && !_selecting ? Visibility.Visible : Visibility.Collapsed;
        _tip.Visibility = Visibility.Collapsed;
        if (!any) return;
        var px = ShotMath.Pixels(_sel, _k, _shot.PixelWidth, _shot.PixelHeight);
        ((TextBlock)_size.Child).Text = $"{px.Width} × {px.Height}";
        _size.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_size, Math.Clamp(_sel.Left, 0, Math.Max(0, ActualWidth - _size.DesiredSize.Width)));
        Canvas.SetTop(_size, _sel.Top - _size.DesiredSize.Height - 6 is >= 0 and var y ? y : _sel.Top + 6);
        if (_selecting) return;
        _bar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var at = ShotMath.Bar(_sel, _bar.DesiredSize, Room);
        Canvas.SetLeft(_bar, at.X);
        Canvas.SetTop(_bar, at.Y);
    }

    // ---------- мишка ----------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!e.Handled) Press(e.GetPosition(this), e.ClickCount);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Move(e.GetPosition(this), e.LeftButton == MouseButtonState.Pressed);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Release();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (_sel.IsEmpty) _owner.CloseShots(); else Clear(); // спершу зняти вибір, тоді закрити
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); Release(); }

    internal void Press(Point p, int clicks = 1)
    {
        if (_typing != null) { FinishText(); return; }
        (_down, _from, _edge) = (p, _sel, ShotMath.Hit(_sel, p, Reach));
        if (_edge == ShotEdge.All && _tool != ShotTool.None)
        {
            if (_tool == ShotTool.Text) { _edge = ShotEdge.None; StartText(p); return; }
            _drawing = true;
            _marks.Add(new(_tool, _color, _width, [p], _tool == ShotTool.Blur ? Settings.Current.ShotCover : ""));
        }
        else if (_edge == ShotEdge.All && clicks == 2) { Copy(); return; }
        else if (_edge == ShotEdge.None)
        {
            if (!_sel.IsEmpty && _marks.Count > 0) return; // промах повз ділянку не має стирати намальоване
            _owner.ShotStarted(this);
            _selecting = true;
        }
        CaptureMouse();
    }

    internal void Move(Point p, bool pressed)
    {
        if (!pressed || !(_selecting || _drawing || _edge != ShotEdge.None))
        {
            Cursor = ShotMath.Hit(_sel, p, Reach) switch
            {
                ShotEdge.Left or ShotEdge.Right => Cursors.SizeWE, ShotEdge.Top or ShotEdge.Bottom => Cursors.SizeNS,
                ShotEdge.Left | ShotEdge.Top or ShotEdge.Right | ShotEdge.Bottom => Cursors.SizeNWSE, ShotEdge.Right | ShotEdge.Top or ShotEdge.Left | ShotEdge.Bottom => Cursors.SizeNESW,
                ShotEdge.All when _tool == ShotTool.None => Cursors.SizeAll, ShotEdge.All when _tool == ShotTool.Text => Cursors.IBeam, _ => Cursors.Cross,
            };
            return;
        }
        if (_drawing)
        {
            var m = _marks[^1];
            if (Keyboard.Modifiers == ModifierKeys.Shift && m.Tool is (ShotTool.Line or ShotTool.Arrow)) p = Straight(_down, p);
            if (m.Tool is ShotTool.Pen or ShotTool.Marker) m.Points.Add(p);
            else if (m.Points.Count == 1) m.Points.Add(p);
            else m.Points[1] = p;
            _ink.InvalidateVisual();
            return;
        }
        var next = _selecting ? ShotMath.Between(_down, p, Room) : ShotMath.Drag(_from, _edge, p - _down, Room);
        if (_selecting && next.Width < ShotMath.Least && next.Height < ShotMath.Least) return;
        _sel = next;
        Place();
    }

    /// <summary>Shift — рівно по горизонталі або вертикалі.</summary>
    static Point Straight(Point a, Point p) => Math.Abs(p.X - a.X) > Math.Abs(p.Y - a.Y) ? new(p.X, a.Y) : new(a.X, p.Y);

    internal void Release()
    {
        if (!_selecting && !_drawing && _edge == ShotEdge.None) return;
        if (_drawing && _marks[^1].Points.Count < 2) _marks.RemoveAt(_marks.Count - 1); // просто клік
        (_selecting, _drawing, _edge) = (false, false, ShotEdge.None);
        ReleaseMouseCapture();
        if (_sel.Width < ShotMath.Least || _sel.Height < ShotMath.Least) _sel = Rect.Empty;
        Place();
    }

    internal void Clear()
    {
        FinishText();
        _marks.Clear();
        _sel = Rect.Empty;
        Place();
    }

    // ---------- текст ----------

    void StartText(Point p)
    {
        _typing = new TextBox { FontSize = FontOf(_width), FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(_color), CaretBrush = new SolidColorBrush(_color), Background = Brushes.Transparent, BorderBrush = Quiet, BorderThickness = new Thickness(1),
            MinWidth = 60, Padding = default, MaxLength = 500, Tag = p };
        _typing.MouseLeftButtonDown += (_, e) => e.Handled = true;
        System.Windows.Automation.AutomationProperties.SetName(_typing, "Текст на знімку");
        var h = FontOf(_width) * 0.66;
        Canvas.SetLeft(_typing, p.X);
        Canvas.SetTop(_typing, p.Y - h);
        _ui.Children.Add(_typing);
        Dispatcher.BeginInvoke(() => _typing?.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    void FinishText(bool keep = true)
    {
        if (_typing is not { } box) return;
        _typing = null;
        if (keep && box.Text.Trim().Length > 0) _marks.Add(new(ShotTool.Text, ((SolidColorBrush)box.Foreground).Color, _width, [new(Canvas.GetLeft(box) + 3, Canvas.GetTop(box) + 1)], box.Text));
        _ui.Children.Remove(box);
        _ink.InvalidateVisual();
        Focus();
    }

    // ---------- дії ----------

    void Undo()
    {
        if (_typing != null) { FinishText(keep: false); return; }
        if (_marks.Count > 0) _marks.RemoveAt(_marks.Count - 1);
        _ink.InvalidateVisual();
    }

    void Copy()
    {
        var image = Render();
        try
        {
            var data = new DataObject();
            data.SetImage(image);
            var png = new MemoryStream();
            var enc = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
            enc.Save(png);
            data.SetData("PNG", png); // месенджери й браузери беруть саме його
            Clipboard.SetDataObject(data, copy: true);
        }
        catch (COMException) { Say("Буфер зайнятий іншою програмою, спробуйте ще раз"); return; } // знімок не губимо
        _owner.CloseShots();
    }

    CancellationTokenSource? _reading;

    async void CopyText()
    {
        if (_reading != null || _sel.IsEmpty) return;
        var image = Render(ink: false);
        var stop = (_reading = new()).Token;
        Say("Читаю текст…");
        string text;
        try { text = await Task.Run(() => Ocr.Read(image, stop)); }
        catch (OperationCanceledException) { return; } // знімок закрили, не дочекавшись
        catch (Exception e) when (e is Microsoft.ML.OnnxRuntime.OnnxRuntimeException or DllNotFoundException or BadImageFormatException or TypeInitializationException or IOException or InvalidDataException or UnauthorizedAccessException) { _reading = null; Say("Не вдалося прочитати. Увімкніть «Текст зі знімка» в налаштуваннях ще раз"); return; }
        if (stop.IsCancellationRequested) return;
        _reading = null;
        if (text.Length == 0) { Say("Тексту тут не знайдено"); return; }
        try { Clipboard.SetDataObject(text, copy: true); }
        catch (COMException) { Say("Буфер зайнятий іншою програмою, спробуйте ще раз"); return; }
        var line = text.ReplaceLineEndings(" ");
        Say("Скопійовано:  " + (line.Length > 70 ? line[..70] + "…" : line));
        await Task.Delay(1100); // встигнути побачити, що саме прочиталося
        if (IsLoaded) _owner.CloseShots();
    }

    void Save()
    {
        var image = Render();
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Зберегти знімок", FileName = ShotMath.FileName(DateTime.Now), Filter = "PNG|*.png|JPEG|*.jpg", DefaultDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dlg.ShowDialog(this) != true) return;
        try { Write(image, dlg.FileName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say("Не вдалося записати файл, спробуйте іншу папку"); return; }
        _owner.CloseShots();
    }

    void ToShelf()
    {
        if (_owner.ShotToShelf(Render())) _owner.CloseShots();
        else Say("Не вдалося записати файл у «Зображення»");
    }

    void Say(string text)
    {
        ((TextBlock)_hint.Child).Text = text;
        Place();
        _hint.Visibility = Visibility.Visible;
    }

    void Keys(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (_typing != null)
        {
            if (e.Key == Key.Enter) FinishText();
            else if (e.Key == Key.Escape) FinishText(keep: false);
            else return;
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Escape: _owner.CloseShots(); break;
            case Key.Enter: Copy(); break;
            case Key.C when ctrl: Copy(); break;
            case Key.T when ctrl && TextPack.On: CopyText(); break;
            case Key.S when ctrl: Save(); break;
            case Key.Z when ctrl: Undo(); break;
            case Key.A when ctrl: _owner.ShotStarted(this); _sel = new Rect(Room); Place(); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _reading?.Cancel();
        Dispatcher.BeginInvoke(_owner.CloseShots); // закрили ззовні (Alt+F4) — решта моніторів теж
    }

#if DEBUG
    internal void TestUse(ShotTool t) => Use(t);
    internal (Rect Sel, int Marks, bool Bar) State => (_sel, _marks.Count, _bar.IsVisible);
    internal void Blot(string kind) => _marks.Add(new(ShotTool.Blur, default, 0, [default, new(ActualWidth, ActualHeight)], kind));
    internal bool Whole { get { var r = CreateRectRgn(0, 0, 0, 0); var kind = GetWindowRgn(new WindowInteropHelper(this).Handle, r); DeleteObject(r); return kind != 3; } } // 3 — COMPLEXREGION
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h, IntPtr region);
    internal void TestText(string text) { if (_typing != null) _typing.Text = text; }
#endif
}
