using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using WinForms = System.Windows.Forms;

namespace Musisland;

public partial class App : Application
{
    Mutex? _single;
    WinForms.NotifyIcon? _tray;
    MainWindow? _widget;
    SettingsWindow? _settings;
    Hotkeys? _hotkeys;
    WinForms.ToolStripMenuItem? _updateItem;
    Updater.Release? _update;
    readonly System.Windows.Threading.DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    void OnStartup(object sender, StartupEventArgs e)
    {
        // Только один экземпляр: второй запуск просто закрывается.
        var name = @"Local\Musisland.MediaWidget";
#if DEBUG
        if (Environment.GetEnvironmentVariable("MUSISLAND_DATA") is { } data) name += ".Test." + System.IO.Path.GetFileName(data); // своя копія на кожен профіль
#endif
        _single = new Mutex(true, name, out var first);
        if (!first) { Shutdown(); return; }

#if DEBUG
        SelfCheck();
#endif
        // По умолчанию — отрисовка процессором: видеодвижок WPF добавляет памяти (замерено: +24 МБ).
        // Зато видеокартой вдвое меньше нагрузка на процессор с живыми эффектами (~4% → ~2% ядра) — выбор в настройках.
        if (!Settings.Current.GpuRendering)
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        // Анимации — 60 кадров (по умолчанию в WPF). 144 — только для раскрытия островка (SetMask):
        // глобальные 144 крутили на этой частоте и мелкие анимации текста песни — замерено, до 20% ядра.

        Autostart.MigrateOldName();

        // Окно создаётся скрытым и само появляется, когда что-то играет.
        Theme.Watch();
        _widget = new MainWindow();
        MainWindow = _widget;
        _hotkeys = new Hotkeys(_widget.Handle, OnHotkey);
        RetryHotkeys(ApplyHotkeys());
        CreateTray();
        // Сразу после установки (установщик передаёт --setup) или при самом первом запуске — открыть настройки.
        // Подія не спливає вгору деревом, тож ловимо її на кожному елементі. Вимикаються підказки острівця й буфера; підписи графіків лишаються
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.ToolTipOpeningEvent, new System.Windows.Controls.ToolTipEventHandler((o, a) =>
        {
            if (!Settings.Current.Tips && Window.GetWindow((DependencyObject)o) is Musisland.MainWindow or Musisland.ClipboardWindow) a.Handled = true;
        }));
        if (e.Args.Contains("--setup") || Settings.IsFirstRun) ShowSettings();
        AfterUpdate();
        // Первая проверка обновлений — через минуту после запуска (не мешаем старту), дальше — раз в 12 часов.
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(12);
            if (Settings.Current.AutoUpdateCheck) await CheckForUpdatesAsync(notify: true);
        };
        _updateTimer.Start();
    }

    async void OnHotkey(HotkeyAction a)
    {
        if (a == HotkeyAction.Toggle) ToggleWidget();
        else if (a == HotkeyAction.PasteNext) _widget?.PasteNext();
        else if (a == HotkeyAction.ShowClipboard) _widget?.ShowClipboardWindow();
        else if (a == HotkeyAction.Strip) _widget?.ToggleStrip();
        else if (a == HotkeyAction.Search) _widget?.ShowSearch();
        else if (a == HotkeyAction.Shot) _widget?.ShowShot();
        else if (_widget != null) await _widget.MediaCommand(a);
    }

    /// <summary>
    /// Сочетание бывает занято в момент запуска: при обновлении его ещё держит закрывающаяся старая копия,
    /// при входе в Windows — программа, стартовавшая раньше. Повторяем через 3, 10 и 30 секунд, а не сдаёмся молча.
    /// </summary>
    void RetryHotkeys(List<HotkeyAction> failed)
    {
        if (failed.Count == 0) return;
        var delays = new Queue<int>([3, 10, 30]);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(delays.Dequeue()) };
        timer.Tick += (_, _) =>
        {
            if (ApplyHotkeys().Count == 0 || delays.Count == 0) { timer.Stop(); return; }
            timer.Interval = TimeSpan.FromSeconds(delays.Dequeue());
        };
        timer.Start();
    }

    /// <summary>Регистрирует горячие клавиши из настроек; возвращает те, что заняты другими программами.</summary>
    public List<HotkeyAction> ApplyHotkeys()
    {
        _widget?.HoldKeys(false);
        return _hotkeys?.Apply(Settings.Current) ?? [];
    }

    /// <summary>Пока в настройках вводят новое сочетание, старые не должны перехватывать нажатия.</summary>
    public void SuspendHotkeys()
    {
        _widget?.HoldKeys(true);
        _hotkeys?.UnregisterAll();
    }

    void CreateTray()
    {
        // Тёмное меню со скруглёнными углами — в одном стиле с меню виджета.
        var menu = new WinForms.ContextMenuStrip
        {
            Renderer = DarkMenu.Renderer, BackColor = DarkMenu.Back, ForeColor = System.Drawing.Color.White,
            Font = new System.Drawing.Font("Segoe UI", 10f), ShowImageMargin = false, Padding = new WinForms.Padding(4),
        };
        menu.Opened += (_, _) => Native.RoundCorners(menu.Handle);
        menu.Items.Add("Показати / сховати острівець", null, (_, _) => ToggleWidget());
        menu.Items.Add("Налаштування", null, (_, _) => ShowSettings());
        menu.Items.Add("Текст пісні на весь екран", null, (_, _) => _widget?.OpenLyricsWindow());
        menu.Items.Add("Статистика", null, (_, _) => new StatsWindow().Show());
        var players = new WinForms.ToolStripMenuItem("Плеєр");
        players.DropDown.Renderer = DarkMenu.Renderer;
        players.DropDown.BackColor = DarkMenu.Back;
        players.DropDown.ForeColor = System.Drawing.Color.White;
        players.DropDown.Opened += (_, _) => Native.RoundCorners(players.DropDown.Handle);
        menu.Items.Add(players);
        // Список плееров собираем при каждом открытии меню: они запускаются и закрываются.
        menu.Opening += async (_, _) =>
        {
            players.DropDownItems.Clear();
            var current = Settings.Current.PreferredPlayer;
            AddPlayer(players, "Автоматично (що грає зараз)", null, current == null);
            if (_widget == null) return;
            foreach (var p in await _widget.GetPlayersAsync())
                AddPlayer(players, p.Label.Length > 60 ? p.Label[..57] + "…" : p.Label, p.Id, current == p.Id);
        };
        menu.Items.Add(new WinForms.ToolStripSeparator());
        _updateItem = new WinForms.ToolStripMenuItem { Visible = false, Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) };
        _updateItem.Click += async (_, _) => await InstallUpdateAsync();
        menu.Items.Add(_updateItem);
        menu.Items.Add("Вихід", null, (_, _) => Shutdown());

        using var iconStream = typeof(App).Assembly.GetManifestResourceStream("Musisland.icon.ico")!;
        _tray = new WinForms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream, WinForms.SystemInformation.SmallIconSize),
            Text = "ORBIT — острівець",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) ToggleWidget(); };
        _tray.BalloonTipClicked += async (_, _) => { if (_update != null) await InstallUpdateAsync(); };
    }

    void AddPlayer(WinForms.ToolStripMenuItem parent, string text, string? id, bool isChecked)
    {
        var item = new WinForms.ToolStripMenuItem(text) { Checked = isChecked };
        item.Click += (_, _) => _widget?.SetPlayer(id);
        parent.DropDownItems.Add(item);
    }

    /// <summary>Острівець вимкнено зовсім — клік по значку відкриває налаштування, де його можна повернути.</summary>
    public void ToggleWidget()
    {
        if (Settings.Current.Island) _widget?.ToggleByUser(); else ShowSettings();
    }

    /// <summary>Інший вигляд вікна налаштувань: відкриваємо наново на тому ж місці й тій самій сторінці.</summary>
    public void ReopenSettings(int page)
    {
        if (_settings is not { } old) return;
        var at = old.RestoreBounds;
        old.Close();
        ShowSettings(at, page);
    }

    public void ShowSettings(Rect? at = null, int page = 0)
    {
        if (_widget == null) return;
        if (_settings == null)
        {
            _settings = new SettingsWindow(_widget);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Nav.SelectedIndex = page;
            if (at is { } r)
            {
                _settings.WindowStartupLocation = WindowStartupLocation.Manual;
                (_settings.Left, _settings.Top, _settings.Width, _settings.Height) = (r.Left, r.Top, r.Width, r.Height);
            }
        }
        _settings.Show();
        _settings.Activate();
    }

    // ---------- Обновления ----------

    /// <summary>Узнать о новой версии. Ничего не устанавливает — только показывает пункт в трее (и уведомление).</summary>
    public async Task<Updater.Release?> CheckForUpdatesAsync(bool notify)
    {
        var r = await Updater.CheckAsync();
        _update = r;
        if (_updateItem != null)
        {
            _updateItem.Visible = r != null;
            _updateItem.Text = r != null ? $"Оновити до {r.Version}" : "";
        }
        if (r == null || !notify) return r;
        var seen = News.Seen;
        if (Settings.Current.UpdateNews && seen.Offered != r.Version) // вікно — один раз на версію, далі лише нагадування в треї
        {
            News.Seen = seen with { Offered = r.Version };
            _ = ShowNewsAsync(r, corner: true);
        }
        else
            _tray?.ShowBalloonTip(8000, "ORBIT", $"Доступна версія {r.Version}. Натисніть, щоб оновити.", WinForms.ToolTipIcon.Info);
        return r;
    }

    /// <summary>Перший запуск нової версії: показати, що змінилося з тієї, що працювала до неї.</summary>
    void AfterUpdate()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariables().Keys.Cast<string>().Any(k => k.StartsWith("MUSISLAND_SELFTEST") || k.StartsWith("MUSISLAND_SNAPSHOT"))) return;
