using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using RepeatMode = Windows.Media.MediaPlaybackAutoRepeatMode;

namespace Musisland;

public partial class MainWindow : Window
{
    const double ShadowMargin = 20; // = Root.Margin в XAML

    SessionManager? _manager;
    Session? _session;
    // Раз в секунду: время меняется ежесекундно, а полоса за секунду сдвигается на ~2 px — чаще незаметно.
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    // Снимок таймлайна: позиция _pos была в момент _posAt, дальше досчитываем сами.
    TimeSpan _start, _pos, _end;
    DateTimeOffset _posAt;
    bool _playing, _canSeek, _seeking, _shown, _userHidden, _shuffle;
    RepeatMode _repeat;
    double _rate = 1;
    string? _trackKey;
    byte[]? _coverBytes;
    Color _accent = Colors.White;

    // Режим «островок»
    const double CardWidth = 360, PillWidth = 240, PillHeight = 40;
    bool _island, _expanded = true;
    double _fullHeight;
    bool _notch; // згорнутий острівець — тонка смужка (коли саме — див. StripWanted)
    readonly DispatcherTimer _dwellTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _collapseTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    // Стартовый Rect обязателен: от Rect.Empty (значение по умолчанию) WPF анимировать не умеет и падает.
    readonly RectangleGeometry _mask = new(new Rect(0, 0, CardWidth, PillHeight));

    // Эквалайзер
    readonly AudioSpectrum _spectrum = new();
    readonly double[] _eqTarget = new double[AudioSpectrum.Bands], _eqShown = new double[AudioSpectrum.Bands * 2];
    readonly ScaleTransform[] _eqBars;
    bool _eqRunning;
    long _eqLastFrame;
    // Один «метроном» для всех живых эффектов (эквалайзер, «дыхание», живой фон): все сдвигаются в одном кадре,
    // и окно перерисовывается 30 раз в секунду, а не в разнобой (~54). Обычный таймер, а не CompositionTarget.Rendering:
    // подписка на Rendering держит движок отрисовки включённым на полной частоте, даже когда двигать нечего.
    readonly DispatcherTimer _liveTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    double _bassAvg, _beat; // «дыхание» обложки: средний уровень басов и текущий импульс удара

    // Игры: полноэкранное приложение впереди → виджет только по горячей клавише
    readonly DispatcherTimer _gameTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _inGame, _gameSummoned;

    public IntPtr Handle { get; }

    // Автораскрытие островка при смене трека
    readonly DispatcherTimer _peekTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    // Отложенное скрытие, когда плеер пропал (см. BindSession)
    readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer _barTimer = new(); // плавное движение полосы прогресса (см. UpdateBarTimer)
    // Страховка от потерянных событий: события медиасеанса Windows иногда не доходят,
    // и виджет «застревал» на паузе со старым временем. Раз в секунду сверяемся с плеером сами.
    readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    (GlobalSystemMediaTransportControlsSessionPlaybackStatus Status, DateTimeOffset Updated, TimeSpan Position) _lastSeen;
    // Индикатор громкости
    readonly DispatcherTimer _hudTimer = new() { Interval = TimeSpan.FromSeconds(1.2) };
    // Текст песни: таймер ставится ровно на начало следующей строки
    readonly DispatcherTimer _lyricTimer = new();
    List<Lyrics.Line>? _lyrics;
    int _lyricIndex = -2;
    readonly List<SolidColorBrush> _lyricBrushes = new();
    string _title = "", _artist = "";
    LyricsWindow? _lyricsWin;
    bool _lyricsLoading;

    /// <summary>Что показать в окне текста, если строк нет: идёт поиск, текст выключен или не найден.</summary>
    LyricsStatus LyricsStatusNow =>
        !Settings.Current.Lyrics ? LyricsStatus.Disabled : _lyricsLoading ? LyricsStatus.Loading : LyricsStatus.NotFound;

    // Статистика: когда последний раз засчитывали время
    long _lastCount;
    int _statsTicks;

    // Свайпы: тянем обложку/название вбок → другой трек
    readonly TranslateTransform _swipeShift = new();
    Point? _swipeStart;
    bool _swiping;
    int _hwheelAcc;
    long _lastSwipe;

    public MainWindow()
    {
        InitializeComponent();
        Card.Clip = _mask;
        OutlinePath.Data = _mask;
        // Столбики капсулы и раскрытого плеера: 0-3 и 4-7, оба набора читают одни и те же 4 полосы.
        _eqBars = EqBars.Children.OfType<FrameworkElement>().Concat(EqBarsBig.Children.OfType<FrameworkElement>())
            .Select(r => { var t = new ScaleTransform(1, 0.2); r.RenderTransform = t; return t; }).ToArray();
        // Окно создаём сразу (скрытым): к нему привязаны горячие клавиши.
        Handle = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
        Native.MakeNoActivate(Handle);
        _gameTimer.Tick += (_, _) => { CheckGame(); CheckEco(); CheckPlayerWindow(); };
        _gameTimer.Start();
        Application.Current.Exit += (_, _) => _spectrum.Dispose();
        InitShelf();
        InitGlow();
        InitNotes();
        InitBridge();
        InitClip();
        InitWidgets();
        ApplySettings();
        LoadPosition();
        _tick.Tick += (_, _) => { UpdateProgress(); CountListening(); };
        Application.Current.Exit += (_, _) => Stats.Current.Save();
        MouseEnter += (_, _) => { Marquee(TitleText, TitleHost); Marquee(ArtistText, ArtistHost); };
        // Островок раскрывается при наведении и сворачивается с небольшой задержкой после ухода мыши.
        // Смужка чекає мить: інакше вона відкривалась би щоразу, коли мишу ведуть до вкладок браузера.
        Card.MouseEnter += (_, _) => { _collapseTimer.Stop(); _stay.Reset(); if (_notch && !_expanded) _dwellTimer.Start(); else SetExpanded(true); };
        Card.MouseLeave += (_, _) => { _dwellTimer.Stop(); if (_island) _collapseTimer.Start(); };
        _dwellTimer.Tick += (_, _) => { _dwellTimer.Stop(); if (Card.IsMouseOver) SetExpanded(true); };
        // Відкрите меню — це спливне вікно: курсор «виходить» з островка, але згортати його не можна
        _collapseTimer.Tick += (_, _) => { if (CursorOnNotchSpot() || StayingOpen()) return; _collapseTimer.Stop(); if (!_menuOpen && !_typing && _incoming == null && !_timerAlert) SetExpanded(false); };
        TrackMenu(Root.ContextMenu);
        _peekTimer.Tick += (_, _) => { _peekTimer.Stop(); if (!Card.IsMouseOver) SetExpanded(false); };
        _hudTimer.Tick += (_, _) => { _hudTimer.Stop(); VolumeHud.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(300))); };
        _lyricTimer.Tick += (_, _) => UpdateLyric();
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); if (_session == null) { UpdateMediaPart(); SetVisible(WantVisible); } };
        _pollTimer.Tick += (_, _) => PollSession();
        _barTimer.Tick += (_, _) => MoveBar();
        _liveTimer.Tick += (_, _) => LiveFrame();
        _pollTimer.Start();
        Card.MouseWheel += OnWheel;
        // «Живые» кнопки: значок пружинисто увеличивается, стрелки тянутся в свою сторону.
        MakeAlive(PrevBtn, -3);
        MakeAlive(PlayBtn, 0);
        MakeAlive(NextBtn, 3);
        MakeAlive(ShuffleBtn, 0);
        MakeAlive(RepeatBtn, 0);
        HeaderRow.RenderTransform = LyricPanel.RenderTransform = _swipeShift;
        // Горизонтальная прокрутка (свайп двумя пальцами на тачпаде) приходит только как сообщение окна.
        System.Windows.Interop.HwndSource.FromHwnd(Handle).AddHook(HorizontalWheelHook);
        _ = InitAsync();
        _initDone = true;
