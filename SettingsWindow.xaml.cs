using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Musisland;

/// <summary>Значок строки настроек в стиле iOS: символ Segoe Fluent Icons и цвет квадратика.</summary>
public static class Row
{
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Row), new PropertyMetadata(null));
    public static readonly DependencyProperty IconBrushProperty =
        DependencyProperty.RegisterAttached("IconBrush", typeof(System.Windows.Media.Brush), typeof(Row), new PropertyMetadata(null));

    /// <summary>Приклади праворуч у рядку замість перемикача.</summary>
    public static readonly DependencyProperty ArtProperty = DependencyProperty.RegisterAttached("Art", typeof(object), typeof(Row), new PropertyMetadata(null));
    public static void SetArt(DependencyObject o, object? v) => o.SetValue(ArtProperty, v);

    /// <summary>Другий, тихіший рядок у випадному списку.</summary>
    public static readonly DependencyProperty NoteProperty = DependencyProperty.RegisterAttached("Note", typeof(string), typeof(Row), new PropertyMetadata(null));
    public static string? GetNote(DependencyObject o) => (string?)o.GetValue(NoteProperty);
    public static void SetNote(DependencyObject o, string? v) => o.SetValue(NoteProperty, v);

    public static string? GetIcon(DependencyObject o) => (string?)o.GetValue(IconProperty);
    public static void SetIcon(DependencyObject o, string? v) => o.SetValue(IconProperty, v);
    public static System.Windows.Media.Brush? GetIconBrush(DependencyObject o) => (System.Windows.Media.Brush?)o.GetValue(IconBrushProperty);
    public static void SetIconBrush(DependencyObject o, System.Windows.Media.Brush? v) => o.SetValue(IconBrushProperty, v);
}

public partial class SettingsWindow : Window
{
    readonly MainWindow _widget;
    readonly Dictionary<HotkeyAction, TextBox> _hotkeyBoxes = new();
    readonly bool _ready; // контролы шлют события ещё при заполнении — игнорируем
    bool _fillingPlayers;  // то же для списка плееров (он заполняется асинхронно)

    static App App => (App)Application.Current;