#endif
        var seen = News.Seen;
        if (seen.Ran == Updater.Current) return;
        News.Seen = seen with { Ran = Updater.Current };
        if (!Settings.IsFirstRun && Settings.Current.UpdateNews && !(seen.Ran > Updater.Current)) _ = ShowNewsAsync(null, corner: true, seen.Ran);
    }

    /// <summary>Вікно «Що нового»: про версію, яку можна встановити, або про встановлену.</summary>
    public async Task ShowNewsAsync(Updater.Release? offer, bool corner = false, Version? after = null)
    {
        string? log;
        if (offer != null) (log, after) = (await Updater.ChangelogAsync(offer), Updater.Current);
        else
        {
            using var own = new System.IO.StreamReader(typeof(App).Assembly.GetManifestResourceStream("CHANGELOG.md")!);
            log = own.ReadToEnd();
        }
        var parts = News.Since(log ?? "", after, offer?.Version ?? Updater.Current);
        if (offer == null && parts.Count == 0) return;
        while (corner && Native.FullscreenAppInFront() == true) await Task.Delay(TimeSpan.FromSeconds(30)); // не поверх гри чи фільму
        foreach (var old in Windows.OfType<NewsWindow>().ToList()) old.Close();
        var w = new NewsWindow(offer != null ? $"Вийшла версія {offer.Version}" : corner ? $"ORBIT оновлено до {Updater.Current}" : $"Що нового в ORBIT {Updater.Current}", parts, offer, corner);
        w.Show();
        if (!corner) w.Activate();
    }

    public Updater.Release? Update => _update;

    /// <summary>Только по действию пользователя: скачать, проверить, установить, перезапуститься.</summary>
    public async Task<bool> InstallUpdateAsync()
    {
        if (_update == null) return false;
        if (await Updater.DownloadAndRunAsync(_update))
        {
            Shutdown(); // установщик заменит файл и сам запустит новую версию
            return true;
        }
        _tray?.ShowBalloonTip(6000, "ORBIT", "Не вдалося завантажити оновлення. Спробуйте пізніше.", WinForms.ToolTipIcon.Warning);
        return false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Без этого иконка-призрак висит в трее до наведения мыши.
        _tray?.Dispose();
        base.OnExit(e);
    }

