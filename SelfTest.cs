#if DEBUG
using System.Collections;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Musisland;

/// <summary>
/// MUSISLAND_SELFTEST=файл — проходить усі розділи налаштувань і вкладки острівця: чи дістає мишка до кожної кнопки
/// (що справді лежить під її точкою) і чи робить вона своє. Справжній курсор не рухається.
/// </summary>
static class SelfTest
{
    static readonly List<string> Bad = [], Notes = [];
    static int _reached, _worked;

    static void Check(bool ok, string what) { if (ok) _worked++; else Bad.Add(what); }

    static IEnumerable<FrameworkElement> Interactive(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is FrameworkElement { IsVisible: true, IsEnabled: true, IsHitTestVisible: true } e)
            {
                if (e is Thumb or ScrollBar || e.TemplatedParent is ComboBox or ScrollBar or Slider) continue;
                if (e is ButtonBase or ComboBox or TextBox or Slider or ListBoxItem || e.Cursor == Cursors.Hand) yield return e;
                foreach (var n in Interactive(c)) yield return n;
            }
        }
    }

    static string Name(FrameworkElement e) => (e.Name is { Length: > 0 } n && !n.StartsWith("PART") ? n : System.Windows.Automation.AutomationProperties.GetName(e) is { Length: > 0 } a ? a
        : (e as ContentControl)?.Content as string ?? e.GetType().Name + " «" + string.Concat(Texts(e).Take(2)) + "»");
    static IEnumerable<string> Texts(DependencyObject d)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is TextBlock t) yield return t.Text;
            foreach (var n in Texts(c)) yield return n;
        }
    }

    /// <summary>Елемент під точкою посередині e, якщо це він сам або його частина.</summary>
    static UIElement? Under(Window w, FrameworkElement e)
    {
        if (e.ActualWidth < 1 || e.ActualHeight < 1) return null;
        var hit = w.InputHitTest(e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), w)) as DependencyObject;
        for (var d = hit; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d == e) return hit as UIElement ?? e;
        return null;
    }

    static bool Reach(Window w, FrameworkElement e, string where)
    {
        var ok = Under(w, e) != null;
        if (ok) _reached++; else Bad.Add($"{where}: мишка не дістає до «{Name(e)}» ({e.ActualWidth:0}×{e.ActualHeight:0})");
        return ok;
    }

    static void Click(Window w, FrameworkElement e)
    {
        var hit = Under(w, e);
        foreach (var kind in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent })
        {
            foreach (var tunnel in new[] { true, false })
                hit?.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = kind == Mouse.MouseDownEvent ? tunnel ? Mouse.PreviewMouseDownEvent : kind : tunnel ? Mouse.PreviewMouseUpEvent : kind });
        }
    }

    static JsonObject Json() => JsonSerializer.SerializeToNode(Settings.Current)!.AsObject();
    static string[] Diff(JsonObject a, JsonObject b) => [.. a.Where(p => p.Value?.ToJsonString() != b[p.Key]?.ToJsonString()).Select(p => p.Key)];
    static Task Wait(int ms) => Task.Delay(ms);

    public static async void Run(MainWindow island, string file)
    {
        Application.Current.DispatcherUnhandledException += (_, e) => { e.Handled = true; Bad.Add("ВИНЯТОК: " + e.Exception.GetType().Name + " " + e.Exception.Message + " " + e.Exception.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Musisland"))?.Trim()); };
        try
        {
            var only = Environment.GetEnvironmentVariable("MUSISLAND_SELFTEST_ONLY"); // Pages — без смужки й полиці, Strip — лише вони
            if (only == "Uncover") await Uncover(island);
            else if (only == "Pack") await Pack();
            else if (only == "Leak") await Leak(island);
            else if (only != "Strip")
            {
                await SettingsPages();
                await Memory(island);
                await Island(island);
                await Windows(island);
            }
            if (only is not ("Pages" or "Leak" or "Uncover" or "Pack"))
            {
                await Strip(island);
                await Drop(island);
            }
            await Bridge();
        }
        catch (Exception e) { Bad.Add("перевірка впала: " + e); }
        File.WriteAllText(file, $"дістає мишка: {_reached}, спрацювало: {_worked}, проблем: {Bad.Count}\n{string.Join('\n', Bad)}\n--\n{string.Join('\n', Notes)}\n");
        Application.Current.Shutdown();
    }

    // Не клацаємо: реєстр автозапуску, мережу, перехоплення клавіш, системні діалоги
    static readonly string[] Skip = ["AutostartBox", "AirBridgeBox", "FxAirBridgeBox", "ReplaceWinVBox"];

    static async Task SettingsPages()
    {
        var app = (App)Application.Current;
        app.ShowSettings();
        await Wait(700);
        var w = Application.Current.Windows.OfType<SettingsWindow>().First();
        foreach (var b in new FrameworkElement[] { w.MinBtn, w.MaxBtn, w.CloseBtn, w.Brand }) Reach(w, b, "верх вікна");
        for (var page = 0; page < w.Nav.Items.Count; page++)
        {
            var title = (string)((ListBoxItem)w.Nav.Items[page]).Content;
            if (Reach(w, (ListBoxItem)w.Nav.Items[page], "меню")) { Click(w, (ListBoxItem)w.Nav.Items[page]); w.Nav.SelectedIndex = page; }
            await Wait(250);
            Check(w.PageTitle.Text == title, $"розділ «{title}» не відкрився");
            var items = Interactive(w.Pages).ToList();
            foreach (var e in items)
            {
                e.BringIntoView();
                await Wait(15);
                if (e.IsVisible) Reach(w, e, title);
            }
            foreach (var box in items.OfType<CheckBox>().Where(b => b.IsEnabled && !Skip.Contains(b.Name)))
            {
                var before = Json();
                foreach (var _ in new[] { 1, 2 })
                {
                    box.IsChecked = box.IsChecked != true;
                    box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    await Wait(30);
                    if (_ == 1) Check(Diff(before, Json()).Length == 1, $"{title}: «{box.Content}» змінює [{string.Join(", ", Diff(before, Json()))}] замість одного параметра");
                }
                Check(Diff(before, Json()).Length == 0, $"{title}: «{box.Content}» не повертається назад");
            }
            // Картинки: клік по кожній має її вибрати, а тоді повертаємо, як було
            foreach (var tiles in items.OfType<Border>().Where(b => b.Tag is PreviewTile && b.IsVisible).GroupBy(b => ((PreviewTile)b.Tag).Key).Where(g => g.Key != "SettingsLookBox").ToList())
            {
                var before = Json();
                var was = tiles.FirstOrDefault(IsMarked);
                foreach (var tile in tiles.Where(t => t.IsEnabled && t.IsVisible).OrderBy(t => t == was))
                {
                    tile.BringIntoView();
                    await Wait(30);
                    Click(w, tile);
                    await Wait(30);
                    Check(IsMarked(tile) && (tile == was) == (Diff(before, Json()).Length == 0), $"{title}: картинка «{tiles.Key} = {((PreviewTile)tile.Tag).Value}» не вибирається");
                }
            }
            foreach (var s in items.OfType<Slider>())
            {
                var (before, v) = (Json(), s.Value);
                s.Value = v > s.Minimum ? s.Minimum : s.Maximum;
                await Wait(40);
                Check(Diff(before, Json()).Length == 1, $"{title}: повзунок {s.Name} нічого не міняє");
                s.Value = v;
                await Wait(40);
                Check(Diff(before, Json()).Length == 0, $"{title}: повзунок {s.Name} не повертається");
            }
            foreach (var c in items.OfType<ComboBox>())
            {
                c.BringIntoView();
                await Wait(200);
                var first = c.SelectedIndex;
                for (var i = 1; i <= c.Items.Count; i++)
                {
                    Click(w, c);
                    await Wait(450);
                    Check(c.IsDropDownOpen, $"{title}: список {c.Name} не відкрився");
                    var at = (first + i) % c.Items.Count;
                    if (c.ItemContainerGenerator.ContainerFromIndex(at) is ComboBoxItem row)
                    {
                        var hit = row.InputHitTest(new Point(row.ActualWidth / 2, row.ActualHeight / 2));
                        foreach (var k in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent }) hit?.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = k });
                    }
                    await Wait(150);
                    Check(c.SelectedIndex == at && !c.IsDropDownOpen, $"{title}: рядок {at} у списку {c.Name} не вибирається");
                }
            }
            void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            foreach (var (b, times) in new[] { (w.ThemeButton, 3), (w.MonitorButton, System.Windows.Forms.Screen.AllScreens.Length + 1), (w.ClipDaysButton, 4) })
            {
                if (!items.Contains(b)) continue;
                var (text, seen) = ((string)b.Content, new HashSet<string>());
                for (var i = 0; i < times; i++) { Press(b); await Wait(120); seen.Add((string)b.Content); }
                Check(seen.Count == times && (string)b.Content == text, $"{title}: кнопка «{text}» не проходить по колу ({seen.Count} з {times})");
            }
            foreach (var b in items.OfType<Button>().Where(b => b.Content is string s && (s.StartsWith("Показати") || s.StartsWith("Перевірити") || s.StartsWith("Забути") || s.StartsWith("Повернути"))))
            {
                Press(b);
                await Wait(s_long(b));
                Check(true, "");
                if (b == w.CheckUpdateButton) Notes.Add("оновлення: " + w.UpdateStatus.Text);
            }
        }
        // Копія налаштувань туди й назад
        var copy = Path.Combine(Settings.Folder, "перевірка-копії.json");
        var all = Json();
        Settings.Current.Export(copy);
        Settings.Current.Swipes = !Settings.Current.Swipes;
        Check(Settings.Current.Import(copy) && Diff(all, Json()).Length == 0, "копія налаштувань не відновилась");
        File.Delete(copy);
        foreach (var look in new[] { "List", "Tiles" })
        {
            Application.Current.Windows.OfType<SettingsWindow>().First().SettingsLookBox.SelectedValue = look;
            await Wait(900);
            Check(Application.Current.Windows.OfType<SettingsWindow>().Any() && Settings.Current.SettingsLook == look, "вигляд «" + look + "» не відкрився");
        }
        w = Application.Current.Windows.OfType<SettingsWindow>().First();
        w.MaxBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Wait(300); Check(w.WindowState == WindowState.Maximized, "не розгортається");
        w.MaxBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Wait(300); Check(w.WindowState == WindowState.Normal, "не повертається з розгорнутого");
        w.MinBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Wait(300); Check(w.WindowState == WindowState.Minimized, "не згортається");
        w.WindowState = WindowState.Normal; await Wait(200);
        _settingsWindow = new WeakReference(w);
        w.CloseBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Wait(300);
        Check(!Application.Current.Windows.OfType<SettingsWindow>().Any(), "вікно налаштувань не закривається");
    }

    static int s_long(Button b) => b.Content is string s && s.StartsWith("Показати") ? 6500 : b.Content is string u && u.StartsWith("Перевірити") ? 4000 : 200;
    static bool IsMarked(Border tile) => tile.BorderBrush is SolidColorBrush { Color.A: > 0 };

    /// <summary>Чи відпускає пам'ять після налаштувань і чи не смикається острівець, розкриваючись одразу після прибирання.</summary>
    static async Task Memory(MainWindow w)
    {
        async Task<(double worst, int frames)> Open()
        {
            var (last, worst, frames) = (TimeSpan.Zero, 0.0, 0);
            void Frame(object? _, EventArgs e)
            {
                var now = ((RenderingEventArgs)e).RenderingTime;
                if (now == last) return;
                if (last != TimeSpan.Zero) { worst = Math.Max(worst, (now - last).TotalMilliseconds); frames++; }
                last = now;
            }
            CompositionTarget.Rendering += Frame;
            w.SetExpanded(true); await Wait(900);
            CompositionTarget.Rendering -= Frame;
            w.SetExpanded(false); await Wait(900);
            return (worst, frames);
        }
        static string Mb() { using var p = System.Diagnostics.Process.GetCurrentProcess(); return $"{p.PrivateMemorySize64 >> 20} МБ виділено, {p.WorkingSet64 >> 20} у пам'яті, {GC.GetTotalMemory(false) >> 20} купа .NET"; }
        await Open();
        var before = await Open();
        var was = Mb();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await MainWindow.Rest();
        var took = clock.ElapsedMilliseconds;
        Notes.Add($"пам'ять: {was} → {Mb()}; прибирання {took} мс, з них пауза {GC.GetGCMemoryInfo(GCKind.Any).PauseDurations[0].TotalMilliseconds:0} мс");
        var after = await Open();
        var next = await Open();
        Notes.Add($"розкриття, найдовший кадр: до {before.worst:0} мс ({before.frames} кадрів), одразу після {after.worst:0} мс ({after.frames}), далі {next.worst:0} мс ({next.frames})");
        Check(!SettingsAlive(), "закрите вікно налаштувань лишилось у пам'яті");
    }
    static WeakReference? _settingsWindow;
    static bool SettingsAlive() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return _settingsWindow?.IsAlive == true; }

    static async Task Island(MainWindow w)
    {
        foreach (var (tab, panel, name) in new (FrameworkElement, FrameworkElement, string)[] { (w.TabMedia, w.MediaPart, "музика"), (w.TabShelf, w.ShelfPanel, "полиця"), (w.TabClip, w.ClipPanel, "буфер"), (w.TabWidgets, w.WidgetsPanel, "віджети"), (w.TabDevices, w.DevicesPanel, "iPhone") })
        {
            w.SetExpanded(true);
            await Wait(600);
            if (!tab.IsVisible) { Notes.Add($"вкладку «{name}» сховано"); continue; }
            if (!Reach(w, tab, "вкладки")) continue;
            Click(w, tab);
            await Wait(700);
            Check(panel.IsVisible, $"вкладка «{name}» не відкрилась");
            foreach (var e in Interactive(panel).ToList()) if (InCard(w, e)) Reach(w, e, "острівець, " + name);
            if (tab == w.TabShelf && w.ShelfItems.Children.Count > 0)
            {
                Click(w, (FrameworkElement)w.ShelfItems.Children[0]);
                await Wait(900);
                Check(w.StackView.IsVisible, "стос не відкрився");
                foreach (var e in Interactive(w.StackView).ToList()) if (InCard(w, e)) Reach(w, e, "стос");
                Click(w, w.ShelfAllBtn); await Wait(300); Check(w.ShelfAllText.Text == "Зняти", "«Вибрати всі» не вибирає");
                Click(w, w.ShelfAllBtn); await Wait(300); Check(w.ShelfAllText.Text == "Вибрати всі", "«Зняти» не знімає");
                Reach(w, w.ShelfBackBtn, "стос");
                w.ShelfBackBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Wait(700); Check(!w.StackView.IsVisible, "зі стосу не повертає");
            }
            if (tab == w.TabClip) await Marks(w, w.ClipPanel, "вкладка буфера");
            if (tab == w.TabWidgets)
            {
                var arrows = Interactive(w.WidgetsContent).Where(e => Name(e).Contains("місяць")).ToList();
                if (arrows.Count == 2)
                {
                    string Month() => Texts(w.WidgetsContent).First(x => System.Globalization.CultureInfo.GetCultureInfo("uk-UA").DateTimeFormat.MonthNames.Any(m => m.Length > 0 && x.StartsWith(m, StringComparison.CurrentCultureIgnoreCase)));
                    var was = Month(); // наступний місяць, тоді назад
                    Click(w, arrows.First(a => Name(a).StartsWith("Наст"))); await Wait(200); Check(Month() != was, "календар не гортається");
                    Click(w, Interactive(w.WidgetsContent).First(a => Name(a).StartsWith("Попер"))); await Wait(200); Check(Month() == was, "календар не повертається");
                }
                w.ToggleWidgetEditor(); await Wait(500);
                foreach (var e in Interactive(w.WidgetsContent).ToList()) if (InCard(w, e)) Reach(w, e, "редактор віджетів");
                foreach (var id in new[] { "Погода", "Календар", "Курс валют", "Таймер", "Стан ПК", "Стан сервера" })
                    for (var i = 0; i < 2; i++)
                    {
                        var before = Json();
                        if (Interactive(w.WidgetsContent).FirstOrDefault(e => Name(e).StartsWith(id + ": ") && Name(e).Contains("вімкнено") | Name(e).Contains("вимкнено")) is not { } sw) { Bad.Add($"редактор: немає перемикача «{id}»"); break; }
                        Click(w, sw); await Wait(350);
                        Check(Diff(before, Json()).Length == 1, $"редактор: «{id}» не перемикається");
                    }
                w.ToggleWidgetEditor(); await Wait(400);
            }
        }
        w.CardMenu.IsOpen = true; await Wait(300);
        Check(w.CardMenu.Items.OfType<MenuItem>().All(i => i.ActualHeight > 10), "меню острівця порожнє");
        w.CardMenu.IsOpen = false;
    }

    static bool InCard(MainWindow w, FrameworkElement e)
    {
        for (DependencyObject? d = e; d != null; d = VisualTreeHelper.GetParent(d)) // прокручене за край чи сховане до наведення не рахуємо
        {
            if (d is UIElement { Opacity: < 0.05 }) return false;
            if (d is FrameworkElement v && (v is ScrollViewer || v.ClipToBounds) && !new Rect(v.RenderSize).Contains(e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), v))) return false;
        }
        return true;
    }

    static IEnumerable<T> All<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var n in All<T>(c)) yield return n;
        }
    }

    /// <summary>Веде «мишку» по рядках буфера: виділення й перегляд мають іти за нею, а список — стояти на місці.</summary>
    static async Task Hover(Window win)
    {
        var rows = All<Border>(win).Where(b => b.Tag is ClipItem && b.TranslatePoint(new Point(0, b.ActualHeight), win).Y < 380).ToList();
        if (rows.Count < 2) { Notes.Add("буфер: замало записів для перевірки наведення"); return; }
        double worst = 0;
        foreach (var row in rows.Skip(1).Append(rows[0]))
        {
            var (item, y) = ((ClipItem)row.Tag, row.TranslatePoint(new Point(), win).Y);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            row.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 0) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
            row.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseMoveEvent });
            win.UpdateLayout();
            worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
            await Wait(500);
            Check(rows.Single(r => ((SolidColorBrush)r.Background).Color.A > 0) == row, $"буфер: виділення не пішло за мишкою на «{item.Preview[..Math.Min(20, item.Preview.Length)]}»");
            Check(Math.Abs(row.TranslatePoint(new Point(), win).Y - y) < 0.5, "буфер: список стрибнув під мишкою");
            var pane = All<Image>(win).FirstOrDefault(i => i.IsVisible);
            Check(item.Kind == ClipKind.Image ? pane?.Source is BitmapSource { PixelHeight: 180 } : pane == null, "буфер: перегляд не від того запису");
        }
        Notes.Add($"буфер: наведення на {rows.Count} записів, найдовше {worst:0.0} мс");
    }

    /// <summary>Позначити кілька записів: номери за порядком кліків, панель із кнопками, скасування. Саме вставлення не чіпаємо — воно пішло б у чужу програму.</summary>
    static async Task Marks(Window w, FrameworkElement part, string where)
    {
        List<Border> Rows() => [.. All<Border>(part).Where(b => b.Tag is ClipItem && b.IsVisible)];
        static Grid Spot(Border row) => ((Grid)row.Child).Children.OfType<Grid>().Last();
        static string Number(Border row) => Texts(Spot(row)).First();
        bool Has(string text) => All<TextBlock>(part).Any(t => t.IsVisible && t.Text == text);
        if (Rows().Count < 3) { Bad.Add(where + ": замало записів, щоб позначати"); return; }
        double top = Rows()[0].TranslatePoint(new Point(), w).Y;
        Click(w, Spot(Rows()[2])); await Wait(150);
        Click(w, Spot(Rows()[0])); await Wait(150);
        Click(w, Rows()[1]); await Wait(150); // поки є позначені, клік по самому рядку теж позначає
        Check(string.Concat(Rows().Take(3).Select(Number)) == "231", where + ": номери не за порядком кліків: " + string.Concat(Rows().Take(3).Select(Number)));
        Check(Has("Вибрано 3") && Has("Вставити 3"), where + ": немає панелі вибору");
        Check(Math.Abs(Rows()[0].TranslatePoint(new Point(), w).Y - top) < 0.5, where + ": список стрибнув, коли з'явилась панель");
        var shot = new RenderTargetBitmap((int)w.ActualWidth * 2, (int)w.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        shot.Render((Visual)w.Content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(shot));
        using (var f = File.Create(Path.Combine(Settings.Folder, where + ".png"))) png.Save(f);
        Click(w, Rows()[2]); await Wait(150);
        Check(string.Concat(Rows().Take(3).Select(Number)) == "12", where + ": після зняття номери не зсунулись");
        foreach (var e in Interactive(part).Where(e => Texts(e).FirstOrDefault() is "Скасувати" or "Вставити 2").ToList()) Reach(w, e, where);
        if (Interactive(part).FirstOrDefault(e => Texts(e).FirstOrDefault() == "Скасувати") is { } cancel) Click(w, cancel);
        await Wait(150);
        Check(!Has("Скасувати") && Rows().All(r => Number(r) == ""), where + ": «Скасувати» не скасовує");
    }

    /// <summary>Прийом файлу, як від iPhone, але в межах цього ПК: чи на місці все потрібне вебсерверу.</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string name);

    /// <summary>Файл на полицю тим самим шляхом, яким його віддає Провідник (OLE), але без миші.</summary>
    static async Task Drop(MainWindow w)
    {
        object? Get(string f) => typeof(MainWindow).GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w);
        var shelf = (Shelf)Get("_shelf")!;
        var ole = GetProp(new System.Windows.Interop.WindowInteropHelper(w).Handle, "OleDropTargetInterface");
        if (ole == IntPtr.Zero) { Bad.Add("полиця: вікно не приймає файли"); return; }
        var target = System.Runtime.InteropServices.Marshal.GetObjectForIUnknown(ole); // обробник WPF, який кличе Windows
        var face = target.GetType().GetInterfaces().First(i => i.Name.Contains("DropTarget"));
        int Ole(string name, params object[] args) { face.GetMethod(name)!.Invoke(target, args); return args.Length > 0 ? (int)args[^1] : 0; }
        var file = Path.Combine(Path.GetTempPath(), "orbit-drop-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(file, "x");
        var data = new DataObject(DataFormats.FileDrop, new[] { file });
        const int All = 7;
        long At(double y) { var p = w.Card.PointToScreen(new Point(180, y)); return (uint)(int)p.X | (long)(int)p.Y << 32; }

        var effect = Ole("OleDragEnter", data, 1, At(3), All);
        Check((bool)Get("_dragOver")! && effect != 0, "полиця: файл над острівцем не помічено");
        await Wait(700);
        Ole("OleDragOver", 1, At(60), All);
        Ole("OleDragLeave"); // Esc просто над острівцем
        await Wait(1800);
        for (var i = 0; i < 40 && (bool)Get("_dragOver")!; i++) await Wait(200); // поки людина тримає кнопку миші, програма чекає
        Check(!(bool)Get("_dragOver")!, "полиця: після скасування кишеня «Відпустіть» лишилась висіти");

        Ole("OleDragEnter", data, 1, At(3), All);
        await Wait(700);
        Ole("OleDragOver", 1, At(60), All);
        var time = System.Diagnostics.Stopwatch.StartNew();
        Ole("OleDrop", data, 1, At(60), All);
        var ms = time.Elapsed.TotalMilliseconds;
        await Wait(1200);
        var item = shelf.Items.FirstOrDefault(i => i.Path == file);
        Check(item != null, "полиця: файл не додався");
        Check(!(bool)Get("_dragOver")!, "полиця: після файлу кишеня лишилась висіти");
        Check(w.FlyLayer.Children.Count == 1 /* лише обкладинка */, "полиця: картинка файлу лишилась висіти");
        Notes.Add($"полиця: Провідник чекав на відповідь {ms:0.0} мс");
        if (item != null) shelf.Remove([item]);
        File.Delete(file);
        w.SetExpanded(false);
        await Wait(900);
    }

    /// <summary>У кожному стилі розкриваємо й згортаємо: смужка має бути чорна від краю до краю.</summary>
    static async Task Strip(MainWindow w)
    {
        var s = Settings.Current;
        var (look, music, idle, wave) = (s.IslandLook, s.MusicStrip, s.IdleNotch, s.StripStyle);
        (s.MusicStrip, s.IdleNotch, s.StripByKey) = ("Always", true, null);
        foreach (var l in new[] { "Glass", "Cover", "Tint", "Black" })
        {
            (s.IslandLook, s.StripStyle) = (l, "None");
            w.ApplySettings();
            w.SetExpanded(true);
            await Wait(1500);
            w.SetExpanded(false);
            await Wait(1100);
            var worst = 0;
            using (var shot = new System.Drawing.Bitmap(1, 1))
            using (var g = System.Drawing.Graphics.FromImage(shot))
                foreach (var x in new[] { 140, 160, 180, 200, 220 })
                {
                    var p = w.Card.PointToScreen(new Point(x, 3));
                    g.CopyFromScreen((int)p.X, (int)p.Y, 0, 0, new System.Drawing.Size(1, 1));
                    var c = shot.GetPixel(0, 0);
                    worst = Math.Max(worst, Math.Max(c.R, Math.Max(c.G, c.B)));
                }
            Check(worst <= 14, $"смужка у стилі {l} не чорна: {worst}");
            Notes.Add($"смужка {l}: найсвітліша точка {worst}");
        }
        (s.IslandLook, s.MusicStrip, s.IdleNotch, s.StripStyle) = (look, music, idle, wave);
        w.ApplySettings();
        w.ToggleStrip();
        var key = s.StripByKey;
        w.ToggleStrip();
        Check(key != null && s.StripByKey == null, "клавіша «острівець ↔ смужка» не запам'яталась");
    }

    static async Task Bridge()
    {
        var dir = Path.Combine(Settings.Folder, "перевірка-прийому");
        var bridge = new AirBridge { TestPort = 53399, SaveDir = dir, Ask = (_, _) => Task.FromResult(true) };
        await bridge.StartAsync();
        using var http = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true });
        const string api = "https://localhost:53399/api/localsend/v2";
        var data = new byte[3_000_000];
        Random.Shared.NextBytes(data);
        var ask = JsonSerializer.Serialize(new { info = new { alias = "Перевірка", version = "2.0", deviceModel = "iPhone", deviceType = "mobile", fingerprint = "test", port = 1, protocol = "https", download = false },
            files = new Dictionary<string, object> { ["a"] = new { id = "a", fileName = "фото.jpg", size = data.Length, fileType = "image/jpeg" } } });
        var reply = await http.PostAsync(api + "/prepare-upload", new System.Net.Http.StringContent(ask, System.Text.Encoding.UTF8, "application/json"));
        Check(reply.IsSuccessStatusCode, $"прийом: запит відхилено ({(int)reply.StatusCode})");
        if (!reply.IsSuccessStatusCode) return;
        var session = JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;
        var sent = await http.PostAsync($"{api}/upload?sessionId={session["sessionId"]}&fileId=a&token={session["files"]!["a"]}", new System.Net.Http.ByteArrayContent(data));
        await Wait(300);
        var file = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.jpg").FirstOrDefault() : null;
        Check(sent.IsSuccessStatusCode && file != null && File.ReadAllBytes(file).AsSpan().SequenceEqual(data), "прийом: файл не дійшов цілим");
        Check((await http.GetAsync(api + "/info")).IsSuccessStatusCode, "прийом: пристрій не відповідає");
        await bridge.StopAsync();
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    /// <summary>Швидкий пошук на тимчасовій папці: файли, застосунки, приклад, інша розкладка, вимикач. Нічого не запускаємо.</summary>
    static async Task Search(MainWindow w)
    {
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        w.ShowSearch(); await Wait(100);
        Check(!Application.Current.Windows.OfType<SearchWindow>().Any(), "пошук: відкрився, хоча вимкнений");
        var dir = Directory.CreateDirectory(Path.Combine(Settings.Folder, "пошук")).FullName;
        foreach (var name in new[] { "Курсова робота.docx", "курсова чернетка.txt", "Фото з моря.jpg" }) File.WriteAllText(Path.Combine(dir, name), "x");
        (Settings.Current.Search, Settings.Current.SearchFiles) = (true, false);
        w.ApplySettings();
        typeof(MainWindow).GetField("_files", Any)!.SetValue(w, new FileIndex([dir + "\\"]));
        await Wait(2500);
        w.ShowSearch(); await Wait(300);
        if (Application.Current.Windows.OfType<SearchWindow>().FirstOrDefault(x => x.IsVisible) is not { } win) { Bad.Add("пошук: вікно не відкрилось"); return; }
        async Task<IReadOnlyList<string>> Ask(string q)
        {
            for (var i = 0; ; i++)
            {
                win.Type(q); await Wait(350);
                if (win.IsVisible || i == 3) return win.Titles;
                Notes.Add("пошук: фокус забрало інше вікно, відкриваю ще раз"); // так і має ховатися
                w.ShowSearch(); await Wait(300);
            }
        }
        void Shot(string name)
        {
            win.UpdateLayout();
            var shot = new RenderTargetBitmap((int)win.ActualWidth * 2, (int)win.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
            shot.Render((Visual)win.Content);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(shot));
            using var f = File.Create(Path.Combine(Settings.Folder, name + ".png"));
            png.Save(f);
        }
        var low = win.ActualHeight;
        var r = await Ask("курсова");
        Check(r.Contains("Курсова робота.docx") && r.Contains("курсова чернетка.txt") && r[^1].Contains("інтернеті"), "пошук: файлів немає: " + string.Join(", ", r));
        Check(win.ActualHeight > low + 100, "пошук: вікно не виросло під результати");
        await Wait(500);
        foreach (var e in Interactive(win).Where(e => e.IsVisible)) Reach(win, e, "пошук");
        Shot("пошук-файли");
        Check((await Ask("rehcjdf")).Contains("Курсова робота.docx"), "пошук: інша розкладка не працює");
        Check((await Ask("125*8+200"))[0] == SearchMath.Show(1200), "пошук: калькулятор");
        Shot("пошук-приклад");
        Check((await Ask("буфер")).Contains("Буфер обміну"), "пошук: дій ORBIT немає");
        var app = w.Apps.All.FirstOrDefault(a => a.Name.Length > 3);
        Check(app != null && (await Ask(app.Name)).Contains(app.Name), $"пошук: застосунків немає ({w.Apps.All.Length})");
        r = await Ask("te"); await Wait(700); Shot("пошук-застосунки");
        var clock = System.Diagnostics.Stopwatch.StartNew(); win.Type("o"); var ms = clock.Elapsed.TotalMilliseconds;
        Check(ms < 50, $"пошук: набір гальмує, {ms:0} мс");
        Check((await Ask("")).Count == 0 && Math.Abs(win.ActualHeight - low) < 1, "пошук: порожній запит щось показує");
        win.Hide();
        // Решта виглядів: ті самі результати, все видно й натискається, стрілки ходять
        foreach (var look in new[] { "Island", "Compact", "Tiles" })
        {
            Settings.Current.SearchLook = look;
            w.ShowSearch(); await Wait(500);
            if (Application.Current.Windows.OfType<SearchWindow>().FirstOrDefault(x => x.IsVisible) is not { } next) { Bad.Add($"пошук «{look}» не відкрився"); continue; }
            win = next;
            foreach (var (q, name) in new[] { ("курсова", "файли"), ("te", "застосунки"), ("125*8+200", "приклад") })
            {
                r = await Ask(q); await Wait(600);
                Check(r.Count > 1, $"пошук «{look}»: порожньо для {q}");
                foreach (var e in Interactive(win).Where(e => e.IsVisible)) Reach(win, e, "пошук " + look);
                Shot($"пошук-{look}-{name}");
            }
            win.Hide();
        }
        Settings.Current.SearchLook = "Glass";
        (Settings.Current.Search, Settings.Current.SearchFiles) = (false, true);
        w.ApplySettings(); await Wait(200);
        Check(!File.Exists(Path.Combine(Settings.Folder, "files.bin")) && w.Files == null && !Application.Current.Windows.OfType<SearchWindow>().Any(), "пошук: після вимкнення щось лишилось");
        Notes.Add($"пошук: застосунків {app?.Name.Length > 0}, набір літери {ms:0.0} мс");
    }

    static async Task Windows(MainWindow w)
    {
        async Task Look(string name, Action open, Func<Window, bool> mine)
        {
            open();
            await Wait(900);
            if (Application.Current.Windows.OfType<Window>().FirstOrDefault(x => mine(x) && x.IsVisible) is not { } win) { Bad.Add($"вікно «{name}» не відкрилось"); return; }
            _worked++;
            foreach (var e in Interactive(win).ToList()) if (e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), win) is var p && p.X >= 0 && p.Y >= 0 && p.X < win.ActualWidth && p.Y < win.ActualHeight && Shown(e)) Reach(win, e, name);
            if (win is ClipboardWindow) { await Hover(win); await Marks(win, win, "вікно буфера"); }
            if (win is ClipboardWindow) win.Hide(); else win.Close();
            await Wait(200);
        }
        static bool Shown(FrameworkElement e)
        {
            for (DependencyObject? d = e; d != null; d = VisualTreeHelper.GetParent(d))
            {
                if (d is UIElement { Opacity: < 0.05 }) return false;
                if (d is FrameworkElement v && (v is ScrollViewer || v.ClipToBounds) && !new Rect(v.RenderSize).Contains(e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), v))) return false;
            }
            return true;
        }
        await Look("Текст пісні", w.OpenLyricsWindow, x => x is LyricsWindow);
        foreach (var theme in new[] { "Dark", "Light" })
        {
            var was = Settings.Current.Theme;
            Settings.Current.Theme = theme;
            var menu = ((App)Application.Current).ShowTrayMenu();
            await Wait(500);
            var rows = menu.Items.OfType<MenuItem>().ToList();
            Check(menu.IsOpen && rows.Count >= 6 && rows.All(r => r.ActualHeight > 20 && r.IsVisible), "меню біля годинника не відкрилось");
            var players = rows.Single(r => r.HasItems);
            players.IsSubmenuOpen = true;
            await Wait(400);
            Check(players.Items.OfType<MenuItem>().All(r => r.ActualHeight > 20) && players.Items.OfType<MenuItem>().Count(r => r.IsChecked) <= 1, "список плеєрів у меню порожній");
            var shot = new RenderTargetBitmap((int)menu.ActualWidth * 2, (int)menu.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
            shot.Render(menu);
            ShotWindow.Write(shot, Path.Combine(Settings.Folder, $"меню-{theme}.png"));
            menu.IsOpen = false;
            Settings.Current.Theme = was;
            await Wait(200);
        }
        await Look("Статистика", () => new StatsWindow().Show(), x => x is StatsWindow);
        // Опис беремо свій, без мережі: довгий, щоб перевірити прокрутку, і порожній, наче не завантажився
        var release = new Updater.Release(new(9, 9, 0), "", null, "https://github.com/" + Updater.Repo);
        var log = new StreamReader(typeof(App).Assembly.GetManifestResourceStream("CHANGELOG.md")!).ReadToEnd();
        foreach (var (name, open) in new (string, Action)[]
        {
            ("Що нового", () => _ = ((App)Application.Current).ShowNewsAsync(null)),
            ("Вийшла версія", () => new NewsWindow("Вийшла версія 9.9.0", News.Since(log, new(2, 2, 1), new(9, 9, 0)), release, corner: true).Show()),
            ("Версія без опису", () => new NewsWindow("Вийшла версія 9.9.0", [], release, corner: true).Show()),
        })
            await Look(name, open, x =>
            {
                if (x is not NewsWindow n) return false;
                Check(n.ActualHeight <= n.MaxHeight && n.Left >= 0 && n.Top >= 0 && All<Button>(n).All(b => b.TranslatePoint(new(0, b.ActualHeight), n).Y <= n.ActualHeight), name + ": вікно не вміщається");
                var shot = new RenderTargetBitmap((int)n.ActualWidth * 2, (int)n.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
                shot.Render(n);
                using var f = File.Create(Path.Combine(Settings.Folder, name + ".png"));
                new PngBitmapEncoder { Frames = { BitmapFrame.Create(shot) } }.Save(f);
                return true;
            });
        await Look("Буфер обміну", w.ShowClipboardWindow, x => x is ClipboardWindow);
        await Search(w);
        await Shots(w);
        await NoIsland(w);
    }

    /// <summary>MUSISLAND_SELFTEST_ONLY=Uncover — чи не блимає екран, коли знімок закрили: яскравість кожного монітора кадр за кадром.</summary>
    static async Task Uncover(MainWindow w)
    {
        static int Light(System.Drawing.Rectangle b)
        {
            var s = ShotWindow.Grab(b);
            var px = new byte[b.Width * 4 * b.Height];
            s.CopyPixels(px, b.Width * 4, 0);
            long sum = 0; var n = 0;
            for (var i = 0; i < px.Length; i += 404) { sum += px[i] + px[i + 1] + px[i + 2]; n += 3; }
            return (int)(sum * 10 / n);
        }
        Settings.Current.Shots = true;
        foreach (var hold in new[] { 400, 2500 })
        {
            var all = System.Windows.Forms.Screen.AllScreens;
            var before = all.Select(s => Light(s.Bounds)).ToArray();
            w.ShowShot(); await Wait(hold);
            Notes.Add("поки відкрито: " + string.Join(", ", all.Select(s => Light(s.Bounds))));
            w.CloseShots();
            var log = all.Select(_ => new List<string>()).ToArray();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 1800)
            {
                for (var i = 0; i < all.Length; i++) log[i].Add($"{clock.ElapsedMilliseconds}:{Light(all[i].Bounds)}");
                await Wait(15);
            }
            for (var i = 0; i < all.Length; i++) Notes.Add($"знімок {hold} мс, {all[i].DeviceName} {all[i].Bounds}: було {before[i]}, далі {string.Join(" ", log[i].Take(14).Concat(log[i].Skip(14).Where((_, k) => k % 5 == 0)))}");
        }
    }

    /// <summary>MUSISLAND_SELFTEST_ONLY=Pack — завантаження файлів для тексту: MUSISLAND_TEXTPACK вказує на локальний сервер з теками bad (підмінений файл), cut (обрив) і good.</summary>
    static async Task Pack()
    {
        var root = Environment.GetEnvironmentVariable("MUSISLAND_TEXTPACK");
        ((App)Application.Current).ShowSettings();
        await Wait(700);
        var w = Application.Current.Windows.OfType<SettingsWindow>().First();
        var box = w.ShotTextBox;
        Settings.Current.ShotText = true; // як після оновлення з версії, де все було вбудовано
        Check(!TextPack.On && box.IsChecked == false && ((string)box.Tag).Contains("20 МБ"), "без файлів текст має бути вимкнений: " + box.Tag);
        foreach (var kind in new[] { "bad", "cut", "none", "good" })
        {
            Environment.SetEnvironmentVariable("MUSISLAND_TEXTPACK", root + kind + "/");
            var steps = 0;
            void Count(double x) => steps++;
            TextPack.Progress += Count;
            box.IsChecked = true;
            box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(box.IsChecked == false && TextPack.Loading, kind + ": не почало завантажувати");
            for (var i = 0; i < 100 && TextPack.Loading; i++) await Wait(100);
            await Wait(200);
            TextPack.Progress -= Count;
            Notes.Add($"{kind}: кроків {steps}, {box.Tag}");
            Check((kind == "good") == (TextPack.On && box.IsChecked == true) && (kind == "good") != ((string)box.Tag).StartsWith("Не вдалося"), kind + ": не той підсумок");
        }
        Check(Directory.GetFiles(Path.GetDirectoryName(TextPack.At(TextPack.Engine))!, "*.new").Length == 0, "лишилися недокачані файли");
        var blank = BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgr32, null, new byte[64 * 64 * 4], 64 * 4);
        blank.Freeze();
        Check(await Task.Run(() => Ocr.Read(blank, default)) == "", "рушій не запустився");
        Notes.Add("рушій: " + string.Join(", ", System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>().Where(m => m.ModuleName.Contains("onnx", StringComparison.OrdinalIgnoreCase)).Select(m => m.FileName)));
        box.IsChecked = false;
        box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(!Settings.Current.ShotText && !TextPack.On && TextPack.Ready, "не вимикається");
    }

    /// <summary>MUSISLAND_SELFTEST_ONLY=Leak — чи повертається пам'ять після вікон: кожне відкриваємо й закриваємо кілька разів.</summary>
    static async Task Leak(MainWindow w)
    {
        async Task<long> Size() { await Wait(300); await MainWindow.Rest(); await Wait(300); await MainWindow.Rest(); using var p = System.Diagnostics.Process.GetCurrentProcess(); return p.PrivateMemorySize64 >> 20; }
        (Settings.Current.Search, Settings.Current.SearchFiles, Settings.Current.Shots) = (true, false, true);
        w.ApplySettings();
        await Wait(2000);
        async Task Try(string name, Func<Task> once)
        {
            var log = $"{await Size()}";
            for (var round = 0; round < 3; round++) { for (var i = 0; i < 4; i++) await once(); log += $" → {await Size()}"; }
            using var p = System.Diagnostics.Process.GetCurrentProcess();
            Notes.Add($"{name}: {log} МБ після кожних чотирьох; купа .NET {GC.GetTotalMemory(false) >> 20}");
        }
        await Try("знімки", async () => { w.ShowShot(); await Wait(350); w.CloseShots(); await Wait(150); });
        await Try("знімки з копією картинки", async () => { w.ShowShot(); await Wait(250); Application.Current.Windows.OfType<ShotWindow>().First().Render(); w.CloseShots(); await Wait(150); });
        await Try("пошук", async () => { w.ShowSearch(); await Wait(150); Application.Current.Windows.OfType<SearchWindow>().First().Type("te"); await Wait(500); Application.Current.Windows.OfType<SearchWindow>().First().Hide(); });
        await Try("вигляди пошуку", async () => { foreach (var l in new[] { "Island", "Glass" }) { Settings.Current.SearchLook = l; w.ShowSearch(); await Wait(250); Application.Current.Windows.OfType<SearchWindow>().First().Hide(); } });
        await Try("налаштування", async () => { ((App)Application.Current).ShowSettings(); await Wait(450); Application.Current.Windows.OfType<SettingsWindow>().First().Close(); await Wait(100); });
        // Як у людини: налаштування лишили відкритими, а самі роблять знімки. Прибирання має статися саме
        ((App)Application.Current).ShowSettings(); await Wait(1500);
        long Now() { using var p = System.Diagnostics.Process.GetCurrentProcess(); return p.PrivateMemorySize64 >> 20; }
        var start = Now(); long top = 0;
        for (var i = 0; i < 8; i++) { w.ShowShot(); await Wait(300); top = Math.Max(top, Now()); w.CloseShots(); await Wait(200); }
        var after = Now(); await Wait(5000);
        Notes.Add($"налаштування відкриті, 8 знімків: {start} → найбільше {top} → одразу {after} → за 5 с {Now()} МБ");
        Application.Current.Windows.OfType<SettingsWindow>().First().Close();
        await Try("буфер", async () => { w.ShowClipboardWindow(); await Wait(300); Application.Current.Windows.OfType<ClipboardWindow>().First().Hide(); });
    }

    /// <summary>Знімок: клавіша, вибір, позначки, готова картинка. У буфер не копіюємо — він людини.</summary>
    static async Task Shots(MainWindow w)
    {
        ShotWindow[] Open() => [.. Application.Current.Windows.OfType<ShotWindow>()];
        w.ShowShot(); await Wait(100);
        Check(Open().Length == 0, "знімок: відкрився, хоча вимкнений");
        Settings.Current.Shots = true;
        w.ApplySettings();
        var busy = ((App)Application.Current).ApplyHotkeys();
        await Wait(300);
        if (busy.Contains(HotkeyAction.Shot)) { Notes.Add("знімок: клавішу тримає інша копія ORBIT, відкриваю напряму"); w.ShowShot(); }
        else Native.Tap((byte)Hotkeys.PrintScreen);
        await Wait(900);
        var all = Open();
        Check(all.Length == System.Windows.Forms.Screen.AllScreens.Length, $"знімок: вікон {all.Length}, а моніторів {System.Windows.Forms.Screen.AllScreens.Length}");
        if (all.Length == 0) return;
        Check(!all.Any(x => x.Whole), "знімок: вікно суцільно накриває екран, браузери під ним блиматимуть");
        var win = all.FirstOrDefault(x => x.IsActive);
        Check(win != null, "знімок: вікно не отримало клавіатуру");
        win ??= all[0];
        void Stroke(params Point[] p) { win.Press(p[0]); foreach (var q in p.Skip(1)) win.Move(q, true); win.Release(); }
        Stroke(new(300, 250), new(500, 400), new(900, 620)); await Wait(150);
        Check(win.State is { Bar: true, Marks: 0 } && win.State.Sel == new Rect(300, 250, 600, 370), "знімок: ділянка " + win.State.Sel);
        foreach (var e in Interactive(win).ToList()) Reach(win, e, "знімок");
        var plain = win.Render();
        var k = plain.PixelWidth / 600.0;
        Stroke(new(600, 400), new(650, 450)); Check(win.State.Sel == new Rect(350, 300, 600, 370), "знімок: ділянка не їде");
        Stroke(new(950, 670), new(900, 620)); Check(win.State.Sel == new Rect(350, 300, 550, 320), "знімок: кут не тягнеться");
        win.TestUse(ShotTool.Arrow); Stroke(new(420, 560), new(600, 420));
        win.TestUse(ShotTool.Box); Stroke(new(610, 340), new(800, 430));
        win.TestUse(ShotTool.Marker); Stroke(new(420, 350), new(480, 352), new(560, 350));
        win.TestUse(ShotTool.Pen); Stroke(new(640, 500), new(660, 480), new(690, 520), new(720, 490));
        win.TestUse(ShotTool.Line); Stroke(new(640, 560), new(800, 560));
        win.TestUse(ShotTool.Text); win.Press(new(620, 380)); win.Release(); await Wait(100); win.TestText("Ось тут"); win.TestUse(ShotTool.None);
        win.TestUse(ShotTool.Blur); win.UpdateLayout();
        foreach (var e in Interactive(win).ToList()) Reach(win, e, "знімок, приховування");
        var y = 390;
        foreach (var kind in new[] { "White", "Black", "Pixels", "Blur" })
        {
            var knob = Interactive(win).First(e => e.Tag as string == kind);
            knob.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Check(Settings.Current.ShotCover == kind, $"знімок: вид «{kind}» не вибрався");
            Stroke(new(kind is "White" or "Pixels" ? 380 : 640, y), new(kind is "White" or "Pixels" ? 620 : 880, y + 60));
            if (kind is "Black") y += 90;
        }
        Check(win.State.Marks == 10, $"знімок: позначок {win.State.Marks} замість 10");
        win.UpdateLayout(); await Wait(200);
        var done = win.Render();
        Check(Math.Abs(done.PixelWidth - 550 * k) <= 1 && Math.Abs(done.PixelHeight - 320 * k) <= 1, $"знімок: розмір {done.PixelWidth}×{done.PixelHeight}");
        ShotWindow.Write(done, Path.Combine(Settings.Folder, "знімок-готовий.png"));
        var view = new RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        view.Render((Visual)win.Content);
        ShotWindow.Write(view, Path.Combine(Settings.Folder, "знімок-вікно.png"));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 40; i++) { win.TestUse(ShotTool.None); win.Press(new(500, 400)); win.Move(new(500 + i % 2 * 40, 400), true); win.UpdateLayout(); await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded); win.Release(); }
        Notes.Add($"знімок: крок перетягування {clock.Elapsed.TotalMilliseconds / 40:0.0} мс");
        // Текст: малюємо власну картинку, щоб знати відповідь; буфер людини не чіпаємо
        var words = new DrawingVisual();
        using (var dc = words.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new(0, 0, 460, 90));
            foreach (var (t, top) in new[] { ("Їжак і ґанок моєї хати", 10.0), ("Print Screen 2026", 50.0) })
                dc.DrawText(new FormattedText(t, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 18, Brushes.Black, 1), new(12, top));
        }
        var page = new RenderTargetBitmap(460, 90, 96, 96, PixelFormats.Pbgra32);
        page.Render(words); page.Freeze();
        clock.Restart();
        var read = await Task.Run(() => Ocr.Read(page, default));
        Notes.Add($"знімок: текст прочитано за {clock.ElapsedMilliseconds} мс: {read.ReplaceLineEndings(" | ")}");
        Check(read == "Їжак і ґанок моєї хати" + Environment.NewLine + "Print Screen 2026", "знімок: текст прочитано не так: " + read);
        win.Clear(); Stroke(new(300, 250), new(500, 400), new(900, 620)); win.Blot("Black");
        Check(await Task.Run(() => { var hid = win.Dispatcher.Invoke(() => win.Render(ink: false)); return Ocr.Read(hid, default); }) == "", "знімок: прихований текст прочитався");
        // Розмити весь екран: сусідні пікселі скрізь майже однакові, отже жодної літери не лишилося, навіть біля країв
        win.Clear(); Stroke(new(0, 0), new(500, 500), new(win.ActualWidth, win.ActualHeight));
        static int Sharp(BitmapSource s)
        {
            var (row, px) = (s.PixelWidth * 4, new byte[s.PixelWidth * 4 * s.PixelHeight]);
            s.CopyPixels(px, row, 0);
            var worst = 0;
            for (var i = 0; i < px.Length; i++) if (i % 4 != 3) worst = Math.Max(worst, Math.Max(i % row >= 4 ? Math.Abs(px[i] - px[i - 4]) : 0, i >= row ? Math.Abs(px[i] - px[i - row]) : 0));
            return worst;
        }
        var open = Sharp(win.Render());
        win.Blot("Blur"); win.UpdateLayout();
        var hidden = Sharp(win.Render());
        Notes.Add($"знімок: найбільша різниця сусідніх пікселів {open}, після розмиття {hidden}");
        Check(hidden <= 14, $"знімок: крізь розмиття видно деталі ({hidden})");
        foreach (var kind in new[] { "Pixels", "Black", "White" })
        {
            win.Clear(); Stroke(new(0, 0), new(500, 500), new(win.ActualWidth, win.ActualHeight));
            win.Blot(kind);
            var s = win.Render();
            var (row, px, cell, stray) = (s.PixelWidth * 4, new byte[s.PixelWidth * 4 * s.PixelHeight], (int)Math.Round(24 * k), 0);
            s.CopyPixels(px, row, 0);
            for (var i = 0; i < px.Length; i++)
                if (i % 4 != 3 && (kind == "Pixels" ? i % row / 4 % cell != 0 && px[i] != px[i - 4] || i / row % cell != 0 && px[i] != px[i - row] : px[i] != (kind == "Black" ? 0 : 255))) stray++;
            Check(stray == 0, $"знімок: «{kind}» пропускає оригінал ({stray})");
        }
        w.CloseShots(); await Wait(150);
        Check(Open().Length == 0, "знімок: вікна не закрились");
        clock.Restart(); w.ShowShot(); Notes.Add($"знімок: екран завмер за {clock.Elapsed.TotalMilliseconds:0} мс"); await Wait(300);
        w.ShowShot(); await Wait(150);
        Check(Open().Length == 0, "знімок: друге натискання не закриває");
        Settings.Current.Shots = false;
        w.ApplySettings(); ((App)Application.Current).ApplyHotkeys();
    }

    /// <summary>Острівець вимкнено: його немає на екрані, а пошук працює; увімкнули — повернувся.</summary>
    static async Task NoIsland(MainWindow w)
    {
        var was = w.IsVisible;
        (Settings.Current.Island, Settings.Current.Search, Settings.Current.SearchFiles) = (false, true, false);
        w.ApplySettings(); await Wait(700);
        Check(!w.IsVisible, "острівець вимкнено, а він на екрані");
        w.ToggleByUser(); await Wait(200);
        Check(!w.IsVisible, "вимкнений острівець з'явився від клавіші");
        w.ToggleByUser();
        w.ShowSearch(); await Wait(400);
        Check(Application.Current.Windows.OfType<SearchWindow>().Any(x => x.IsVisible), "без острівця не працює пошук");
        Application.Current.Windows.OfType<SearchWindow>().FirstOrDefault()?.Hide();
        (Settings.Current.Island, Settings.Current.Search, Settings.Current.SearchFiles) = (true, false, true);
        w.ApplySettings(); await Wait(700);
        Check(w.IsVisible == was, "увімкнений острівець не повернувся");
    }
}
#endif