    public SettingsWindow(MainWindow widget)
    {
        ThemeMode = Theme.IsLight ? ThemeMode.Light : ThemeMode.Dark; // до розмітки: інакше повзунки й прокрутка лишаються старого вигляду
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height); // на низькому екрані меню прокручується
        Theme.Apply(this);
        _widget = widget;
        var s = Settings.Current;
        SettingsLookBox.SelectedValue = s.SettingsLook;
        ShowTimes.IsChecked = s.ShowTimes;
        ShowButtons.IsChecked = s.ShowButtons;
        AccentFromCover.IsChecked = s.AccentFromCover;
        SnapToEdges.IsChecked = s.SnapToEdges;
        IslandOnBox.IsChecked = s.Island;
        IslandMode.IsChecked = s.IslandMode;
        IdleNotchBox.IsChecked = s.IdleNotch;
        StayOpenBox.IsChecked = s.StayOpen;
        MusicStripBox.SelectedValue = s.MusicStrip;
        StripStyleBox.SelectedValue = s.StripStyle;
        FlowStyleBox.SelectedValue = s.FlowStyle;
        LiquidIslandBox.IsChecked = s.LiquidIsland;
        StripRimBox.IsChecked = s.StripColorRim;
        PillEqualizer.IsChecked = s.PillEqualizer;
        BeatPulse.IsChecked = s.BeatPulse;
        ShuffleRepeat.IsChecked = s.ShuffleRepeat;
        Swipes.IsChecked = s.Swipes;
        AnimatedBackground.IsChecked = s.AnimatedBackground;
        EqPlayerOnly.IsChecked = s.EqPlayerOnly;
        LyricsDoubleClick.IsChecked = s.LyricsDoubleClick;
        CollectStats.IsChecked = s.CollectStats;
        LyricWave.IsChecked = s.LyricWave;
        KaraokeWords.IsChecked = s.KaraokeWords;
        MarqueeBox.IsChecked = s.Marquee;
        PauseShrink.IsChecked = s.PauseShrink;
        GpuRendering.IsChecked = s.GpuRendering;
        ShelfBox.IsChecked = s.Shelf;
        ShelfRemember.IsChecked = s.ShelfRemember;
        AirBridgeBox.IsChecked = s.AirBridge;
        ClipBox.IsChecked = s.ClipboardHistory;
        ShelfMagnetBox.IsChecked = s.ShelfMagnet;
        QuickActionsBox.IsChecked = s.QuickActions;
        QuickNextBox.IsChecked = s.QuickActionsNextToOriginal;
        ClipWindowBox.IsChecked = s.ClipboardWindow;
        ReplaceWinVBox.IsChecked = s.ReplaceWinV;
        SearchBox.IsChecked = s.Search;
        SearchFilesBox.IsChecked = s.SearchFiles;
        SearchWebBox.IsChecked = s.SearchWeb;
        SearchLookBox.SelectedValue = s.SearchLook;
        ShotsBox.IsChecked = s.Shots;
        ShotTextBox.IsChecked = TextPack.On;
        ShotTextNote();
        if (TextPack.Loading) GetShotText(); // вікно закривали, а завантаження триває
        ClipQueueBox.IsChecked = s.ClipboardQueue;
        BridgeShelfBox.IsChecked = s.BridgeToShelf;
        TransferGlowBox.IsChecked = s.TransferGlow;
        StackGridBox.IsChecked = s.StackGrid;
        TabIconsBox.IsChecked = s.TabIcons;
        EcoModeBox.SelectedValue = s.EcoMode;
        LookBox.SelectedValue = s.IslandLook;
        ButtonSpringBox.IsChecked = s.ButtonSpring;
        TitleRollBox.IsChecked = s.TitleRoll;
        CoverFlyBox.IsChecked = s.CoverFly;
        CoverFlipBox.IsChecked = s.CoverFlip;
        LiveBarBox.IsChecked = s.LiveBar;
        ShelfMotionBox.IsChecked = s.ShelfMotion;
        TipsBox.IsChecked = s.Tips;
        ShelfHoverBox.SelectedValue = s.ShelfHover;
        ShelfChipBox.IsChecked = s.ShelfChip;
        ClipMotionBox.IsChecked = s.ClipMotion;
        ClipPreviewBox.IsChecked = s.ClipPreview;
        ClipMultiBox.IsChecked = s.ClipMulti;
        DropFallBox.IsChecked = s.DropFall;
        TabSlideBox.IsChecked = s.TabSlide;
        LiveLogoBox.IsChecked = s.LiveLogo;
        TransferPopBox.IsChecked = s.TransferPop;
        WidgetCalendarCheck.IsChecked = s.WidgetCalendar;
        WidgetRatesCheck.IsChecked = s.WidgetRates;
        StripVolumeBox.IsChecked = s.StripVolume;
        StripTrackBox.IsChecked = s.StripTrack;
        TimerOutlineBox.IsChecked = s.TimerOutline;
        HideOffTabsBox.IsChecked = s.HideOffTabs;
        WidgetsBox.IsChecked = s.Widgets;
        WidgetTimerCheck.IsChecked = s.WidgetTimer;
        WidgetSystemCheck.IsChecked = s.WidgetSystem;
        WidgetServerCheck.IsChecked = s.WidgetServer;
        ServerHostBox.Text = s.ServerHost ?? "";
        WidgetWeatherCheck.IsChecked = s.WidgetWeather;
        // Віджети можна перемкнути і в самому острівці — звіряємося, щоб не записати старе
        Activated += (_, _) =>
        {
            var now = Settings.Current;
            (WidgetWeatherCheck.IsChecked, WidgetTimerCheck.IsChecked, WidgetSystemCheck.IsChecked, WidgetServerCheck.IsChecked) = (now.WidgetWeather, now.WidgetTimer, now.WidgetSystem, now.WidgetServer);
            (WidgetCalendarCheck.IsChecked, WidgetRatesCheck.IsChecked) = (now.WidgetCalendar, now.WidgetRates);
        };
        WeatherMotionBox.IsChecked = s.WeatherMotion;
        WeatherCityBox.Text = s.WeatherCity ?? "";
        ShowMonitor();
        ShowTheme();
        LivenButtons();
        // Список рівно під кнопкою (або над нею, якщо внизу немає місця): звичайне Bottom зсуває його за налаштуванням Windows «меню праворуч»
        foreach (var box in new[] { PlayerBox, EcoModeBox })
        {
            box.ApplyTemplate();
            ((Popup)box.Template.FindName("PART_Popup", box)).CustomPopupPlacementCallback = (sheet, button, _) =>
            {
                // Відлік — від поля під тінь (14); висоту дають уже стиснутою на 0,9 — з неї починається поява
                var k = button.Width / box.ActualWidth;
                return [new(new Point(-14 * k, button.Height - 7 * k), PopupPrimaryAxis.Horizontal), new(new Point(-14 * k, -21 * k - sheet.Height / 0.9), PopupPrimaryAxis.Horizontal)];
            };
        }
        PreviewMouseMove += (_, e) => Logo.Notice(e.GetPosition(Logo));
        Brand.Background = Brushes.Transparent; // щоб ловити мишку й між літерами
        Brand.MouseEnter += (_, _) => Logo.Poke(click: false);
        Brand.MouseLeftButtonDown += (_, _) => Logo.Poke(click: true);
        Settings.Saved += ShowSaved;
        Closed += (_, _) => Settings.Saved -= ShowSaved;
        ShowClipRows();
        ShowBridgeRows();
        AutoUpdateCheck.IsChecked = s.AutoUpdateCheck;
        UpdateNewsBox.IsChecked = s.UpdateNews;
        UpdateStatus.Text = Updater.Configured ? $"Встановлено версію {Updater.Current}." : "Перевірка оновлень запрацює після публікації на GitHub.";
        HideInGames.IsChecked = s.HideInGames;
        ExpandOnTrackChange.IsChecked = s.ExpandOnTrackChange;
        LyricsBox.IsChecked = s.Lyrics;
        LyricsInPill.IsChecked = s.LyricsInPill;
        WheelVolume.IsChecked = s.WheelVolume;
        WidgetOpacity.Value = s.WidgetOpacity;
        ScaleSlider.Value = s.Scale;
        CornerSlider.Value = s.CornerRadius;
        AutostartBox.IsChecked = Autostart.Enabled;
        BuildHotkeyRows();
        ShowHotkeyErrors(App.ApplyHotkeys());
        _ = FillPlayersAsync();
        Closed += (_, _) => App.ApplyHotkeys(); // на случай, если окно закрыли с фокусом в поле клавиши
        ShowSliderValues(); // после того, как ползункам выставлены сохранённые значения
        _ready = true;
        InitPreviews();
        InitFeatures();
        Nav.SelectedIndex = 0;
    }

    void SettingsLook_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || SettingsLookBox.SelectedValue is not string look || look == Settings.Current.SettingsLook) return;
        Settings.Current.SettingsLook = look;
        Settings.Current.Save();
        Dispatcher.BeginInvoke(() => App.ReopenSettings(Nav.SelectedIndex));
    }

    /// <summary>«Збережено» внизу вікна. Показуємо лише те, що змінили тут, а не фонові збереження острівця.</summary>
    void ShowSaved(bool ok)
    {
        if (!_ready || !IsActive && ok) return;
        if (ok) Logo.Cheer();
        SavedMark.Text = ok ? "\uE73E" : "\uE783";
        SavedMark.Foreground = new SolidColorBrush(ok ? Color.FromRgb(0x30, 0xD1, 0x58) : Color.FromRgb(0xFF, 0x69, 0x61));
        SavedText.Text = ok ? "Збережено" : "Не вдалося зберегти: перевірте, чи є місце на диску";
        var stay = ok ? 1500 : 5000;
        DoubleAnimationUsingKeyFrames Keys(double shown, double hidden) => new()
        {
            KeyFrames = { new EasingDoubleKeyFrame(shown, TimeSpan.FromMilliseconds(180), new QuadraticEase { EasingMode = EasingMode.EaseOut }), new DiscreteDoubleKeyFrame(shown, TimeSpan.FromMilliseconds(stay)), new EasingDoubleKeyFrame(hidden, TimeSpan.FromMilliseconds(stay + 260)) },
        };
        SavedPill.BeginAnimation(OpacityProperty, Keys(1, 0));
        SavedRise.BeginAnimation(TranslateTransform.YProperty, Keys(0, 10));
    }