#if DEBUG
        // MUSISLAND_FX_DEMO=fly|flip|drop|bar|motion|hold|shelf|hover|clip, MUSISLAND_FX_PICS=папка — ефекти без миші й музики, крок 3 с.
        if (Environment.GetEnvironmentVariable("MUSISLAND_FX_DEMO") is { } fx)
        {
            var pics = Directory.GetFiles(Environment.GetEnvironmentVariable("MUSISLAND_FX_PICS")!);
            var step = 0;
            var xt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            xt.Tick += (_, _) =>
            {
                step++;
                _end = TimeSpan.FromSeconds(200);
                _pos = TimeSpan.FromSeconds(120);
                if (step == 1 || fx == "flip") { _coverBytes = File.ReadAllBytes(pics[step % pics.Length]); SetCovers(flip: step > 1); }
                if (fx == "receive") { if (step == 1) SetExpanded(false); else if (step == 2) PreviewTransfer(); return; }
                ShowTab(fx is "drop" or "shelf" or "hover" ? IslandTab.Shelf : fx == "clip" ? IslandTab.Clip : fx == "hold" ? IslandTab.Widgets : IslandTab.Media);
                if (fx != "fly" || step == 1) SetExpanded(true); else SetExpanded(!_expanded);
                if (fx == "motion" && step > 1)
                {
                    SetPlayIcon(step % 2 == 0);
                    Nudge(NextBtn, 1);
                    var (title, artist) = step % 2 == 0 ? ("Нічне місто", "Перший гурт") : ("Ранкове світло", "Другий гурт");
                    RollText(TitleText, title, 0);
                    RollText(ArtistText, artist, 70);
                    (TitleText.Text, ArtistText.Text) = (title, artist);
                }
                // MUSISLAND_TIP_LOG=файл: чи пропустить острівець підказку (та сама подія, якою її відкриває WPF) і який вона має вигляд
                if (fx == "hover" && step == 2 && Environment.GetEnvironmentVariable("MUSISLAND_TIP_LOG") is { } tipLog)
                {
                    var on = (FrameworkElement)ShelfItems.Children[1];
                    var ask = (ToolTipEventArgs)Activator.CreateInstance(typeof(ToolTipEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [true], null)!;
                    ask.RoutedEvent = ToolTipOpeningEvent;
                    on.RaiseEvent(ask);
                    File.WriteAllText(tipLog, $"Tips={Settings.Current.Tips} blocked={ask.Handled}");
                    if (!ask.Handled) new ToolTip { Content = on.ToolTip, PlacementTarget = on, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, IsOpen = true };
                }
                if (fx == "hover" && step > 1)
                    ShelfItems.Children[0].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = step % 2 == 0 ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
                if (fx == "clip")
                {
                    if (step == 1) { Settings.Current.ClipboardHistory = true; RefreshClips(); if (Environment.GetEnvironmentVariable("MUSISLAND_CLIP_DEMO") == "window") ShowClipboardWindow(); }
                    else if (step == 2) _clips.Remove(_clips.Items[1]);
                    else if (step == 3) _clips.TogglePin(_clips.Items[2]);
                    else if (step == 4) _clips.Add(new ClipItem { Kind = ClipKind.Text, Text = "Новий запис щойно скопійовано", Source = "chrome" });
                }
                if (fx == "shelf")
                {
                    if (step == 3) OpenStack(_shelf.Items.First(i => i.Group != null).Group);
                    else if (step == 4) { _picked.UnionWith(_shelf.Items.Take(3)); PicksChanged(); ZoomOpen((FrameworkElement)((Border)StackItems.Children[5]).Child); }
                    else if (step == 5) _shelf.Remove(_shelf.Items.Take(3).ToList());
                    else if (step == 6) { _openStack = null; RefreshShelf(); }
                    else if (step == 7) _shelf.Ungroup(_shelf.Items.ToList());
                    else if (step == 8) _shelf.Remove([_shelf.Items[1]]);
                }
                if (fx == "hold" && step > 1)
                {
                    Squeeze(0.94, 480, new QuadraticEase { EasingMode = EasingMode.EaseOut });
                    _ = Task.Delay(480).ContinueWith(_ => Dispatcher.Invoke(ToggleWidgetEditor));
                }
                if (fx == "drop" && step > 1)
                {
                    LeanTo(new Point(CardWidth - 20, _fullHeight + 40));
                    var up = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
                    up.Tick += (_, _) => { up.Stop(); LeanTo(null); SwallowFile(pics[0], new Point(CardWidth - 70, _fullHeight - 30)); };
                    up.Start();
                }
            };
            xt.Start();
        }
        // MUSISLAND_HOLD=Media|Widgets… — розкрити й тримати вкладку (заміри навантаження).
        if (Environment.GetEnvironmentVariable("MUSISLAND_SELFTEST") is { Length: > 0 } selfTest)
        {
            var st = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            st.Tick += (_, _) => { st.Stop(); SelfTest.Run(this, selfTest); };
            st.Start();
        }
        if (Environment.GetEnvironmentVariable("MUSISLAND_HOLD") != null)
        {
            var ht = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            ht.Tick += (_, _) =>
            {
                _end = TimeSpan.FromSeconds(200);
                _pos = TimeSpan.FromSeconds(120);
                SetExpanded(true);
                if (double.TryParse(Environment.GetEnvironmentVariable("MUSISLAND_ANGLE"), out var angle)) BgRotate.Angle = angle;
                ShowTab(Enum.TryParse<IslandTab>(Environment.GetEnvironmentVariable("MUSISLAND_HOLD"), out var held) ? held : IslandTab.Media);
                if (Environment.GetEnvironmentVariable("MUSISLAND_EDIT") != null && !_widgetEdit) { _widgetEdit = true; RefreshWidgets(); }
                if (BgBrush.ImageSource == null || Environment.GetEnvironmentVariable("MUSISLAND_ANGLE") != null) BgBrush.ImageSource = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr32, null, new byte[] { 80, 16, 255, 0, 200, 90, 20, 0, 20, 200, 90, 0, 60, 60, 220, 0 }, 8);
            };
            ht.Start();
        }
        // MUSISLAND_NOTE_DEMO=1 — гучність і новий трек на смужці; MUSISLAND_TABS_DEMO=1 — розкрити й перемикати вкладки.
        if (Environment.GetEnvironmentVariable("MUSISLAND_NOTE_DEMO") != null)
        {
            var step = 0;
            var nt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.25) };
            nt.Tick += (_, _) =>
            {
                if (++step is > 16 and < 24) { VolumeIcon.Text = "\uE994"; VolumeText.Text = $"{(step - 12) * 5}%"; ShowStripVolume((step - 12) * 0.05); }
                if (step == 36) { TitleText.Text = "Назва пісні"; ArtistText.Text = "Артист"; ShowStripTrack(); }
            };
            nt.Start();
        }
        if (Environment.GetEnvironmentVariable("MUSISLAND_TABS_DEMO") != null)
        {
            var tabs = new[] { IslandTab.Shelf, IslandTab.Clip, IslandTab.Devices, IslandTab.Shelf };
            var step = 0;
            var tt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            tt.Tick += (_, _) => { SetExpanded(++step >= 3); if (step > 4) ShowTab(tabs[step % 4]); };
            tt.Start();
        }
        // MUSISLAND_TRANSFER_DEMO=ok|fail|open — приклад передачі через 4 с.
        if (Environment.GetEnvironmentVariable("MUSISLAND_TRANSFER_DEMO") is { } demo)
        {
            var dt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            dt.Tick += (_, _) => { dt.Stop(); PreviewTransfer(demo == "fail" ? TransferState.Failed : TransferState.Done, demo == "open"); };
            dt.Start();
        }
        // MUSISLAND_FLOW_DEMO=1 — острівець сам розкривається і згортається кожні 1,5 с (перевірка переходу без миші).
        if (Environment.GetEnvironmentVariable("MUSISLAND_FLOW_DEMO") != null)
        {
            var ft = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            ft.Tick += (_, _) =>
            {
                // Найгірший випадок для кольорів — яскраво-червона обкладинка
                BgBrush.ImageSource = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new byte[] { 0x50, 0x10, 0xFF, 0 }, 4);
                // Частота кадрів переходу — у файл MUSISLAND_FLOW_DEMO
                var gaps = new List<double>();
                TimeSpan last = default;
                var began = System.Diagnostics.Stopwatch.StartNew();
                var closing = _expanded;
                if (!closing) ShowTab(IslandTab.Media);
                void Frame(object? o, EventArgs e)
                {
                    var at = ((RenderingEventArgs)e).RenderingTime;
                    if (at == last) return;
                    if (last != default) gaps.Add((at - last).TotalMilliseconds);
                    last = at;
                    if (began.ElapsedMilliseconds < 450) return;
                    CompositionTarget.Rendering -= Frame;
                    if (Environment.GetEnvironmentVariable("MUSISLAND_FLOW_DEMO") is { Length: > 3 } log)
                        File.AppendAllText(log, $"{(closing ? "close" : "open ")} fps={gaps.Count / gaps.Sum() * 1000:0} worst={gaps.Max():0} ms, пропущено кадрів={gaps.Count(g => g > 10)} із {gaps.Count}\n");
                }
                CompositionTarget.Rendering += Frame;
                SetExpanded(!_expanded);
            };
            ft.Start();
        }
        // Отладка: MUSISLAND_SNAPSHOT=путь.png — через 6 с раскрыть виджет и сохранить его картинкой (для проверки дизайна).
        // MUSISLAND_SNAPSHOT_MENU=путь.png — открыть меню по правому клику и сохранить его снимок.
        if (Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_MENU") is { } menuSnap)
        {
            var mt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            mt.Tick += (_, _) =>
            {
                mt.Stop();
                var menu = Root.ContextMenu;
                menu.PlacementTarget = Root;
                menu.IsOpen = true;
                var mt2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                mt2.Tick += (_, _) =>
                {
                    mt2.Stop();
                    var bmp = new RenderTargetBitmap((int)menu.ActualWidth * 2, (int)menu.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
                    bmp.Render(menu);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var f = File.Create(menuSnap);
                    enc.Save(f);
                    menu.IsOpen = false;
                };
                mt2.Start();
            };
            mt.Start();
        }
        // MUSISLAND_SNAPSHOT_SETTINGS=путь.png — открыть настройки и сохранить снимок окна; раздел — MUSISLAND_PAGE=номер.
        if (Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_SETTINGS") is { } settingsSnap)
        {
            var st = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            st.Tick += (_, _) =>
            {
                st.Stop();
                ((App)Application.Current).ShowSettings();
                if (int.TryParse(Environment.GetEnvironmentVariable("MUSISLAND_PAGE"), out var page))
                    Application.Current.Windows.OfType<SettingsWindow>().First().Nav.SelectedIndex = page;
                if (Environment.GetEnvironmentVariable("MUSISLAND_PREVIEW") is { } sheet) Application.Current.Windows.OfType<SettingsWindow>().First().PreviewSheet(sheet);
                if (Environment.GetEnvironmentVariable("MUSISLAND_SWITCH") is { } look)
                {
                    var sw = Application.Current.Windows.OfType<SettingsWindow>().First();
                    if (look == "logo") { sw.Brand.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent }); Settings.Current.Save(); }
                    else if (Enum.TryParse<LogoFace.Act>(look, out var act)) sw.Logo.Start(act);
                    else if (look == "click") _ = sw.TestDropDown(page == 2 ? sw.PlayerBox : sw.EcoModeBox);
                    else if (look == "drop") Dispatcher.BeginInvoke(() => (page == 2 ? sw.PlayerBox : sw.EcoModeBox).IsDropDownOpen = true, DispatcherPriority.ApplicationIdle);
                    else if (look != "buttons") sw.SettingsLookBox.SelectedValue = look;
                    else foreach (var b in new[] { sw.MinBtn, sw.MaxBtn, sw.CloseBtn }) b.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                }
                var st2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                st2.Tick += (_, _) =>
                {
                    st2.Stop();
                    var win = Application.Current.Windows.OfType<SettingsWindow>().First();
                    var list = Environment.GetEnvironmentVariable("MUSISLAND_PAGE_FULL") != null ? win.Pages : (FrameworkElement)win.Content;
                    var bmp = new RenderTargetBitmap((int)list.ActualWidth, (int)list.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    var bg = new DrawingVisual();
                    using (var dc = bg.RenderOpen())
                    {
                        dc.DrawRectangle(win.Background, null, new Rect(0, 0, list.ActualWidth, list.ActualHeight));
                        dc.DrawRectangle(new VisualBrush(list), null, new Rect(0, 0, list.ActualWidth, list.ActualHeight));
                    }
                    bmp.Render(bg);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var f = File.Create(settingsSnap);
                    enc.Save(f);
                };
                st2.Start();
            };
            st.Start();
        }
        // MUSISLAND_SNAPSHOT_LYRICS=путь.png — открыть окно текста песни и сохранить его снимок.
        if (Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_LYRICS") is { } lyricsSnap)
        {
            var lt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
            lt.Tick += (_, _) =>
            {
                lt.Stop();
                OpenLyricsWindow();
                var lt2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                lt2.Tick += (_, _) =>
                {
                    lt2.Stop();
                    var w = _lyricsWin!;
                    var bmp = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render((Visual)w.Content);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var f = File.Create(lyricsSnap);
                    enc.Save(f);
                };
                lt2.Start();
            };
            lt.Start();
        }
        if (Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT") is { } snap)
        {
            // MUSISLAND_SNAPSHOT_AFTER=секунды — сколько ждать до раскрытия (по умолчанию 6).
            var after = double.TryParse(Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_AFTER"), out var sec) ? sec : 6;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(after) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                if (Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_COLLAPSED") == null) SetExpanded(true);
                // MUSISLAND_SNAPSHOT_TAB=Media|Shelf|Devices|Drop — яку вкладку зняти (Drop — кишені перетягування)
                if (Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_TAB") is { } tabName)
                {
                    if (tabName == "Drop") { _magnetTimer.Stop(); _magnet = true; RefreshShelf(); }
                    // Stack / StackPick — перший стос розгорнуто; з двома вибраними
                    else if (tabName.StartsWith("Stack"))
                    {
                        OpenStack(_shelf.Items.First(i => i.Group != null).Group);
                        if (tabName == "StackPick") { _picked.UnionWith(OpenStackItems().Where((_, i) => i is 1 or 6)); PicksChanged(); }
                    }
                    else if (Enum.TryParse<IslandTab>(tabName, out var snapTab)) ShowTab(snapTab);
                }
                // MUSISLAND_SNAPSHOT_HOVER=1 — «навести» мышь на кнопки ▶ и ▶▶, чтобы снять эффект наведения.
                if (Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_HOVER") != null)
                    foreach (var b in new[] { PlayBtn, NextBtn })
                        b.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                if (Environment.GetEnvironmentVariable("MUSISLAND_SNAPSHOT_LYRIC") is { } testLine)
                {
                    LyricPanel.Visibility = Visibility.Visible;
                    ShowLyricLine(testLine, Lyrics.KaraokeDelays(Lyrics.Words(testLine), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(1.2), false, 1));
                }
                // Отладка: текст времени сразу после раскрытия — в файл рядом со снимком.
                File.WriteAllText(snap + ".txt", $"right after expand: {ElapsedText.Text}  playing={_playing} rate={_rate} pos={_pos} posAt={_posAt:HH:mm:ss.fff}" + Environment.NewLine);
                var t2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                t2.Tick += (_, _) =>
                {
                    t2.Stop();
                    File.AppendAllText(snap + ".txt", $"after 1 s:          {ElapsedText.Text}" + Environment.NewLine);
                    var dpi = VisualTreeHelper.GetDpi(this);
                    var bmp = new RenderTargetBitmap((int)(ActualWidth * dpi.DpiScaleX * 2), (int)(ActualHeight * dpi.DpiScaleY * 2),
                        dpi.PixelsPerInchX * 2, dpi.PixelsPerInchY * 2, PixelFormats.Pbgra32);
                    bmp.Render((Visual)Content);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var f = File.Create(snap);
                    enc.Save(f);
                };
                t2.Start();
            };
            t.Start();
        }
#endif
    }

    async Task InitAsync()
    {
        _manager = await SessionManager.RequestAsync();
        _manager.CurrentSessionChanged += (_, _) => Dispatcher.BeginInvoke(BindSession);
        // Плеер запустили/закрыли — может появиться (или пропасть) выбранный пользователем.
        _manager.SessionsChanged += (_, _) => Dispatcher.BeginInvoke(BindSession);
        BindSession();
    }

    // ---------- Выбор плеера ----------

    public record PlayerInfo(string Id, string App, string Track)
    {
        public string Label => Track.Length > 0 ? $"{App}: {Track}" : App;
    }

    /// <summary>Выбранный в настройках плеер, если он запущен; иначе — тот, что Windows считает текущим.</summary>
    Session? PickSession()
    {
        if (_manager == null) return null;
        var preferred = Settings.Current.PreferredPlayer;
        if (preferred != null)
            foreach (var s in _manager.GetSessions())
                if (s.SourceAppUserModelId == preferred) return s;
        return _manager.GetCurrentSession();
    }

    public async Task<List<PlayerInfo>> GetPlayersAsync()
    {
        var list = new List<PlayerInfo>();
        if (_manager == null) return list;
        foreach (var s in _manager.GetSessions())
        {
            var track = "";
            try
            {
                var p = await s.TryGetMediaPropertiesAsync();
                track = string.Join(" — ", new[] { p.Title, p.Artist }.Where(x => !string.IsNullOrWhiteSpace(x)));
            }
            catch { /* сеанс мог закрыться */ }
            var app = AppName(s.SourceAppUserModelId);
            list.Add(new(s.SourceAppUserModelId, app, track));
        }
        return list;
    }

    public void SetPlayer(string? id)
    {
        Settings.Current.PreferredPlayer = id;
        Settings.Current.Save();
        BindSession();
    }

    /// <summary>Понятное имя по id приложения. У сайтов-приложений из браузера (PWA) id — просто хэш.</summary>
    public static string AppName(string id)
    {
        var l = id.ToLowerInvariant();
        if (l.Contains("spotify")) return "Spotify";
        if (l.Contains("chrome")) return "Chrome";
        if (l.Contains("msedge")) return "Edge";
        if (l.Contains("firefox")) return "Firefox";
        if (l.Contains("opera")) return "Opera";
        if (l.Contains("yandex")) return "Яндекс Браузер";
        if (l.Contains("telegram")) return "Telegram";
        if (l.Contains("zunemusic")) return "Медіапрогравач";
        if (l.Contains("vlc")) return "VLC";
        if (id.Length == 16 && id.All(Uri.IsHexDigit))
            return AppVolume.KnownProcess(id) ?? "Застосунок-плеєр"; // настоящее имя узнаём, когда он зазвучит
        return Path.GetFileNameWithoutExtension(id.Split('!')[0]);
    }

    // ---------- Подписка на медиа-сеанс Windows ----------

    void BindSession()
    {
        var next = PickSession();
        // Тот же плеер — ничего не делаем (события SessionsChanged приходят часто).
        if (next != null && _session != null && next.SourceAppUserModelId == _session.SourceAppUserModelId) return;
        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnMedia;
            _session.PlaybackInfoChanged -= OnPlayback;
            _session.TimelinePropertiesChanged -= OnTimeline;
        }
        _session = next;
        if (_session == null)
        {
            // Плееры между треками на мгновение закрывают медиасеанс — не прячемся сразу,
            // а только если плеера нет дольше 3 секунд. Иначе островок «мигает» при смене трека.
            _hideTimer.Stop();
            _hideTimer.Start();
            return;
        }
        _hideTimer.Stop();
        UpdateMediaPart();
        if (_eqRunning) UpdateEq(); // другой плеер — эквалайзер переключится на его процесс

        _session.MediaPropertiesChanged += OnMedia;
        _session.PlaybackInfoChanged += OnPlayback;
        _session.TimelinePropertiesChanged += OnTimeline;
        _trackKey = null;
        RefreshTimeline();
        RefreshPlayback();
        _ = RefreshMediaAsync();
    }

    /// <summary>Сверка с плеером: если что-то поменялось, а события не пришло — обновляемся сами.</summary>
    void PollSession()
    {
        if (_session is not { } s) return;
        try
        {
            var status = s.GetPlaybackInfo().PlaybackStatus;
            var t = s.GetTimelineProperties();
            var seen = (status, t.LastUpdatedTime, t.Position);
            if (seen == _lastSeen) return;
            var statusChanged = status != _lastSeen.Status;
            _lastSeen = seen;
            if (statusChanged) RefreshPlayback();
            RefreshTimeline();
        }
        catch { /* плеер закрылся — разберётся BindSession */ }
    }

    // События WinRT приходят из фоновых потоков — переносим в UI-поток.
    void OnMedia(Session s, MediaPropertiesChangedEventArgs e) => Dispatcher.BeginInvoke(() => _ = RefreshMediaAsync());
    void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => Dispatcher.BeginInvoke(RefreshPlayback);
    void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => Dispatcher.BeginInvoke(RefreshTimeline);

    async Task RefreshMediaAsync()
    {
        var s = _session;
        if (s == null) return;
        GlobalSystemMediaTransportControlsSessionMediaProperties p;
        try { p = await s.TryGetMediaPropertiesAsync(); }
        catch { return; } // сеанс мог закрыться между событием и запросом
        if (s != _session) return;

        var key = p.Title + "|" + p.Artist;
        var newTrack = key != _trackKey;
        var wasShown = _shown;
        _trackKey = key;
        _title = p.Title ?? "";
        _artist = p.Artist ?? "";
        if (newTrack) _ = LoadLyricsAsync(key);

        var name = string.IsNullOrWhiteSpace(p.Title) ? "Невідомий трек" : p.Title;
        if (newTrack) { RollText(TitleText, name, 0); RollText(ArtistText, p.Artist ?? "", 70); }
        TitleText.Text = name;
        ArtistText.Text = p.Artist;
        UpdateLyric(); // покажет в капсуле название или строку текста
        // Браузер часто присылает обложку отдельным событием после названия — поэтому грузим всегда.
        var bytes = p.Thumbnail == null ? null : await LoadBytesAsync(p.Thumbnail);
        if (s != _session) return;
        var coverArrived = bytes != null && _coverBytes == null;
        if (bytes != null || newTrack)
        {
            // Браузер надсилає ту саму обкладинку по кілька разів — перегортаємо лише справді нову
            var fresh = bytes != null && _coverBytes?.AsSpan().SequenceEqual(bytes) != true;
            _coverBytes = bytes;
            SetCovers(flip: fresh);
        }

        if (newTrack || coverArrived)
        {
            // Смена трека: обложка «впрыгивает», фон плавно проявляется
            if (!_flipping) Cover.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, Ms(300)));
            BgRect.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(500)));
            Spring(CoverScale, 0.85, CoverTarget);
        }
        if (newTrack)
        {
            Marquee(TitleText, TitleHost);
            Marquee(ArtistText, ArtistHost);
        }
        SetVisible(true);
        SyncLyricsWindow();
        if (newTrack && wasShown) Peek();
    }

    static async Task<byte[]?> LoadBytesAsync(IRandomAccessStreamReference r)
    {
        try
        {
            using var ras = await r.OpenReadAsync();
            using var src = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            return ms.ToArray();
        }
        catch { return null; }
    }

    /// <summary>
    /// Раскладывает обложку по местам. Каждую копию декодируем сразу в нужный размер в физических пикселях:
    /// качественное уменьшение делается один раз, а при отрисовке картинка не сжимается — поэтому чётко и дёшево.
    /// </summary>
    /// <param name="flip">Новий трек: обкладинка перегортається, колір тла переливається.</param>
    void SetCovers(bool flip = false)
    {
        flip &= Settings.Current.CoverFlip && Rich && _shown;
        if (flip) MeltBackground(BgBrush.ImageSource);
        var full = _coverBytes == null ? null : Decode(_coverBytes, 256, null);
        if (full == null)
        {
            _flipping = false;
            _flip++; // незавершене перегортання вже не поставить стару картинку
            EndTurn();
            PillFlip.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            CoverBrush.ImageSource = PillCoverBrush.ImageSource = null;
            BgBrush.ImageSource = Look == "Cover" ? NoCover : null;
            CoverPlaceholder.Visibility = Visibility.Visible;
            _accent = Colors.White;
        }
        else
        {
            var px = VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX;
            var big = Decode(_coverBytes!, (int)Math.Ceiling(Cover.Width * px), full);
            var small = Decode(_coverBytes!, (int)Math.Ceiling(PillCover.Width * px), full);
            void Put() { CoverBrush.ImageSource = big; PillCoverBrush.ImageSource = small; CoverPlaceholder.Visibility = Visibility.Collapsed; }
            if (flip) FlipCover(Put); else Put();
            var tiny = Tiny(full);
            BgBrush.ImageSource = tiny;
            _accent = Accent(tiny);
        }
        FitInk();
        AnimateAccent();
    }

    /// <summary>Декодирует так, чтобы короткая сторона была = size (для заполнения квадрата без растяжения).</summary>
    static BitmapImage? Decode(byte[] data, int size, BitmapSource? probe)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (probe != null && probe.PixelWidth > probe.PixelHeight) bmp.DecodePixelHeight = size;
            else bmp.DecodePixelWidth = size;
            bmp.StreamSource = new MemoryStream(data);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; } // битая картинка
    }

    void RefreshPlayback()
    {
        var info = _session?.GetPlaybackInfo();
        if (info == null) return;

        // Замораживаем текущую позицию до смены состояния, чтобы на паузе время не «убегало».
        _pos = Current();
        _posAt = DateTimeOffset.Now;

        var wasPlaying = _playing;
        DebugLog($"playback: status={info.PlaybackStatus} rate={info.PlaybackRate?.ToString() ?? "null"}");
        _playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        // Некоторые плееры (YouTube Music) сообщают скорость 0 даже во время игры — тогда позиция
        // «замерзала» и потом прыгала. Пока играет, разумная скорость — от 0,25× до 4×, иначе считаем 1×.
        _rate = info.PlaybackRate is >= 0.25 and <= 4 and var r ? r : 1;
        _canSeek = info.Controls.IsPlaybackPositionEnabled;
        PrevBtn.IsEnabled = info.Controls.IsPreviousEnabled;
        UpdateShuffleRepeat(info);
        NextBtn.IsEnabled = info.Controls.IsNextEnabled;
        SetPlayIcon(_playing);
        ProgressHost.Cursor = _canSeek ? Cursors.Hand : Cursors.Arrow;

        if (_playing && !_tick.IsEnabled) _lastCount = 0; // после паузы не засчитываем время простоя
        if (_playing) _tick.Start(); else _tick.Stop();
        // Как в Apple Music: на паузе обложка чуть уменьшается
        if (wasPlaying != _playing) Spring(CoverScale, CoverScale.ScaleX, CoverTarget);
        SetVisible(true);
        UpdateProgress();
        UpdateEq();
        UpdateLyric(resync: true); // пауза/игра: таймер строк и подсветку слов остановить или запустить
    }

    void RefreshTimeline()
    {
        var t = _session?.GetTimelineProperties();
        if (t == null) return;
        var now = DateTimeOffset.Now;
        _start = t.StartTime;
        _end = t.EndTime - t.StartTime;
        _pos = t.Position - t.StartTime;
        _posAt = t.LastUpdatedTime;
        DebugLog($"timeline: pos={_pos.TotalSeconds:0.0}s updated={(now - _posAt).TotalSeconds:0.0}s ago end={_end.TotalSeconds:0}s");
        // Некоторые приложения присылают мусорное время обновления
        if (_posAt > now || now - _posAt > TimeSpan.FromDays(1)) _posAt = now;
        UpdateProgress();
        UpdateLyric(resync: true); // позиция сдвинулась (перемотка в самом плеере)
    }

    // ---------- Настройки ----------

    public void ApplySettings()
    {
        var s = Settings.Current;
        var wasIsland = _island;
        if (!s.Island) _userHidden = false; // увімкнуть знову — має з'явитися, навіть якщо колись ховали клавішею
        if (!s.Shots) CloseShots();
        ElapsedText.Visibility = RemainText.Visibility = s.ShowTimes ? Visibility.Visible : Visibility.Collapsed;
        if (_session?.GetPlaybackInfo() is { } playback) UpdateShuffleRepeat(playback);
        UpdateEq(); // живой фон могли включить/выключить
        Spring(CoverScale, CoverScale.ScaleX, CoverTarget); // «уменьшать обложку на паузе» могли переключить
        // Текст включили посреди трека — подгружаем сразу, не дожидаясь следующей песни.
        if (s.Lyrics && _lyrics == null && _trackKey != null) _ = LoadLyricsAsync(_trackKey);
        UpdateLyric();
        ButtonsRow.Visibility = s.ShowButtons ? Visibility.Visible : Visibility.Collapsed;
        ApplyLook();
        // Файл настроек можно отредактировать руками — не доверяем значениям.
        Root.Opacity = Math.Clamp(s.WidgetOpacity, 0.2, 1);
        SizeScale.ScaleX = SizeScale.ScaleY = Math.Clamp(s.Scale, 0.6, 2);
        if (_coverBytes != null) SetCovers(); // размер изменился — обложки пересчитать под новые пиксели
        AnimateAccent();
        ApplyMode();
        // Сменили режим (или размер островка) — переставляем окно. Left = NaN, пока окно ещё не размещено.
        if (!double.IsNaN(Left) && (wasIsland || _island)) LoadPosition();
        if (_initDone) { ApplyBridgeSetting(); ApplyClipSetting(); ApplySearchSetting(); RefreshWidgets(); _ = CheckServerAsync(); UpdateMediaPart(); ApplyStripSettings(); SetVisible(WantVisible); } // полицю чи AirBridge могли ввімкнути/вимкнути
    }

    // ---------- Маска карточки ----------
    // Видимая форма карточки — это одна RectangleGeometry: она и обрезает карточку (Clip), и рисует рамку.
    // В островке анимируется только она: раскладка не пересчитывается, поэтому анимация дешёвая и плавная.

    double CornerSetting => Math.Clamp(Settings.Current.CornerRadius, 0, 40);

    Rect FullRect => new(0, 0, CardWidth, _fullHeight);
    static Rect PillRect => new((CardWidth - PillWidth) / 2, 0, PillWidth, PillHeight);

    // Смужка прилягає до краю екрана: верх маски вище за картку, тож заокруглені лише нижні кути
    static readonly Rect NotchRect = new((CardWidth - 110) / 2, -6, 110, 12);
    (Rect Rect, double Radius) Collapsed => _notch ? _note is { } note ? (note, 13) : (NotchRect, 6) : (PillRect, PillHeight / 2);

    /// <summary>Згорнутий вигляд: капсула, а коли показувати нічого — смужка.</summary>
    void UpdateNotch()
    {
        var strip = StripWanted();
        if (strip == _notch) return;
        _notch = strip;
        EndNote(reshape: false);
        if (_island && !_expanded) ShowCollapsed(320);
        UpdateEq();
    }

    /// <summary>Курсор там, де після згортання буде смужка. Розкрита картка стоїть на 6 px нижче, тож без цього
    /// на самій межі острівець без кінця закривався б і відкривався. Таймер тим часом іде далі й згорне його, щойно мишу приберуть.</summary>
    bool CursorOnNotchSpot()
    {
        if (!_notch || !_expanded) return false;
        var p = CursorInCard();
        return p.X >= NotchRect.Left - 4 && p.X <= NotchRect.Right + 4 && p.Y >= -14 && p.Y <= 8;
    }

    void ShowCollapsed(int ms)
    {
        var (rect, radius) = Collapsed;
        EndFlow();
        if (_notch && _note == null) SetMask(rect, radius, ms, new CubicEase { EasingMode = EasingMode.EaseOut });
        else SetMask(rect, radius, ms, new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut });
        _stripReady = Environment.TickCount64 + ms;
        FadeInk(_notch, _notch ? ms * 6 / 10 : 300); // чорний ще до того, як стане смужкою
        PillContent.BeginAnimation(OpacityProperty, new DoubleAnimation(_notch || _doneShown ? 0 : 1, Ms(_notch ? 120 : 300)));
        ShiftCard(_notch, ms);
    }

    /// <summary>Капсула стоїть на 6 px нижче краю екрана, смужка — впритул до нього.</summary>
    void ShiftCard(bool toEdge, int ms) =>
        CardShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(toEdge ? -6 / SizeScale.ScaleY : 0, Ms(ms)));

    void SetMask(Rect rect, double radius, int ms, IEasingFunction? ease = null)
    {
        var d = Ms(ms);
        // Раскрытие островка — единственное место со 144 кадрами (короткое и заметное глазу).
        T Fast<T>(T a) where T : Timeline { Timeline.SetDesiredFrameRate(a, 144); return a; }
        _mask.BeginAnimation(RectangleGeometry.RectProperty, Fast(new RectAnimation(rect, d) { EasingFunction = ease }));
        _mask.BeginAnimation(RectangleGeometry.RadiusXProperty, Fast(new DoubleAnimation(radius, d) { EasingFunction = ease }));
        _mask.BeginAnimation(RectangleGeometry.RadiusYProperty, Fast(new DoubleAnimation(radius, d) { EasingFunction = ease }));
    }

    readonly StayOpen _stay = new();

    void SetFullHeight()
    {
        var was = _fullHeight;
        _fullHeight = FullContent.ActualHeight + FullContent.Margin.Top + FullContent.Margin.Bottom;
        if (!_island || !_expanded || _flowing || _fullHeight >= was || !Settings.Current.StayOpen) return;
        var p = CursorInCard();
        if (_stay.Shrunk(CardWidth, was, _fullHeight, p.X, p.Y, Environment.TickCount64)) _collapseTimer.Start();
    }

    /// <summary>Картка зменшилась під мишею або щойно вибрали пункт меню — ще не згортаємо.</summary>
    bool StayingOpen()
    {
        var p = CursorInCard();
        return _expanded && _stay.Holds(p.X, p.Y, Environment.TickCount64);
    }

    void Card_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Высота от содержимого, а не от карточки: маска не должна влиять сама на себя.
        SetFullHeight();
        var r = Math.Min(CornerSetting, _fullHeight / 2);
        Shadow.CornerRadius = new CornerRadius(r);
        if (_flowing) FlowFrame();
        else if (_island && !_expanded) SetMask(Collapsed.Rect, Collapsed.Radius, 0);
        // Розгорнутий островок плавно «перетікає» до нової висоти (зміна вкладки, кишені, запит)
        else SetMask(FullRect, r, _island && _expanded && e != null ? 320 : 0, new PowerEase { Power = 3, EasingMode = EasingMode.EaseOut });
    }

    // ---------- Режим «островок» ----------

    void ApplyMode()
    {
        _island = Settings.Current.IslandMode;
        _collapseTimer.Stop();
        // Островок без тени, как настоящий Dynamic Island (и тень не умеет следовать за маской).
        Shadow.Visibility = _island ? Visibility.Collapsed : Visibility.Visible;
        EndFlow();
        _expanded = !_island;
        FullContent.BeginAnimation(OpacityProperty, null);
        PillContent.BeginAnimation(OpacityProperty, null);
        FullContent.Opacity = _island ? 0 : 1;
        PillContent.Opacity = _island && !_notch ? 1 : 0;
        ShiftCard(_island && _notch, 0);
        FadeInk(_island && _notch, 0);
        FullContent.IsHitTestVisible = !_island;
        if (_fullHeight > 0) Card_SizeChanged(this, null!); // применить маску сразу; иначе — при первой раскладке
        UpdateEq();
    }

    internal void SetExpanded(bool on)
    {
        if (!_island || on == _expanded) return;
        _expanded = on;
        var strip = _notch && _note == null;
        _waveAmp = 0; // хвиля щоразу виростає з рівного краю
        if (on) HideDonePill();
        var fromNote = _note != null;
        EndNote(reshape: false);
        if (on) RefreshShelf(); // оновити «зниклі» файли
        if (on)
        {
            // Раскрытие: быстрое начало и мягкое торможение
            if (_notch && !fromNote) StartFlow(closing: false);
            else
            {
                EndFlow();
                SetMask(FullRect, Math.Min(CornerSetting, _fullHeight / 2), 380, new PowerEase { Power = 4, EasingMode = EasingMode.EaseOut });
                FadeInk(false, 380);
                Spring(CardScale, 0.97, 1);
                ShiftCard(false, 200);
            }
            PillContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(120)));
        }
        else
        {
            // Сворачивание: в капсулу — с лёгким «перелётом», в смужку — перетікає
            if (_notch) StartFlow(closing: true); else ShowCollapsed(420);
        }
        // Содержимое меняется крест-накрест: старое исчезает быстро, новое проявляется следом
        if (!_flowing) FullContent.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, Ms(on ? 300 : 120)));
        FullContent.IsHitTestVisible = on;
        if (on) UpdateProgress(); // пока были свёрнуты, прогресс не обновлялся
        UpdateBarTimer();         // свернули — полоску двигать незачем
        if (on) UpdateLyric(resync: true); // пока было свёрнуто, подсветку слов не анимировали
        UpdateEq();
        FlyCoverTo(on, strip);
        WatchTabs();
        if (on) _ = GrabGlassAsync();
    }

    /// <summary>Островок: сверху по центру монитора, на котором сейчас окно.</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point pt, int flags);
    [System.Runtime.InteropServices.DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>Масштаб монітора (1.0 = 100%, 1.25 = 125%).</summary>
    internal static double MonitorScale(System.Windows.Forms.Screen s)
    {
        var b = s.Bounds;
        var mon = MonitorFromPoint(new System.Drawing.Point(b.X + b.Width / 2, b.Y + b.Height / 2), 2);
        return GetDpiForMonitor(mon, 0, out var dx, out _) == 0 ? dx / 96.0 : 1.0;
    }

    /// <summary>Острівець — угорі по центру монітора. Рахуємо у фізичних пікселях (PerMonitorV2):
    /// координати WPF у DIP залежать від масштабу монітора, де вікно зараз, і між моніторами не збігаються.</summary>
    void PlaceIsland(bool animate)
    {
        Root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = Root.DesiredSize; // включає поле під тінь
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var screens = System.Windows.Forms.Screen.AllScreens;
        // Вибраний у налаштуваннях монітор (-1 — той, на якому острівець зараз)
        var scr = Settings.Current.IslandMonitor is var m and >= 0 && m < screens.Length ? screens[m]
            : h != IntPtr.Zero && IsVisible ? System.Windows.Forms.Screen.FromHandle(h)
            : System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(Left + size.Width / 2), (int)(Top + size.Height / 2)));
        var scale = MonitorScale(scr);
        var wa = scr.WorkingArea;
        var px = wa.X + (int)Math.Round((wa.Width - size.Width * scale) / 2);
        var py = wa.Y + (int)Math.Round((6 - ShadowMargin) * scale);
        var cur = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (h != IntPtr.Zero && Math.Abs(cur - scale) > 0.01)
        {
            // Інший масштаб: стрибок у пікселях; Windows пришле WM_DPICHANGED, і OnDpiChanged поставить точно
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            SetWindowPos(h, IntPtr.Zero, px, py, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
            return;
        }
        double x = px / cur, y = py / cur;
        if (animate) { if (x != Left || y != Top) MoveTo(x, y); }
        else { BeginAnimation(LeftProperty, null); BeginAnimation(TopProperty, null); Left = x; Top = y; }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_island && !_inGame) Dispatcher.BeginInvoke(() => PlaceIsland(false), DispatcherPriority.Loaded);
    }

    /// <summary>Горячая клавиша / клик по трею. В игре — вызвать или убрать виджет поверх игры.</summary>
    public void ToggleByUser()
    {
        if (_inGame)
        {
            _gameSummoned = !_gameSummoned;
            // Полноэкранная игра могла оказаться выше нас — поднимаем окно заново.
            if (_gameSummoned) { Topmost = false; Topmost = true; }
        }
        else _userHidden = !_userHidden;
        SetVisible(WantVisible);
    }

    void HideByUser()
    {
        if (_inGame) _gameSummoned = false; else _userHidden = true;
        SetVisible(false);
    }

    // ---------- Игры ----------

    void CheckGame()
    {
        if (!Settings.Current.HideInGames) { if (_inGame) LeaveGame(); return; }
        var fullscreen = Native.FullscreenAppInFront();
        if (fullscreen == null || fullscreen == _inGame) return; // null — впереди наше окно (меню, настройки)
        if (fullscreen == true)
        {
            _inGame = true;
            _gameSummoned = false;
            SetVisible(false);
        }
        else LeaveGame();
    }

    void LeaveGame()
    {
        _inGame = _gameSummoned = false;
        LoadPosition(); // в игре виджет могли утащить куда угодно — возвращаем на обычное место
        SetVisible(WantVisible);
    }

    // ---------- Автораскрытие при смене трека ----------

    /// <summary>Как на iPhone: островок раскрывается на 3 секунды, показывая новый трек.</summary>
    void Peek()
    {
        if (!_island || !_shown || _expanded) return;
        if (StripWanted()) { ShowStripTrack(); return; } // смужка на те й смужка, щоб не вистрибувати посеред роботи
        if (!Settings.Current.ExpandOnTrackChange) return;
        if (_incoming == null) ShowTab(IslandTab.Media); // новий трек показуємо на вкладці «Медіа»
        SetExpanded(true);
        _peekTimer.Stop();
        _peekTimer.Start();
    }

    // ---------- Громкость колёсиком ----------

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Settings.Current.WheelVolume || _session == null) return;
        e.Handled = true;
        var v = AppVolume.Change(_session.SourceAppUserModelId, e.Delta / 120f * 0.05f); // 5% за щелчок колёсика
        if (v is not { } vol) return;
        VolumeScale.ScaleX = vol;
        VolumeText.Text = $"{vol * 100:0}%";
        VolumeIcon.Text = vol == 0 ? "" : vol < 0.34 ? "" : vol < 0.67 ? "" : "";
        if (OnStrip) { ShowStripVolume(vol); return; }
        VolumeHud.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Ms(120)));
        _hudTimer.Stop();
        _hudTimer.Start();
    }

    // ---------- Текст песни ----------

    async Task LoadLyricsAsync(string key)
    {
        _lyrics = null;
        _lyricIndex = -2;
        _lyricsLoading = Settings.Current.Lyrics && !string.IsNullOrWhiteSpace(_title);
        _lyricsWin?.SetLyrics(null, LyricsStatusNow);
        UpdateLyric();
        if (!Settings.Current.Lyrics || string.IsNullOrWhiteSpace(_title)) return;
        var found = await Lyrics.FindAsync(_title, _artist, _end);
        if (key != _trackKey) return; // пока искали, трек сменился
        _lyricsLoading = false;
        _lyrics = found;
        _lyricIndex = -2;
        _lyricsWin?.SetLyrics(found);
        UpdateLyric();
    }

    /// <summary>
    /// Показывает строку, которая звучит сейчас, и ставит таймер на начало следующей.
    /// resync — позиция или пауза поменялись внутри той же строки: пересчитать подсветку слов.
    /// </summary>
    void UpdateLyric(bool resync = false)
    {
        _lyricTimer.Stop();
        var s = Settings.Current;
        var lyrics = s.Lyrics ? _lyrics : null;
        LyricPanel.Visibility = lyrics != null ? Visibility.Visible : Visibility.Collapsed;
        if (lyrics == null)
        {
            if (_session != null) SetPillText(TitleText.Text, lyric: false); // без музики капсулою керує полиця/AirBridge
            return;
        }
        var pos = Current();
        var i = Lyrics.IndexAt(lyrics, pos);
        var line = i >= 0 ? lyrics[i].Text : "♪";
        // Караоке: когда подсветить каждое слово строки (по времени строки и тому, сколько уже прозвучало).
        TimeSpan?[]? delays = null;
        if (s.KaraokeWords && i >= 0)
        {
            var lineEnd = i + 1 < lyrics.Count ? lyrics[i + 1].At : lyrics[i].At + TimeSpan.FromSeconds(6);
            delays = Lyrics.KaraokeDelays(Lyrics.Words(line), lineEnd - lyrics[i].At, pos - lyrics[i].At, _playing, _rate);
        }
        if (i != _lyricIndex)
        {
            _lyricIndex = i;
            ShowLyricLine(line, WidgetLyricsVisible ? delays : null, animate: WidgetLyricsVisible);
            _lyricsWin?.SetLine(i);
            _lyricsWin?.SetKaraoke(delays);
        }
        else if (resync)
        {
            ApplyKaraoke(_lyricBrushes, WidgetLyricsVisible ? delays : null);
            _lyricsWin?.SetKaraoke(delays);
        }
        // В капсуле — строка текста, пока играет; на паузе — название.
        var pillLyric = s.LyricsInPill && _playing;
        SetPillText(pillLyric ? line : TitleText.Text, pillLyric);
        if (_playing && i + 1 < lyrics.Count)
        {
            var wait = (lyrics[i + 1].At - pos) / Math.Max(_rate, 0.1);
            _lyricTimer.Interval = wait < TimeSpan.FromMilliseconds(30) ? TimeSpan.FromMilliseconds(30) : wait;
            _lyricTimer.Start();
        }
    }

    /// <summary>
    /// Строка текста «волной»: слова по очереди выплывают снизу с лёгкой пружинкой.
    /// Если строка не влезает в две строчки — шрифт чуть уменьшается.
    /// </summary>
    /// <summary>Строка текста в карточке видна (не свёрнутый островок) — только тогда её стоит анимировать.</summary>
    bool WidgetLyricsVisible => _shown && (!_island || _expanded);

    void ShowLyricLine(string line, TimeSpan?[]? delays, bool animate = true)
    {
        var width = LyricPanel.ActualWidth > 0 ? LyricPanel.ActualWidth : FullContent.Width;
        var typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var size = 15.0;
        foreach (var candidate in new[] { 15.0, 13.5, 12.0 })
        {
            size = candidate;
            var ft = new FormattedText(line + " ", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, size, Brushes.White, pixelsPerDip) { MaxTextWidth = width };
            if (ft.Height <= LyricPanel.Height) break;
        }

        LyricPanel.Children.Clear();
        _lyricBrushes.Clear();
        var words = Lyrics.Words(line);
        var step = Math.Min(45, 700.0 / Math.Max(1, words.Length)); // вся «волна» укладывается в ~0,7 с
        var spring = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut };
        for (var i = 0; i < words.Length; i++)
        {
            var shift = new TranslateTransform(0, 10);
            var brush = new SolidColorBrush(Colors.White); // у каждого слова свой цвет — для караоке
            _lyricBrushes.Add(brush);
            var word = new TextBlock
            {
                Text = words[i] + " ", FontSize = size, FontWeight = FontWeights.SemiBold,
                Foreground = brush, Opacity = 0, RenderTransform = shift,
            };
            LyricPanel.Children.Add(word);
            var begin = TimeSpan.FromMilliseconds(i * step);
            if (!animate)
            {
                // Строку не видно (островок свёрнут) — без анимаций, они бы зря перерисовывали окно.
                shift.Y = 0;
                word.Opacity = 1;
                continue;
            }
            if (!Settings.Current.LyricWave)
            {
                // «Волна» выключена: вся строка просто мягко проявляется.
                shift.Y = 0;
                word.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Ms(250)));
                continue;
            }
            word.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Ms(320)) { BeginTime = begin });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Ms(480)) { BeginTime = begin, EasingFunction = spring });
        }
        ApplyKaraoke(_lyricBrushes, delays);
    }

    static readonly Color KaraokeDim = Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF);

    /// <summary>
    /// Караоке: слова ещё не спетые — приглушённые, и каждое плавно загорается белым в свой момент.
    /// delays == null — караоке выключено, строка целиком белая.
    /// </summary>
    internal static void ApplyKaraoke(IReadOnlyList<SolidColorBrush> brushes, TimeSpan?[]? delays)
    {
        for (var k = 0; k < brushes.Count; k++)
        {
            var b = brushes[k];
            b.BeginAnimation(SolidColorBrush.ColorProperty, null);
            var d = delays != null && k < delays.Length ? delays[k] : TimeSpan.Zero;
            if (delays == null || d == TimeSpan.Zero) b.Color = Colors.White; // уже спето (или караоке выключено)
            else
            {
                b.Color = KaraokeDim;
                if (d is { } wait) // на паузе (null) — просто ждём, слово остаётся приглушённым
                    b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Colors.White, Ms(200)) { BeginTime = wait });
            }
        }
    }

    /// <summary>Текст в капсуле. Длинная строка текста песни прокручивается, чтобы её можно было дочитать.</summary>
    void SetPillText(string text, bool lyric)
    {
        if (PillTitle.Text == text) return;
        if (!lyric && _session != null) RollText(PillTitle, text, 0);
        PillTitle.Text = text;
        if (lyric) PillTitle.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, Ms(250)));
        Marquee(PillTitle, PillTitleHost, pauseSeconds: lyric ? 0.5 : 1.5, once: lyric);
    }

    // ---------- Эквалайзер ----------

    /// <summary>
    /// Захват звука работает, только когда он кому-то нужен (эквалайзер или «дыхание» обложки),
    /// виджет на экране и музыка играет.
    /// </summary>
    void UpdateEq()
    {
        var s = Settings.Current;
        var want = (s.PillEqualizer || s.BeatPulse || StripWave || PillWave) && _shown && _playing;
        // Слушаем только процесс плеера, если включено и он нашёлся; иначе — весь звук системы.
        uint? pid = want && s.EqPlayerOnly && _session != null ? AppVolume.ProcessIdOf(_session.SourceAppUserModelId) : null;
        var running = want && _spectrum.Start(pid);
#if DEBUG
        running |= WaveDemo && _shown;
        if (running && Environment.GetEnvironmentVariable("MUSISLAND_WAVE_DEMO") == "fft") _spectrum.Start(); // заміри разом зі слуханням звуку
#endif
        if (!running)
        {
            _spectrum.Stop();
            _beat = _bassAvg = 0;
            BeatScale.ScaleX = BeatScale.ScaleY = PillBeatScale.ScaleX = PillBeatScale.ScaleY = 1;
        }
        _eqRunning = running;
        // Метроном нужен, если работает звук или крутится живой фон (он тоже только пока играет музыка).
        var spinBg = s.AnimatedBackground && TintOn && _shown && Sounding && !_eco;
        if (running || spinBg || _waveAmp > 0 || BarWaveOn || _barAmp > 0) _liveTimer.Start(); else _liveTimer.Stop(); // хвиля на паузі ще вщухає
        ShowWave();
        var bars = running && s.PillEqualizer;
        EqBars.Visibility = EqBarsBig.Visibility = bars ? Visibility.Visible : Visibility.Collapsed;
        // Значок справа в капсуле: эквалайзер, пока играет; нота — если эквалайзер выключен; пауза iOS — на паузе.
        PillState.Visibility = !bars && _playing ? Visibility.Visible : Visibility.Collapsed;
        PillPause.Visibility = !_playing ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Размер обложки: на паузе чуть меньше, как в Apple Music (если включено).</summary>
    double CoverTarget => _playing || !Settings.Current.PauseShrink ? 1 : 0.88;

    // Кадр «метронома» (30 раз в секунду): столбики догоняют звук, обложка «дышит», фон поворачивается.
    double _bgTurn;
    void LiveFrame()
    {
        var now = Environment.TickCount64;
        var dt = _eqLastFrame == 0 ? 0.033 : Math.Min((now - _eqLastFrame) / 1000.0, 0.1);
        _eqLastFrame = now;
        if (_flowing) return; // на час перетікання живі ефекти завмирають: усі кадри — йому
        var s = Settings.Current;
        // Живой фон: полный оборот за 45 с (то же движение, что было отдельной анимацией, но в общем кадре).
        // Під смужкою ні фону, ні стовпчиків не видно — не рухаємо, щоб велике вікно не перемальовувалось.
        var strip = _island && !_expanded && _notch;
        // Тло під сильним затемненням і крутиться повільно: 8 кроків на секунду не відрізнити від 30, а коштують вони вчетверо менше
        _bgTurn += dt;
        if (!strip && !_eco && (!_expanded || MediaPart.Visibility == Visibility.Visible) && Sounding && s.AnimatedBackground && TintOn && _bgTurn >= 0.12)
        {
            BgRotate.Angle = (BgRotate.Angle + 8 * Math.Min(_bgTurn, 0.2)) % 360;
            if (Look == "Cover") BgPulse.Opacity += (0.12 * _waveBass - BgPulse.Opacity) * 0.6; // тим самим кадром, що й поворот, — зайвого малювання немає
            _bgTurn = 0;
        }
        else if (BgPulse.Opacity > 0 && (strip || _eco || !Sounding)) BgPulse.Opacity = 0;
        if (_eqRunning) ReadSound(s, strip);
        WaveFrame(dt);
        BarFrame();
        if (!_eqRunning && _waveAmp == 0 && _barAmp == 0) UpdateEq(); // хвиля вщухла — метроном більше не потрібен
    }

    void ReadSound(Settings s, bool strip)
    {
        _spectrum.Read(_eqTarget);
#if DEBUG
        if (WaveDemo) // удари 2 рази на секунду й плавна середина
        {
            _eqTarget[0] = 0.25 + 0.75 * Math.Exp(-5 * (_waveTime * 2 % 1));
            _eqTarget[1] = _eqTarget[2] = 0.5 + 0.3 * Math.Sin(_waveTime * 1.7);
        }
#endif
        // Двигаем только видимый набор: столбики капсулы (0–3) или карточки (4–7).
        var pill = _island && !_expanded;
        for (var i = pill ? 0 : AudioSpectrum.Bands; !strip && i < (pill ? AudioSpectrum.Bands : _eqBars.Length); i++)
        {
            var t = _eqTarget[i % AudioSpectrum.Bands];
            // Быстро вверх, плавно вниз — как у настоящих индикаторов уровня.
            _eqShown[i] += (t - _eqShown[i]) * (t > _eqShown[i] ? 0.75 : 0.28);
            var y = 0.2 + 0.8 * _eqShown[i];
            if (Math.Abs(_eqBars[i].ScaleY - y) > 0.005) _eqBars[i].ScaleY = y; // без изменений — без перерисовки
        }

        // Удар = басы резко выше своего среднего за последнюю ~секунду. Так обложка и волна реагируют
        // на бочку, а не просто на громкость.
        var bass = _eqTarget[0];
        _bassAvg += (bass - _bassAvg) * 0.1;
        var hit = Math.Clamp((bass - _bassAvg) * 2.5, 0, 1);
        _beat = hit > _beat ? hit : _beat * 0.74; // мгновенно вверх, плавно назад
        if (s.BeatPulse && !strip && !_eco)
        {
            var scale = 1 + 0.06 * _beat;
            var cover = pill ? PillBeatScale : BeatScale; // «дышит» только видимая обложка
            if (Math.Abs(cover.ScaleX - scale) > 0.002) cover.ScaleX = cover.ScaleY = scale;
        }
    }

    // ---------- Цвет под обложку ----------

    void AnimateAccent()
    {
        var to = Settings.Current.AccentFromCover ? _accent : Colors.White;
        AccentBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, Ms(600)));
    }

    /// <summary>Обложка 16×16: и фон-«размытие», и источник цвета. Считается один раз на трек.</summary>
    static BitmapSource Tiny(BitmapSource src)
    {
        var small = new FormatConvertedBitmap(
            new TransformedBitmap(src, new ScaleTransform(16.0 / src.PixelWidth, 16.0 / src.PixelHeight)),
            PixelFormats.Bgra32, null, 0);
        var cached = new CachedBitmap(small, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        cached.Freeze();
        return cached;
    }

    static Color Accent(BitmapSource tiny)
    {
        var stride = tiny.PixelWidth * 4;
        var px = new byte[stride * tiny.PixelHeight];
        tiny.CopyPixels(px, stride, 0);
        return PickAccent(px);
    }

    /// <summary>Самый «сочный» пиксель (насыщенность × яркость), осветлённый для тёмного фона. Серое → белый.</summary>
    internal static Color PickAccent(byte[] bgra)
    {
        var best = Colors.White;
        var bestScore = 0.2;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var (h, s, v) = ToHsv(bgra[i + 2], bgra[i + 1], bgra[i]);
            var score = s * v;
            if (score > bestScore)
            {
                bestScore = score;
                best = FromHsv(h, Math.Min(s, 0.7), Math.Max(v, 0.9));
            }
        }
        return best;
    }

    static (double h, double s, double v) ToHsv(byte r8, byte g8, byte b8)
    {
        double r = r8 / 255.0, g = g8 / 255.0, b = b8 / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        var h = d == 0 ? 0
            : max == r ? 60 * ((g - b) / d % 6)
            : max == g ? 60 * ((b - r) / d + 2)
            : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x)
            : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    // ---------- Бегущая строка ----------

    /// <param name="once">Один проход без возврата — для строк текста песни, которые живут пару секунд.</param>
    static void Marquee(TextBlock text, Canvas host, double pauseSeconds = 1.5, bool once = false)
    {
        var tt = (TranslateTransform)text.RenderTransform;
        tt.BeginAnimation(TranslateTransform.XProperty, null);
        host.OpacityMask = null;
        // Ждём раскладки, чтобы знать реальные ширины.
        host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var overflow = text.DesiredSize.Width - host.ActualWidth;
            if (overflow <= 0 || host.ActualWidth <= 0) return;

            // Мягкое затухание текста у правого края, как в iOS
            host.OpacityMask = new LinearGradientBrush(
                new GradientStopCollection { new(Colors.Black, 0), new(Colors.Black, 0.88), new(Colors.Transparent, 1) }, 0);
            if (!Settings.Current.Marquee) return; // бегущая строка выключена — текст просто плавно обрезан

            var pause = TimeSpan.FromSeconds(pauseSeconds);
            var move = TimeSpan.FromSeconds(overflow / (once ? 60 : 35)); // строку текста — побыстрее
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            var a = new DoubleAnimationUsingKeyFrames { RepeatBehavior = new RepeatBehavior(once ? 1 : 2) };
            a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(pause)));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(-overflow - 8, KeyTime.FromTimeSpan(pause + move), ease));
            if (!once)
            {
                a.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow - 8, KeyTime.FromTimeSpan(pause * 2 + move)));
                a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(pause * 2 + move * 2), ease));
            }
            // Крутим ограниченное число раз: бесконечная анимация постоянно грузила бы процессор.
            Timeline.SetDesiredFrameRate(a, 40); // текст едет медленно — 40 кадров хватает
            tt.BeginAnimation(TranslateTransform.XProperty, a);
        });
    }

    // ---------- Прогресс ----------

    internal static TimeSpan Interpolate(TimeSpan pos, DateTimeOffset at, DateTimeOffset now, bool playing, double rate, TimeSpan end)
    {
        var p = playing ? pos + (now - at) * rate : pos;
        if (p < TimeSpan.Zero) p = TimeSpan.Zero;
        if (end > TimeSpan.Zero && p > end) p = end;
        return p;
    }

    TimeSpan Current() => Interpolate(_pos, _posAt, DateTimeOffset.Now, _playing, _rate, _end);

    void UpdateProgress()
    {
        if (_seeking) return;
        var p = Current();
        var fraction = _end > TimeSpan.Zero ? p / _end : 0;
        _lyricsWin?.SetProgress(fraction, p, _end, _playing); // окну текста — всегда, даже когда островок свёрнут
        UpdateBarTimer();
        // Невидимый прогресс виджета не перерисовываем: каждая перерисовка окна стоит процессорного времени.
        if (!_shown || (_island && !_expanded)) return;
        DrawProgress(fraction, p);
    }

    /// <summary>
    /// Полоса прогресса «плывёт», а не прыгает раз в секунду: свой таймер сдвигает её с частотой по её скорости —
    /// при ~2 px/с хватает ~5 сдвигов в секунду (сдвиги меньше пикселя сглаживаются). Не анимация WPF:
    /// та пересчитывается на каждом кадре эквалайзера и фона (60 раз в секунду) — замерено, +5–7% ядра.
    /// </summary>
    void UpdateBarTimer()
    {
        var widgetBar = _shown && (!_island || _expanded) ? ProgressHost.ActualWidth : 0;
        var widest = Math.Max(widgetBar, _lyricsWin?.BarWidth ?? 0);
        if (!_playing || _end <= TimeSpan.Zero || widest <= 0) { _barTimer.Stop(); return; }
        var pxPerSecond = widest / _end.TotalSeconds * _rate;
        _barTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(1 / (pxPerSecond * 2.5), 1 / 60.0, 1));
        _barTimer.Start();
    }

    public void SeekToFraction(double fraction) => SeekTo(_end * Math.Clamp(fraction, 0, 1));

    void MoveBar()
    {
        if (_seeking || _end <= TimeSpan.Zero) return;
        var f = Math.Clamp(Current() / _end, 0, 1);
        if (_shown && (!_island || _expanded)) ProgressFill.Width = ProgressHost.ActualWidth * f;
        _lyricsWin?.SetBarFraction(f);
    }

    void DrawProgress(double fraction, TimeSpan p)
    {
        ProgressFill.Width = ProgressHost.ActualWidth * Math.Clamp(fraction, 0, 1);
        ElapsedText.Text = Fmt(p);
        RemainText.Text = "-" + Fmt(_end - p);
    }

    static string Fmt(TimeSpan t) =>
        t < TimeSpan.Zero ? "0:00" : t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    double FractionAt(MouseEventArgs e) => Math.Clamp(e.GetPosition(ProgressHost).X / ProgressHost.ActualWidth, 0, 1);

    void Progress_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // не начинать перетаскивание окна
        if (!_canSeek || _end <= TimeSpan.Zero) return;
        _seeking = true;
        ProgressHost.CaptureMouse();
        Progress_Move(sender, e);
    }

    void Progress_Move(object sender, MouseEventArgs e)
    {
        if (!_seeking) return;
        var f = FractionAt(e);
        DrawProgress(f, _end * f);
    }

    void Progress_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_seeking) return;
        ProgressHost.ReleaseMouseCapture();
        _seeking = false;
        SeekTo(_end * FractionAt(e));
    }

    /// <summary>Перемотка: полоса прогресса и клик по строке в окне текста.</summary>
    public async void SeekTo(TimeSpan target)
    {
        if (!_canSeek) return;
        _pos = target;
        _posAt = DateTimeOffset.Now;
        UpdateProgress();
        UpdateLyric(resync: true);
        try { if (_session is { } s) await s.TryChangePlaybackPositionAsync((_start + target).Ticks); }
        catch { /* приложение отказалось перематывать — таймлайн поправится сам */ }
    }

    /// <summary>Отладка: MUSISLAND_LOG=путь — журнал сообщений от плеера (в релизной сборке ничего не делает).</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    static void DebugLog(string line)
    {
        if (Environment.GetEnvironmentVariable("MUSISLAND_LOG") is { } path)
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
    }

    // ---------- Статистика ----------

    /// <summary>Раз в секунду, пока играет музыка: засчитать прослушанное время текущему треку.</summary>
    void CountListening()
    {
        var now = Environment.TickCount64;
        var elapsed = _lastCount == 0 ? 0 : Math.Min((now - _lastCount) / 1000.0, 5);
        _lastCount = now;
        if (!Settings.Current.CollectStats || !_playing || _session == null) return;
        // «Lil Peep - Godspeed» от «spotrapper» → засчитываем Lil Peep, а не загрузившего.
        var (title, artist) = Lyrics.Clean(_title, _artist);
        Stats.Current.Add(artist, title, elapsed);
        if (++_statsTicks % 60 == 0) Stats.Current.Save(); // на диск — раз в минуту
    }

    // ---------- Текст песни на весь экран ----------

    public void OpenLyricsWindow()
    {
        if (_lyricsWin == null)
        {
            _lyricsWin = new LyricsWindow(this);
            _lyricsWin.Closed += (_, _) => _lyricsWin = null;
            SyncLyricsWindow();
            _lyricsWin.SetLyrics(Settings.Current.Lyrics ? _lyrics : null, LyricsStatusNow);
            UpdateProgress();
            _lyricsWin.SetLine(_lyricIndex);
            UpdateLyric(resync: true);
        }
        _lyricsWin.Show();
        _lyricsWin.Activate();
    }

    void SyncLyricsWindow() =>
        _lyricsWin?.SetTrack(TitleText.Text, ArtistText.Text, CoverBrush.ImageSource, BgBrush.ImageSource);

    void Progress_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateProgress();

    // ---------- Кнопки и меню ----------

    /// <summary>Наведение на кнопку: значок увеличивается с пружинкой и сдвигается на nudgeX (стрелки — в свою сторону).</summary>
    internal static void MakeAlive(Button button, double nudgeX)
    {
        // У «иконочных» кнопок значок — Path; у маленьких (повтор/перемешать) — текст, тогда оживляем саму кнопку.
        var target = button.Content as FrameworkElement ?? button;
        var scale = new ScaleTransform();
        var shift = new TranslateTransform();
        target.RenderTransformOrigin = new Point(0.5, 0.5);
        target.RenderTransform = new TransformGroup { Children = { scale, shift } };
        void Animate(double s, double x, IEasingFunction ease, int ms)
        {
            var d = Ms(ms);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(s, d) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(s, d) { EasingFunction = ease });
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, d) { EasingFunction = ease });
        }
        button.MouseEnter += (_, _) => Animate(1.14, nudgeX, new ElasticEase { Oscillations = 1, Springiness = 5 }, 450);
        button.MouseLeave += (_, _) => Animate(1, 0, new CubicEase { EasingMode = EasingMode.EaseOut }, 250);
    }

    /// <summary>Команда плееру — общая для кнопок виджета и горячих клавиш.</summary>
    public async Task MediaCommand(HotkeyAction a)
    {
        try
        {
            if (_session is not { } s) return;
            if (a == HotkeyAction.PlayPause) await s.TryTogglePlayPauseAsync();
            else if (a == HotkeyAction.Next) await s.TrySkipNextAsync();
            else if (a == HotkeyAction.Prev) await s.TrySkipPreviousAsync();
        }
        catch { /* плеер мог закрыться */ }
    }

    async void Prev_Click(object sender, RoutedEventArgs e) { Nudge(PrevBtn, -1); await MediaCommand(HotkeyAction.Prev); }

    void UpdateShuffleRepeat(GlobalSystemMediaTransportControlsSessionPlaybackInfo info)
    {
        var show = Settings.Current.ShuffleRepeat;
        // Hidden, а не Collapsed: место остаётся, и главные кнопки не съезжают с центра.
        ShuffleBtn.Visibility = show && info.Controls.IsShuffleEnabled ? Visibility.Visible : Visibility.Hidden;
        RepeatBtn.Visibility = show && info.Controls.IsRepeatEnabled ? Visibility.Visible : Visibility.Hidden;
        _shuffle = info.IsShuffleActive == true;
        _repeat = info.AutoRepeatMode ?? RepeatMode.None;
        var dim = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));
        ShuffleBtn.Foreground = _shuffle ? AccentBrush : dim;
        RepeatBtn.Foreground = _repeat != RepeatMode.None ? AccentBrush : dim;
        RepeatBtn.Content = _repeat == RepeatMode.Track ? "" : ""; // повтор одного трека / всех
    }

    async void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        try { if (_session is { } s) await s.TryChangeShuffleActiveAsync(!_shuffle); } catch { }
    }

    async void Repeat_Click(object sender, RoutedEventArgs e)
    {
        // Как в iOS: выкл → весь список → один трек → выкл
        var next = _repeat switch { RepeatMode.None => RepeatMode.List, RepeatMode.List => RepeatMode.Track, _ => RepeatMode.None };
        try { if (_session is { } s) await s.TryChangeAutoRepeatModeAsync(next); } catch { }
    }
    async void Play_Click(object sender, RoutedEventArgs e) => await MediaCommand(HotkeyAction.PlayPause);
    async void Next_Click(object sender, RoutedEventArgs e) { Nudge(NextBtn, 1); await MediaCommand(HotkeyAction.Next); }

    void Settings_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowSettings();
    void Hide_Click(object sender, RoutedEventArgs e) => HideByUser();
    void LyricsMenu_Click(object sender, RoutedEventArgs e) => OpenLyricsWindow();
    void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    // ---------- Окно: показ/скрытие ----------

    void SetVisible(bool visible)
    {
        visible &= Settings.Current.Island && !_userHidden && (!_inGame || _gameSummoned);
        if (visible == _shown) return;
        _shown = visible;
        if (visible) Show();
        var fade = new DoubleAnimation(visible ? 1 : 0, Ms(visible ? 350 : 250))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        if (!visible) fade.Completed += (_, _) => { if (!_shown) Hide(); };
        BeginAnimation(OpacityProperty, fade);
        if (visible) Spring(CardScale, 0.9, 1);
        UpdateEq();
    }

    // ---------- Перетаскивание, прилипание, позиция ----------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled) return;
        if (e.ClickCount == 2 && Settings.Current.LyricsDoubleClick)
        {
            OpenLyricsWindow();
            e.Handled = true;
            return;
        }
        // Нажали на обложку/название — это может быть свайп. Решим по первому движению.
        if (Settings.Current.Swipes && _session != null && IsInside(e.OriginalSource, HeaderRow, LyricPanel))
        {
            _swipeStart = e.GetPosition(this);
            _swiping = false;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        BeginDrag();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_swipeStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - start;
        if (!_swiping)
        {
            if (Math.Abs(d.X) < 8 && Math.Abs(d.Y) < 8) return; // ещё не ясно, что это
            if (Math.Abs(d.Y) >= Math.Abs(d.X))
            {
                // Потянули вверх/вниз — значит, двигаем окно, а не листаем.
                _swipeStart = null;
                ReleaseMouseCapture();
                BeginDrag();
                return;
            }
            _swiping = true;
            _swipeShift.BeginAnimation(TranslateTransform.XProperty, null);
        }
        _swipeShift.X = d.X * 0.6; // «резинка»: контент идёт за мышью с сопротивлением
        HeaderRow.Opacity = LyricPanel.Opacity = 1 - Math.Min(Math.Abs(d.X) / 220, 0.6);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_swipeStart is not { } start) return;
        var dx = e.GetPosition(this).X - start.X;
        _swipeStart = null;
        ReleaseMouseCapture();
        if (_swiping && Math.Abs(dx) > 70) SwipeTrack(dx < 0 ? HotkeyAction.Next : HotkeyAction.Prev);
        else if (_swiping) SwipeSettle(0, 1, 350, new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut });
        _swiping = false;
    }

    /// <summary>Свайп сработал: текущий трек уезжает, плееру — команда, новый въезжает с другой стороны.</summary>
    async void SwipeTrack(HotkeyAction a)
    {
        _lastSwipe = Environment.TickCount64;
        var outX = a == HotkeyAction.Next ? -140.0 : 140.0;
        SwipeSettle(outX, 0, 160, new CubicEase { EasingMode = EasingMode.EaseIn });
        await MediaCommand(a);
        await Task.Delay(180);
        _swipeShift.BeginAnimation(TranslateTransform.XProperty, null);
        _swipeShift.X = -outX;
        SwipeSettle(0, 1, 420, new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut });
    }

    void SwipeSettle(double x, double opacity, int ms, IEasingFunction ease)
    {
        _swipeShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, Ms(ms)) { EasingFunction = ease });
        var fade = new DoubleAnimation(opacity, Ms(ms));
        fade.Completed += (_, _) =>
        {
            // Снимаем анимации, чтобы следующий свайп мог задавать значения напрямую.
            HeaderRow.BeginAnimation(OpacityProperty, null);
            LyricPanel.BeginAnimation(OpacityProperty, null);
            HeaderRow.Opacity = LyricPanel.Opacity = opacity;
        };
        HeaderRow.BeginAnimation(OpacityProperty, fade);
        LyricPanel.BeginAnimation(OpacityProperty, fade);
    }

    IntPtr HorizontalWheelHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_MOUSEHWHEEL = 0x020E;
        if (msg != WM_MOUSEHWHEEL || !Settings.Current.Swipes || _session == null) return IntPtr.Zero;
        var delta = (short)((long)wParam >> 16);
        var now = Environment.TickCount64;
        if (now - _lastSwipe < 700) { handled = true; return IntPtr.Zero; } // один жест — один трек
        _hwheelAcc += delta;
        if (Math.Abs(_hwheelAcc) >= 240)
        {
            SwipeTrack(_hwheelAcc > 0 ? HotkeyAction.Next : HotkeyAction.Prev);
            _hwheelAcc = 0;
        }
        handled = true;
        return IntPtr.Zero;
    }

    static bool IsInside(object source, params FrameworkElement[] zones)
    {
        for (var d = source as DependencyObject; d != null;
             d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (zones.Contains(d)) return true;
        return false;
    }

    void BeginDrag()
    {
        DragMove(); // блокирует до отпускания мыши
        if (_inGame) return; // в игре — двигаем свободно и не запоминаем: после игры вернётся на место
        // Островок всегда «встаёт» сверху по центру монитора, куда его перетащили.
        if (_island) { PlaceIsland(true); SavePosition(Left, Top); return; }
        var (x, y) = Settings.Current.SnapToEdges ? SnapTarget() : (Left, Top);
        if (x != Left || y != Top) MoveTo(x, y);
        SavePosition(x, y);
    }

    /// <summary>Видимая карточка (без поля под тень) в координатах экрана.</summary>
    Rect CardRect(double left, double top) =>
        new(left + ShadowMargin, top + ShadowMargin,
            Math.Max(0, ActualWidth - 2 * ShadowMargin), Math.Max(0, ActualHeight - 2 * ShadowMargin));

    /// <summary>Рабочая область (без панели задач) монитора, на котором карточка.</summary>
    Rect WorkAreaFor(Rect card)
    {
        // PerMonitorV2: GetDpi(this) — масштаб монітора, де вікно зараз, тож пікселі й DIP тут узгоджені.
        var dpi = VisualTreeHelper.GetDpi(this);
        var px = new System.Drawing.Rectangle(
            (int)(card.X * dpi.DpiScaleX), (int)(card.Y * dpi.DpiScaleY),
            (int)(card.Width * dpi.DpiScaleX), (int)(card.Height * dpi.DpiScaleY));
        var wa = System.Windows.Forms.Screen.FromRectangle(px).WorkingArea;
        return new Rect(wa.X / dpi.DpiScaleX, wa.Y / dpi.DpiScaleY, wa.Width / dpi.DpiScaleX, wa.Height / dpi.DpiScaleY);
    }

    (double x, double y) SnapTarget()
    {
        const double reach = 28, gap = 12;
        var c = CardRect(Left, Top);
        var wa = WorkAreaFor(c);
        double x = Left, y = Top;
        if (Math.Abs(c.Left - wa.Left) < reach) x = wa.Left + gap - ShadowMargin;
        else if (Math.Abs(c.Right - wa.Right) < reach) x = wa.Right - gap - c.Width - ShadowMargin;
        if (Math.Abs(c.Top - wa.Top) < reach) y = wa.Top + gap - ShadowMargin;
        else if (Math.Abs(c.Bottom - wa.Bottom) < reach) y = wa.Bottom - gap - c.Height - ShadowMargin;
        return (x, y);
    }

    void MoveTo(double x, double y)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var ax = new DoubleAnimation(x, Ms(220)) { EasingFunction = ease };
        var ay = new DoubleAnimation(y, Ms(220)) { EasingFunction = ease };
        // Снимаем анимацию после окончания, иначе она «держит» Left/Top и следующее перетаскивание не сработает.
        ax.Completed += (_, _) => { BeginAnimation(LeftProperty, null); Left = x; };
        ay.Completed += (_, _) => { BeginAnimation(TopProperty, null); Top = y; };
        BeginAnimation(LeftProperty, ax);
        BeginAnimation(TopProperty, ay);
    }

    void LoadPosition()
    {
        // Окно ещё не показано — меряем размер вручную.
        Root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = Root.DesiredSize; // уже включает поле под тень
        var s = Settings.Current;
        if (s.Left is double l && s.Top is double t)
        {
            var card = new Rect(l + ShadowMargin, t + ShadowMargin, size.Width - 2 * ShadowMargin, size.Height - 2 * ShadowMargin);
            // Монитор могли отключить — тогда сохранённая позиция за пределами экранов.
            if (WorkAreaFor(card).IntersectsWith(card)) { Left = l; Top = t; }
            else s.Left = null;
        }
        if (s.Left == null)
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - size.Width + ShadowMargin - 12;
            Top = wa.Bottom - size.Height + ShadowMargin - 12;
        }
        // Островок — на том же мониторе, но сверху по центру.
        if (_island) PlaceIsland(false);
    }

    public void ResetPosition()
    {
        Settings.Current.Left = Settings.Current.Top = null;
        LoadPosition();
        SavePosition(Left, Top);
    }

    static void SavePosition(double x, double y)
    {
        Settings.Current.Left = x;
        Settings.Current.Top = y;
        Settings.Current.Save();
    }

    // ---------- Анимации ----------

    static Duration Ms(int ms) => new(TimeSpan.FromMilliseconds(ms));

    static void Spring(ScaleTransform t, double from, double to)
    {
        var a = new DoubleAnimation(from, to, Ms(500))
        {
            EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 6, EasingMode = EasingMode.EaseOut }
        };
        t.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        t.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }
}