#if DEBUG
    static void SelfCheck()
    {
        // интерполяция позиции трека
        var t0 = DateTimeOffset.Now;
        static TimeSpan s(int sec) => TimeSpan.FromSeconds(sec);
        Debug.Assert(Musisland.MainWindow.Interpolate(s(10), t0, t0.AddSeconds(5), true, 1, s(60)) == s(15));
        Debug.Assert(Musisland.MainWindow.Interpolate(s(10), t0, t0.AddSeconds(5), false, 1, s(60)) == s(10));
        Debug.Assert(Musisland.MainWindow.Interpolate(s(58), t0, t0.AddSeconds(5), true, 1, s(60)) == s(60));

        // цвет из обложки: красная → красноватый акцент, серая → белый
        static byte[] Fill(byte b, byte g, byte r) => Enumerable.Repeat(new[] { b, g, r, (byte)255 }, 16).SelectMany(x => x).ToArray();
        var red = Musisland.MainWindow.PickAccent(Fill(20, 20, 200));
        Debug.Assert(red.R > 200 && red.G < 120 && red.B < 120);
        Debug.Assert(Musisland.MainWindow.PickAccent(Fill(128, 128, 128)) == Colors.White);

        // надёжное хранение: атомарная запись с копией; испорченный файл → резервная копия, а не значения по умолчанию
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "musisland-selfcheck");
        System.IO.Directory.CreateDirectory(dir);
        var file = System.IO.Path.Combine(dir, "s.json");
        foreach (var f in System.IO.Directory.GetFiles(dir)) System.IO.File.Delete(f);
        SafeJson.Write(file, new Settings { HotkeyToggle = "Alt+Shift+C" });
        SafeJson.Write(file, new Settings { HotkeyToggle = "Alt+Shift+X" }); // прошлая версия ушла в резервную копию
        Debug.Assert(SafeJson.Read<Settings>(file)!.HotkeyToggle == "Alt+Shift+X");
        System.IO.File.WriteAllText(file, "{\"HotkeyToggle\": \"Alt+Sh"); // обрезанный файл, как при сбое записи
        Debug.Assert(SafeJson.Read<Settings>(file)!.HotkeyToggle == "Alt+Shift+C"); // спасли из копии
        Debug.Assert(System.IO.Directory.GetFiles(dir, "s.json.broken-*").Length == 0); // копия прочиталась — откладывать нечего
        System.IO.Directory.Delete(dir, recursive: true);

        // статистика: итоги недели
        var st = new Stats();
        var day = new DateTime(2026, 12, 10);
        st.Add("A", "t1", 120, day);
        st.Add("A", "t2", 60, day.AddDays(-1));
        st.Add("B", "t3", 30, day.AddDays(-10)); // старше недели — не считается
        var wk = st.Week(day);
        Debug.Assert(wk.TodaySeconds == 120 && wk.WeekSeconds == 180 && wk.TopArtists[0] == ("A", 180) && wk.TopTracks.Count == 2);

        // обновления: разбор ответа GitHub
        const string release = """
            {"tag_name":"v1.2.0","html_url":"https://github.com/o/musisland/releases/tag/v1.2.0","assets":[
              {"name":"notes.txt","browser_download_url":"https://github.com/o/musisland/releases/download/v1.2.0/notes.txt"},
              {"name":"musisland-setup-1.2.0.exe","digest":"sha256:ABC123","browser_download_url":"https://github.com/o/musisland/releases/download/v1.2.0/musisland-setup-1.2.0.exe"}]}
            """;
        var rel = Updater.Parse(release, new Version(1, 0, 0))!;
        // З версії 2.2 інсталятор зветься ORBIT-setup-…; годиться будь-яке з двох імен
        Debug.Assert(Updater.Parse(release.Replace("musisland-setup-", "ORBIT-setup-"), new Version(1, 0, 0))!.SetupUrl.EndsWith("ORBIT-setup-1.2.0.exe"));
        Debug.Assert(rel.Version == new Version(1, 2, 0) && rel.SetupUrl.EndsWith("musisland-setup-1.2.0.exe") && rel.Sha256 == "ABC123");
        Debug.Assert(Updater.Parse(release, new Version(1, 2, 0)) == null); // та же версия — не обновляем

        // горячие клавиши: разбор сочетаний
        Debug.Assert(Hotkeys.TryParse("Ctrl+Alt+M", out var mods, out var vk) && mods == 3 && vk == 0x4D);
        Debug.Assert(!Hotkeys.TryParse("M", out _, out _)); // без модификатора нельзя
        Debug.Assert(Hotkeys.Format(System.Windows.Input.Key.M, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt) == "Ctrl+Alt+M");

        // эквалайзер: автоусиление
        double peak = 0;
        Debug.Assert(AudioSpectrum.Normalize(0, ref peak) == 0); // тишина
        Debug.Assert(AudioSpectrum.Normalize(1, ref peak) == 1 && peak == 1);
        Debug.Assert(Math.Abs(AudioSpectrum.Normalize(0.25, ref peak) - 0.5) < 0.01); // четверть пика → половина столбика
        using (var probe = new AudioSpectrum()) Debug.Assert(probe.Start(), "захват системного звука не запустился");

        // текст песни: разбор LRC, поиск строки по времени, чистка названий
        var lrc = Lyrics.Parse(string.Join('\n', "[00:01.50] раз", "[00:03.00][00:10.00] два", "[00:05.00]", "мусор без метки"))!;
        Debug.Assert(lrc.Count == 4 && lrc[0].Text == "раз" && lrc[2].Text == "♪" && lrc[3].At == TimeSpan.FromSeconds(10));
        Debug.Assert(Lyrics.IndexAt(lrc, TimeSpan.FromSeconds(0.5)) == -1);
        Debug.Assert(Lyrics.IndexAt(lrc, TimeSpan.FromSeconds(4)) == 1);
        Debug.Assert(Lyrics.Clean("AQUAKEY - Hate Everything About You (prod. x)", "@aquagwap") == ("Hate Everything About You", "AQUAKEY"));

        // караоке: слова делят время строки по длине; уже спетые — сразу, на паузе — не подсвечиваем
        var ws = Lyrics.WordStarts(["a", "bbb"], TimeSpan.FromSeconds(10)); // поётся 2·0,55+0,8 = 1,9 с
        Debug.Assert(ws[0] == TimeSpan.Zero && Math.Abs(ws[1].TotalSeconds - 1.9 * 3 / 8) < 0.001);
        var kd = Lyrics.KaraokeDelays(["a", "bbb"], TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(0.5), true, 1);
        Debug.Assert(kd[0] == TimeSpan.Zero && Math.Abs(kd[1]!.Value.TotalSeconds - (0.7125 - 0.5)) < 0.001);
        Debug.Assert(Lyrics.KaraokeDelays(["a", "bbb"], TimeSpan.FromSeconds(10), TimeSpan.Zero, false, 1)[1] == null);

        // громкость: какие звуковые сессии относятся к плееру
        Debug.Assert(AppVolume.Match("Spotify.exe", ["chrome", "Spotify", "Discord"]).SequenceEqual([1]));
        Debug.Assert(AppVolume.Match("CA9422711AE1A81C", ["Discord", "chrome", "chrome"]).SequenceEqual([1, 2])); // PWA → браузер
    }