#if DEBUG
    /// <summary>MUSISLAND_SWITCH=click: той самий шлях, що й у мишки, — що лежить під точкою, натискання, відпускання, — тричі поспіль.</summary>
    internal async Task TestDropDown(ComboBox box)
    {
        var log = "";
        var sheet = (FrameworkElement)((Popup)box.Template.FindName("PART_Popup", box)).Child;
        await Task.Delay(300);
        for (var i = 0; i < 3; i++)
        {
            var hit = InputHitTest(box.TranslatePoint(new Point(box.ActualWidth / 2, box.ActualHeight / 2), this)) as UIElement;
            foreach (var kind in new[] { MouseLeftButtonDownEvent, MouseLeftButtonUpEvent })
                hit?.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = kind == MouseLeftButtonDownEvent ? Mouse.MouseDownEvent : Mouse.MouseUpEvent });
            await Task.Delay(600);
            log += $"{i}: під мишкою {hit?.GetType().Name} у {(hit as FrameworkElement)?.TemplatedParent?.GetType().Name}, відкрито {box.IsDropDownOpen}, видимість {sheet.Opacity:0.##}, висота {sheet.ActualHeight:0}, рядків {box.Items.Count}\n";
            if (box.IsDropDownOpen && box.ItemContainerGenerator.ContainerFromIndex((box.SelectedIndex + 1) % box.Items.Count) is ComboBoxItem row)
            {
                var name = row.Content;
                var over = row.InputHitTest(new Point(row.ActualWidth / 2, row.ActualHeight / 2)) as UIElement;
                foreach (var kind in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent })
                    over?.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = kind });
                await Task.Delay(200);
                log += $"   клік по «{name}» → вибрано «{(box.SelectedItem as ComboBoxItem)?.Content}», відкрито {box.IsDropDownOpen}\n";
            }
            box.IsDropDownOpen = false;
            await Task.Delay(300);
        }
        System.IO.File.WriteAllText(Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_SETTINGS") + ".click.txt", log);
    }
#endif

    void ExportSettings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Куди зберегти копію", FileName = $"ORBIT налаштування {DateTime.Now:yyyy-MM-dd}.json", Filter = "Копія налаштувань|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        try { Settings.Current.Export(dlg.FileName); ShowSaved(true); }
        catch (Exception x) when (x is System.IO.IOException or UnauthorizedAccessException) { MessageBox.Show(this, "Не вдалося записати файл. Спробуйте іншу папку.", "Копія налаштувань", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    void ImportSettings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Копія налаштувань", Filter = "Копія налаштувань|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        if (MessageBox.Show(this, "Замінити всі теперішні налаштування тими, що в копії?", "Відновлення", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!Settings.Current.Import(dlg.FileName)) { MessageBox.Show(this, "Цей файл не схожий на копію налаштувань. Нічого не змінено.", "Відновлення", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Settings.Current.Save();
        Theme.Refresh();
        _widget.ApplySettings();
        Dispatcher.BeginInvoke(() => App.ReopenSettings(Nav.SelectedIndex)); // вікно, відкрите наново, покаже все відновлене
    }

    /// <summary>Кнопки вікна оживають під мишкою: коло пружно росте, а значок робить свій рух — вниз, ширше, пів оберту.</summary>
    void LivenButtons()
    {
        void Liven(Button b, DependencyProperty[] moves, double to)
        {
            b.ApplyTemplate();
            // Перетворення створюємо тут: у шаблоні вони заморожені, і анімація на них впала б
            var group = new TransformGroup { Children = { new ScaleTransform(), new RotateTransform(), new TranslateTransform() } };
            var bg = new ScaleTransform();
            ((FrameworkElement)b.Template.FindName("Glyph", b)).RenderTransform = group;
            ((FrameworkElement)b.Template.FindName("Bg", b)).RenderTransform = bg;
            void Go(Animatable what, DependencyProperty p, double value) => what.BeginAnimation(p, new DoubleAnimation(value, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 320 : 1))
                { EasingFunction = new BackEase { Amplitude = 0.9, EasingMode = EasingMode.EaseOut } });
            void Set(double size, bool on)
            {
                Go(bg, ScaleTransform.ScaleXProperty, size);
                Go(bg, ScaleTransform.ScaleYProperty, size);
                foreach (var p in moves)
                    Go(group.Children.First(t => p.OwnerType.IsInstanceOfType(t)), p, on ? to : p.OwnerType == typeof(ScaleTransform) ? 1 : 0);
            }
            b.MouseEnter += (_, _) => Set(1.14, true);
            b.MouseLeave += (_, _) => Set(1, false);
            b.PreviewMouseLeftButtonDown += (_, _) => Set(0.9, true);
            b.PreviewMouseLeftButtonUp += (_, _) => Set(b.IsMouseOver ? 1.14 : 1, b.IsMouseOver);
        }
        Liven(MinBtn, [TranslateTransform.YProperty], 3);
        Liven(MaxBtn, [ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty], 1.3);
        Liven(CloseBtn, [RotateTransform.AngleProperty], 180);
    }

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    void Window_StateChanged(object? sender, EventArgs e)
    {
        var max = WindowState == WindowState.Maximized;
        Shell.Margin = new Thickness(max ? 7 : 0); // розгорнуте вікно Windows виносить на товщину рамки за екран
        MaxBtn.Content = max ? "\uE923" : "\uE922";
        System.Windows.Automation.AutomationProperties.SetName(MaxBtn, max ? "Відновити розмір" : "Розгорнути");
    }

    void Nav_Changed(object sender, SelectionChangedEventArgs e)
    {
        for (var i = 0; i < Pages.Children.Count; i++)
            Pages.Children[i].Visibility = i == Nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = (Nav.SelectedItem as ListBoxItem)?.Content as string;
        PageScroll.ScrollToTop();
        Logo.Peer();
    }

    void WeatherCity_LostFocus(object sender, RoutedEventArgs e)
    {
        Settings.Current.WeatherCity = WeatherCityBox.Text.Trim() is { Length: > 0 } c ? c : null;
        Settings.Current.Save();
        _widget.ApplySettings();
    }

    void ServerHost_LostFocus(object sender, RoutedEventArgs e)
    {
        Settings.Current.ServerHost = ServerHostBox.Text.Trim() is { Length: > 0 } h ? h : null;
        Settings.Current.Save();
        _widget.ApplySettings();
    }

    void ShowTheme() => ThemeButton.Content = "Тема вікон: " + Settings.Current.Theme switch { "Dark" => "темна", "Light" => "світла", _ => "як у системі" };

    void Theme_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.Theme = Settings.Current.Theme switch { "System" => "Dark", "Dark" => "Light", _ => "System" };
        Settings.Current.Save();
        Theme.Refresh();
        ShowTheme();
    }

    void ShowMonitor()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var i = Settings.Current.IslandMonitor;
        MonitorButton.Content = "Монітор острівця: " + (i < 0 || i >= screens.Length ? "той, де він зараз"
            : $"{i + 1} — {screens[i].Bounds.Width}×{screens[i].Bounds.Height}{(screens[i].Primary ? " (основний)" : "")}");
    }

    void Monitor_Click(object sender, RoutedEventArgs e)
    {
        var count = System.Windows.Forms.Screen.AllScreens.Length;
        var i = Settings.Current.IslandMonitor + 1;
        Settings.Current.IslandMonitor = i >= count ? -1 : i; // по колу: «де зараз» → 1 → 2 → … → «де зараз»
        Settings.Current.Save();
        _widget.ApplySettings();
        ShowMonitor();
    }

    void ShowClipRows()
    {
        var d = Settings.Current.ClipboardDays;
        ClipDaysButton.Content = "Зберігати незакріплене: " + (d switch { 0 => "без обмеження", 1 => "1 день", 7 => "7 днів", _ => $"{d} днів" });
        ClipExcludedText.Text = "Ніколи не записувати з: " + (Settings.Current.ClipboardExcludedApps ?? "—").Replace(",", ", ");
    }

    void ClipDays_Click(object sender, RoutedEventArgs e)
    {
        int[] steps = [1, 7, 30, 0];
        var i = Array.IndexOf(steps, Settings.Current.ClipboardDays);
        Settings.Current.ClipboardDays = steps[(i + 1) % steps.Length];
        Settings.Current.Save();
        _widget.ApplySettings();
        ShowClipRows();
    }

    void ClipClearAll_Click(object sender, RoutedEventArgs e)
    {
        // Незворотна дія — питаємо
        if (MessageBox.Show(this, "Видалити всю історію буфера обміну, разом із закріпленими записами? Це не можна скасувати.",
                "Історія буфера", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        var n = _widget.ClearAllClips();
        ClipClearAllButton.Content = $"Видалено записів: {n}";
    }

    void ShowBridgeRows()
    {
        var folder = Settings.Current.AirBridgeFolder is { Length: > 0 } f ? f
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ORBIT");
        BridgeFolderButton.Content = $"Папка для отриманих: {folder}";
        ForgetTrustedButton.Content = $"Забути довірені пристрої ({_widget.TrustedCount})";
    }

    void BridgeFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Куди зберігати файли з iPhone", UseDescriptionForTitle = true };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        Settings.Current.AirBridgeFolder = dlg.SelectedPath;
        Settings.Current.Save();
        _widget.ApplySettings();
        ShowBridgeRows();
    }

    void PreviewTransfer_Click(object sender, RoutedEventArgs e) => _widget.PreviewTransfer();

    void ForgetTrusted_Click(object sender, RoutedEventArgs e)
    {
        _widget.ForgetTrustedDevices();
        ShowBridgeRows();
    }

    // Изменения применяются сразу — виджет меняется прямо во время настройки.
    void Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var s = Settings.Current;
        s.ShowTimes = ShowTimes.IsChecked == true;
        s.ShowButtons = ShowButtons.IsChecked == true;
        s.AccentFromCover = AccentFromCover.IsChecked == true;
        s.SnapToEdges = SnapToEdges.IsChecked == true;
        s.Island = IslandOnBox.IsChecked == true;
        s.IslandMode = IslandMode.IsChecked == true;
        s.StayOpen = StayOpenBox.IsChecked == true;
        s.IdleNotch = IdleNotchBox.IsChecked == true;
        s.MusicStrip = MusicStripBox.SelectedValue as string ?? "Auto";
        s.StripStyle = StripStyleBox.SelectedValue as string ?? "Liquid";
        s.FlowStyle = FlowStyleBox.SelectedValue as string ?? "Funnel";
        s.LiquidIsland = LiquidIslandBox.IsChecked == true;
        s.StripColorRim = StripRimBox.IsChecked == true;
        s.PillEqualizer = PillEqualizer.IsChecked == true;
        s.BeatPulse = BeatPulse.IsChecked == true;
        s.ShuffleRepeat = ShuffleRepeat.IsChecked == true;
        s.Swipes = Swipes.IsChecked == true;
        s.AnimatedBackground = AnimatedBackground.IsChecked == true;
        s.EqPlayerOnly = EqPlayerOnly.IsChecked == true;
        s.LyricsDoubleClick = LyricsDoubleClick.IsChecked == true;
        s.CollectStats = CollectStats.IsChecked == true;
        s.LyricWave = LyricWave.IsChecked == true;
        s.KaraokeWords = KaraokeWords.IsChecked == true;
        s.Marquee = MarqueeBox.IsChecked == true;
        s.PauseShrink = PauseShrink.IsChecked == true;
        s.GpuRendering = GpuRendering.IsChecked == true;
        s.Shelf = ShelfBox.IsChecked == true;
        s.ShelfRemember = ShelfRemember.IsChecked == true;
        s.AirBridge = AirBridgeBox.IsChecked == true;
        s.ClipboardHistory = ClipBox.IsChecked == true;
        s.ShelfMagnet = ShelfMagnetBox.IsChecked == true;
        s.QuickActions = QuickActionsBox.IsChecked == true;
        s.QuickActionsNextToOriginal = QuickNextBox.IsChecked == true;
        s.ClipboardWindow = ClipWindowBox.IsChecked == true;
        s.ReplaceWinV = ReplaceWinVBox.IsChecked == true;
        s.Search = SearchBox.IsChecked == true;
        s.SearchFiles = SearchFilesBox.IsChecked == true;
        s.SearchWeb = SearchWebBox.IsChecked == true;
        s.SearchLook = SearchLookBox.SelectedValue as string ?? "Glass";
        s.Shots = ShotsBox.IsChecked == true;
        s.ShotText = ShotTextBox.IsChecked == true;
        s.ClipboardQueue = ClipQueueBox.IsChecked == true;
        s.BridgeToShelf = BridgeShelfBox.IsChecked == true;
        s.TransferGlow = TransferGlowBox.IsChecked == true;
        s.StackGrid = StackGridBox.IsChecked == true;
        s.TabIcons = TabIconsBox.IsChecked == true;
        s.IslandLook = LookBox.SelectedValue as string ?? "Black";
        s.ButtonSpring = ButtonSpringBox.IsChecked == true;
        s.TitleRoll = TitleRollBox.IsChecked == true;
        s.EcoMode = EcoModeBox.SelectedValue as string ?? "Auto";
        s.CoverFly = CoverFlyBox.IsChecked == true;
        s.CoverFlip = CoverFlipBox.IsChecked == true;
        s.ShelfHover = ShelfHoverBox.SelectedValue as string ?? "Fan";
        s.ShelfChip = ShelfChipBox.IsChecked == true;
        s.ClipMotion = ClipMotionBox.IsChecked == true;
        s.ClipPreview = ClipPreviewBox.IsChecked == true;
        s.ClipMulti = ClipMultiBox.IsChecked == true;
        s.Tips = TipsBox.IsChecked == true;
        s.ShelfMotion = ShelfMotionBox.IsChecked == true;
        s.LiveBar = LiveBarBox.IsChecked == true;
        s.DropFall = DropFallBox.IsChecked == true;
        s.TabSlide = TabSlideBox.IsChecked == true;
        s.StripVolume = StripVolumeBox.IsChecked == true;
        s.StripTrack = StripTrackBox.IsChecked == true;
        s.TimerOutline = TimerOutlineBox.IsChecked == true;
        s.HideOffTabs = HideOffTabsBox.IsChecked == true;
        s.Widgets = WidgetsBox.IsChecked == true;
        s.LiveLogo = LiveLogoBox.IsChecked == true;
        s.TransferPop = TransferPopBox.IsChecked == true;
        s.WidgetCalendar = WidgetCalendarCheck.IsChecked == true;
        s.WidgetRates = WidgetRatesCheck.IsChecked == true;
        s.WidgetTimer = WidgetTimerCheck.IsChecked == true;
        s.WidgetSystem = WidgetSystemCheck.IsChecked == true;
        s.WidgetServer = WidgetServerCheck.IsChecked == true;
        s.WidgetWeather = WidgetWeatherCheck.IsChecked == true;
        s.WeatherMotion = WeatherMotionBox.IsChecked == true;
        ShowSliderValues();
        s.AutoUpdateCheck = AutoUpdateCheck.IsChecked == true;
        s.UpdateNews = UpdateNewsBox.IsChecked == true;
        s.HideInGames = HideInGames.IsChecked == true;
        s.ExpandOnTrackChange = ExpandOnTrackChange.IsChecked == true;
        s.Lyrics = LyricsBox.IsChecked == true;
        s.LyricsInPill = LyricsInPill.IsChecked == true;
        s.WheelVolume = WheelVolume.IsChecked == true;
        s.WidgetOpacity = WidgetOpacity.Value;
        s.Scale = ScaleSlider.Value;
        s.CornerRadius = CornerSlider.Value;
        s.HotkeyToggle = _hotkeyBoxes[HotkeyAction.Toggle].Text;
        s.HotkeyPlayPause = _hotkeyBoxes[HotkeyAction.PlayPause].Text;
        s.HotkeyNext = _hotkeyBoxes[HotkeyAction.Next].Text;
        s.HotkeyPrev = _hotkeyBoxes[HotkeyAction.Prev].Text;
        s.HotkeyPasteNext = _hotkeyBoxes[HotkeyAction.PasteNext].Text;
        s.HotkeyClipboard = _hotkeyBoxes[HotkeyAction.ShowClipboard].Text;
        s.HotkeyStrip = _hotkeyBoxes[HotkeyAction.Strip].Text;
        s.HotkeySearch = _hotkeyBoxes[HotkeyAction.Search].Text;
        s.HotkeyShot = _hotkeyBoxes[HotkeyAction.Shot].Text;
        s.Save();
        if (Autostart.Enabled != (AutostartBox.IsChecked == true))
            Autostart.Enabled = AutostartBox.IsChecked == true;
        _widget.ApplySettings();
        if (sender == LookBox) _widget.ShowOffLook();
        if (sender is CheckBox) ShowHotkeyErrors(App.ApplyHotkeys()); // вимкнули функцію — звільняємо її гарячу клавішу
    }

    void SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Changed(sender, e);

    void ShowSliderValues()
    {
        OpacityValue.Text = $"{WidgetOpacity.Value * 100:0}%";
        ScaleValue.Text = $"{ScaleSlider.Value * 100:0}%";
        CornerValue.Text = $"{CornerSlider.Value:0}";
    }

    void ResetPosition_Click(object sender, RoutedEventArgs e) => _widget.ResetPosition();

    // ---------- Текст зі знімка: окреме завантаження ----------

    void ShotText_Click(object sender, RoutedEventArgs e)
    {
        if (ShotTextBox.IsChecked != true || TextPack.Ready) { Changed(sender, e); return; }
        ShotTextBox.IsChecked = false; // увімкнеться сам, щойно файли будуть на місці
        if (!TextPack.Loading) GetShotText();
    }

    async void GetShotText()
    {
        void Show(double done) => Dispatcher.BeginInvoke(() => { if (TextPack.Loading) ShotTextBox.Tag = $"Завантажую… {done:0%}"; });
        TextPack.Progress += Show;
        ShotTextBox.Tag = "Завантажую…";
        var ok = await TextPack.GetAsync();
        TextPack.Progress -= Show;
        if (ok) { Settings.Current.ShotText = true; Settings.Current.Save(); ShotTextBox.IsChecked = true; } // і тоді, коли вікно вже закрили
        ShotTextNote(ok ? null : "Не вдалося завантажити, спробуйте ще");
    }

    void ShotTextNote(string? problem = null) => ShotTextBox.Tag = problem ?? (TextPack.Ready ? "Копіює текст із ділянки, Ctrl+T" : $"Увімкнення завантажить {TextPack.Megabytes} МБ з GitHub"); // один рядок: інакше на сторінці «Функції» виростають усі картки

    async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateStatus.Text = "Перевіряю…";
        var r = await App.CheckForUpdatesAsync(notify: false);
        UpdateStatus.Text = r != null ? $"Доступна версія {r.Version} (у вас {Updater.Current})."
            : Updater.Configured ? $"У вас остання версія ({Updater.Current})." : "Перевірка запрацює після публікації на GitHub.";
        InstallUpdateButton.Visibility = r != null ? Visibility.Visible : Visibility.Collapsed;
        CheckUpdateButton.IsEnabled = true;
        NewsButton.Content = r != null ? $"Що нового у версії {r.Version}" : "Що нового в цій версії";
    }

    async void News_Click(object sender, RoutedEventArgs e) => await App.ShowNewsAsync(NewsButton.Content is "Що нового в цій версії" ? null : App.Update);

    async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        InstallUpdateButton.IsEnabled = false;
        UpdateStatus.Text = "Завантажую й перевіряю інсталятор…";
        if (!await App.InstallUpdateAsync())
        {
            UpdateStatus.Text = "Не вдалося завантажити оновлення. Спробуйте пізніше.";
            InstallUpdateButton.IsEnabled = true;
        }
    }

    // ---------- Плеер ----------

    async Task FillPlayersAsync()
    {
        var players = await _widget.GetPlayersAsync(); // спершу дочекатися: відкритий список не має блимати порожнім
        var preferred = Settings.Current.PreferredPlayer;
        _fillingPlayers = true;
        PlayerBox.Items.Clear();
        void Add(string icon, string name, string? note, string? id)
        {
            var item = new ComboBoxItem { Content = name, Tag = id };
            Row.SetIcon(item, icon);
            Row.SetNote(item, note);
            PlayerBox.Items.Add(item);
        }
        Add("\uE945", "Автоматично", "Показує те, що грає зараз", null);
        foreach (var p in players) Add("\uE8D6", p.App, p.Track.Length > 0 ? p.Track : null, p.Id);
        // Выбранный плеер сейчас закрыт — всё равно показываем его, чтобы выбор не «пропадал».
        if (preferred != null && players.All(p => p.Id != preferred)) Add("\uE8D6", MainWindow.AppName(preferred), "Зараз не запущено", preferred);
        PlayerBox.SelectedItem = PlayerBox.Items.Cast<ComboBoxItem>().First(i => (string?)i.Tag == preferred);
        _fillingPlayers = false;
    }

    void Player_DropDownOpened(object? sender, EventArgs e) => _ = FillPlayersAsync();

    void Player_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_fillingPlayers && PlayerBox.SelectedItem is ComboBoxItem item) _widget.SetPlayer((string?)item.Tag);
    }

    // ---------- Горячие клавиши ----------

    void BuildHotkeyRows()
    {
        var row = 0;
        foreach (var (action, text) in Settings.Current.HotkeyMap())
        {
            var label = new TextBlock { Text = Hotkeys.Name(action), VerticalAlignment = VerticalAlignment.Center };
            var box = new TextBox { Text = text, IsReadOnly = true, IsReadOnlyCaretVisible = false, Margin = new Thickness(0, 3, 0, 3) };
            box.PreviewKeyDown += Hotkey_KeyDown;
            box.PreviewKeyUp += (o, e) => { if (e.Key == Key.PrintScreen) Hotkey_KeyDown(o, e); }; // про цю клавішу Windows каже лише при відпусканні
            box.GotKeyboardFocus += (_, _) => App.SuspendHotkeys(); // иначе нажатие перехватит старое сочетание
            box.LostKeyboardFocus += (_, _) => ShowHotkeyErrors(App.ApplyHotkeys());
            Grid.SetRow(label, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            HotkeyGrid.Children.Add(label);
            HotkeyGrid.Children.Add(box);
            _hotkeyBoxes[action] = box;
            row++;
        }
    }

    void Hotkey_KeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true; // поле только «ловит» сочетание, печатать в нём нельзя
        var box = (TextBox)sender;
        var key = e.Key == Key.System ? e.SystemKey : e.Key; // с Alt WPF присылает Key.System
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return; // ждём основную клавишу

        if (key is Key.Back or Key.Delete) box.Text = "";
        else if (Hotkeys.Format(key, Keyboard.Modifiers) is { } text)
        {
            // Одно сочетание — одно действие: убираем его из других полей.
            foreach (var other in _hotkeyBoxes.Values)
                if (other != box && other.Text == text) other.Text = "";
            box.Text = text;
        }
        else
        {
            HotkeyError.Text = "Потрібен модифікатор: Ctrl, Alt, Shift або Win.";
            return;
        }
        HotkeyError.Text = "";
        Changed(sender, e);
    }

    void ShowHotkeyErrors(List<HotkeyAction> failed) =>
        HotkeyError.Text = failed.Count == 0 ? ""
            : "Не вдалося призначити (зайнято іншою програмою або Windows): " + string.Join(", ", failed.Select(Hotkeys.Name));
}