#endif
}

/// <summary>Цвета тёмного меню в трее (WinForms), как у тёмных меню iOS / Windows 11.</summary>
sealed class DarkMenu : WinForms.ProfessionalColorTable
{
    public static readonly System.Drawing.Color Back = System.Drawing.Color.FromArgb(28, 28, 30);
    static readonly System.Drawing.Color Hover = System.Drawing.Color.FromArgb(58, 58, 60);
    static readonly System.Drawing.Color Line = System.Drawing.Color.FromArgb(56, 56, 58);
    public static readonly WinForms.ToolStripProfessionalRenderer Renderer = new(new DarkMenu()) { RoundedEdges = true };

    public override System.Drawing.Color ToolStripDropDownBackground => Back;
    public override System.Drawing.Color MenuBorder => Line;
    public override System.Drawing.Color MenuItemBorder => Hover;
    public override System.Drawing.Color MenuItemSelected => Hover;
    public override System.Drawing.Color MenuItemSelectedGradientBegin => Hover;
    public override System.Drawing.Color MenuItemSelectedGradientEnd => Hover;
    public override System.Drawing.Color MenuItemPressedGradientBegin => Hover;
    public override System.Drawing.Color MenuItemPressedGradientEnd => Hover;
    public override System.Drawing.Color ImageMarginGradientBegin => Back;
    public override System.Drawing.Color ImageMarginGradientMiddle => Back;
    public override System.Drawing.Color ImageMarginGradientEnd => Back;
    public override System.Drawing.Color SeparatorDark => Line;
    public override System.Drawing.Color SeparatorLight => Line;
    public override System.Drawing.Color CheckBackground => Hover;
    public override System.Drawing.Color CheckSelectedBackground => Hover;
    public override System.Drawing.Color CheckPressedBackground => Hover;
}
