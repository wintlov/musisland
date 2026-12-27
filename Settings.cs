using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Musisland;

/// <summary>Настройки виджета, хранятся в %APPDATA%\musisland\settings.json.</summary>
public class Settings
{
    public bool ShowTimes { get; set; } = true;
    public bool ShowButtons { get; set; } = true;
    /// <summary>Лишилося для налаштувань до 2.2.1, див. Upgrade.</summary>
    public bool BlurBackground { get; set; } = true;
    public bool AccentFromCover { get; set; } = true;
    public bool SnapToEdges { get; set; } = true;
    public bool IslandMode { get; set; }
    /// <summary>Острівець узагалі. Вимкнено — на екрані його немає, а пошук, знімки й буфер працюють далі.</summary>
    public bool Island { get; set; } = true;
    // Полицю, віджети й запити від iPhone видно лише в острівці: без нього вони теж стоять
    [JsonIgnore] public bool ShelfOn => Island && Shelf;
    [JsonIgnore] public bool AirBridgeOn => Island && AirBridge;
    [JsonIgnore] public bool WidgetsOn => Island && Widgets;
    public bool PillEqualizer { get; set; } = true;
    public bool HideInGames { get; set; } = true;
    public bool ExpandOnTrackChange { get; set; } = true;
    public bool WheelVolume { get; set; } = true;
    public bool Lyrics { get; set; } = true;
    public bool LyricsInPill { get; set; } = true;
    public bool BeatPulse { get; set; } = true;
    public bool ShuffleRepeat { get; set; } = true;
    public bool Swipes { get; set; }
    public bool AnimatedBackground { get; set; } = true;
    public bool EqPlayerOnly { get; set; } = true;
    public bool LyricsDoubleClick { get; set; } = true;
    public bool CollectStats { get; set; } = true;
    public bool AutoUpdateCheck { get; set; } = true;
    /// <summary>Вікно «Що нового»: коли вийшла нова версія і після оновлення.</summary>
    public bool UpdateNews { get; set; } = true;
    public bool LyricWave { get; set; } = true;
    public bool KaraokeWords { get; set; } = true;
    public bool Marquee { get; set; } = true;
    public bool PauseShrink { get; set; } = true;
    public bool GpuRendering { get; set; }
    /// <summary>ORBIT File Shelf: островок приймає перетягнуті файли і лишається видимим без музики.</summary>
    public bool Shelf { get; set; } = true;
    public bool ShelfRemember { get; set; } = true;
    /// <summary>Островок розкривається, коли перетягування лише наближається до нього.</summary>
    public bool ShelfMagnet { get; set; } = true;
    /// <summary>Файли, отримані через AirBridge, одразу з'являються на полиці.</summary>
    public bool BridgeToShelf { get; set; } = true;
    /// <summary>Передача файлів: зелена обводка з прогресом і галочка в капсулі. Вимкнено — розкривається картка.</summary>
    public bool TransferGlow { get; set; } = true;
    /// <summary>Файл прийшов — острівець пружно стискається й розправляється.</summary>
    public bool TransferPop { get; set; } = true;
    /// <summary>Логотип у налаштуваннях стежить за мишкою.</summary>
    public bool LiveLogo { get; set; } = true;
    /// <summary>Розгорнутий стос — сітка, де можна вибрати кілька файлів. Вимкнено — рядок плиток.</summary>
    public bool StackGrid { get; set; } = true;
    /// <summary>Вкладки острівця — значки; назва лише у відкритої.</summary>
    public bool TabIcons { get; set; } = true;
    /// <summary>Перехід між вкладками: вміст з'їжджає, підсвітка перетікає.</summary>
    public bool TabSlide { get; set; } = true;
    /// <summary>Підказки на смужці: рівень гучності й назва нового треку.</summary>
    public bool StripVolume { get; set; } = true;
    public bool StripTrack { get; set; }
    /// <summary>Прикраси: обкладинка перелітає й перегортається, смуга пісні хвилюється, файл падає в острівець.</summary>
    public bool ButtonSpring { get; set; } = true;
    public bool TitleRoll { get; set; } = true;
    /// <summary>Стиль острівця: Black, Glass, Cover.</summary>
    public string IslandLook { get; set; } = "Black";
    public bool CoverFly { get; set; } = true;
    public bool CoverFlip { get; set; } = true;
    /// <summary>Хвиля на смузі пісні: вимкнена, доки людина сама не ввімкне.</summary>
    public bool LiveBar { get; set; }
    public bool ShelfMotion { get; set; } = true;
    /// <summary>Наведення на файл у полиці: Fan, Buttons, Focus, Photo.</summary>
    public string ShelfHover { get; set; } = "Fan";
    /// <summary>Значок полиці з числом файлів поруч з еквалайзером.</summary>
    public bool ShelfChip { get; set; }
    public bool ClipMotion { get; set; } = true;
    /// <summary>Нижня панель вікна буфера: картинка або текст запису під мишкою.</summary>
    public bool ClipPreview { get; set; } = true;
    /// <summary>Позначити кілька записів буфера й вставити їх разом.</summary>
    public bool ClipMulti { get; set; } = true;
    /// <summary>Спливні пояснення, коли затримати мишку на елементі острівця.</summary>
    public bool Tips { get; set; }
    public bool DropFall { get; set; } = true;
    /// <summary>Економний режим: Auto (гра, важке навантаження, енергозбереження), Always, Never.</summary>
    public string EcoMode { get; set; } = "Auto";
    /// <summary>Окреме вікно буфера за гарячою клавішею (Win+Alt+V).</summary>
    public bool ClipboardWindow { get; set; } = true;
    /// <summary>Черга вставлення (кнопка «+» і гаряча клавіша Alt+Shift+V).</summary>
    public bool ClipboardQueue { get; set; } = true;
    /// <summary>ORBIT Quick Actions у меню полиці.</summary>
    public bool QuickActions { get; set; } = true;
    /// <summary>Результати швидких дій — поруч з оригіналом (інакше в папку ORBIT у «Завантаженнях»).</summary>
    public bool QuickActionsNextToOriginal { get; set; } = true;
    /// <summary>Ховати вкладки «Буфер» і «Пристрої», коли ці функції вимкнені.</summary>
    public bool HideOffTabs { get; set; }
    /// <summary>ORBIT Widgets: вкладка «Віджети» і кожен віджет окремо.</summary>
    public bool Widgets { get; set; } = true;
    public bool WidgetSystem { get; set; } = true;
    public bool WidgetCalendar { get; set; }
    /// <summary>Курс НБУ; вимкнено, бо ходить у мережу.</summary>
    public bool WidgetRates { get; set; }
    public bool WidgetTimer { get; set; } = true;
    public bool WidgetServer { get; set; }
    /// <summary>Сервер для віджета: «адреса» або «адреса:порт» (типово порт 22).</summary>
    public string? ServerHost { get; set; }
    /// <summary>Погода: вимкнена, доки людина не ввімкне її й не вкаже місто.</summary>
    public bool WidgetWeather { get; set; }
    public string? WeatherCity { get; set; }
    /// <summary>Погода одним рядком, без годин.</summary>
    public bool WeatherCompact { get; set; }
    /// <summary>Порядок віджетів через кому (див. WidgetMath.Order).</summary>
    public string? WidgetOrder { get; set; }
    public bool WeatherMotion { get; set; } = true;
    /// <summary>Поточний таймер (переживає перезапуск) і його підпис.</summary>
    public DateTime? TimerEnd { get; set; }
    public DateTime? TimerStart { get; set; }
    /// <summary>Лінія навколо острівця, що тане разом із таймером.</summary>
    public bool TimerOutline { get; set; } = true;
    public string? TimerLabel { get; set; }
    public int TimerLastMinutes { get; set; } = 25;
    /// <summary>Монітор островка: індекс у списку моніторів; -1 — де островок зараз.</summary>
    public int IslandMonitor { get; set; } = -1;
    /// <summary>Без музики острівець стискається в тонку смужку біля краю екрана, щоб не закривати вкладки браузера.</summary>
    /// <summary>Не згортати одразу, коли картка сама зменшилась і курсор опинився за краєм.</summary>
    public bool StayOpen { get; set; } = true;
    public bool IdleNotch { get; set; } = true;
    /// <summary>Вибір гарячою клавішею «острівець ↔ смужка»; null — діє MusicStrip.</summary>
    public bool? StripByKey { get; set; }
    /// <summary>Смужка під час музики: Auto (поки видно вікно плеєра), Always, Never.</summary>
    public string MusicStrip { get; set; } = "Auto";
    /// <summary>Хвилі на смужці: Liquid, Thread, Pulse, None.</summary>
    public string StripStyle { get; set; } = "Liquid";
    /// <summary>Як картка перетікає в смужку: Flow, Drop, Funnel, Spring.</summary>
    public string FlowStyle { get; set; } = "Funnel";
    /// <summary>Рідкий край смужки обведено кольором обкладинки.</summary>
    public bool StripColorRim { get; set; }
    /// <summary>Край капсули хвилюється під музику.</summary>
    public bool LiquidIsland { get; set; }
    /// <summary>Win+V відкриває вікно буфера ORBIT замість системного.</summary>
    public bool ReplaceWinV { get; set; }
    /// <summary>Тема вікон: System (як у Windows), Dark, Light. Острівець завжди темний.</summary>
    public string Theme { get; set; } = "System";
    /// <summary>Вікно налаштувань: Tiles — плитки, List — список.</summary>
    public string SettingsLook { get; set; } = "Tiles";
    /// <summary>ORBIT AirBridge: обмін з iPhone через LocalSend. Вимкнено, доки людина сама не ввімкне (відкриває порт у LAN).</summary>
    public bool AirBridge { get; set; }
    public string? AirBridgeFolder { get; set; }
    /// <summary>ORBIT Clipboard: історія буфера. Вимкнено, доки людина сама не ввімкне.</summary>
    public bool ClipboardHistory { get; set; }
    /// <summary>Швидкий пошук (Alt+пробіл). Вимкнено, доки людина сама не ввімкне.</summary>
    public bool Search { get; set; }
    /// <summary>Шукати файли: ORBIT тримає список їхніх імен у пам'яті.</summary>
    public bool SearchFiles { get; set; } = true;
    public bool SearchWeb { get; set; } = true;
    /// <summary>Вигляд пошуку: Glass, Island, Compact, Tiles.</summary>
    public string SearchLook { get; set; } = "Glass";
    /// <summary>Кнопка «Текст зі знімка» на панелі знімка.</summary>
    public bool ShotText { get; set; } // працює лише разом із завантаженим TextPack
    /// <summary>Чим ховаємо на знімку: Blur, Pixels, Black, White. Вибирається на панелі знімка.</summary>
    public string ShotCover { get; set; } = "Blur";
    /// <summary>Знімки екрана. Вимкнено, доки людина сама не ввімкне: Print Screen часто належить іншій програмі.</summary>
    public bool Shots { get; set; }
    /// <summary>Скільки днів зберігати незакріплене; 0 — без обмеження.</summary>
    public int ClipboardDays { get; set; } = 7;
    /// <summary>Програми (ім'я процесу), з яких буфер не записується ніколи.</summary>
    public string? ClipboardExcludedApps { get; set; } = "KeePass,KeePassXC,1Password,Bitwarden,LastPass,Dashlane,Enpass,ProtonPass,Keeper,RoboForm";
    /// <summary>Id приложения-плеера (SourceAppUserModelId); null — «что играет сейчас».</summary>
    public string? PreferredPlayer { get; set; }
    // Не Ctrl+Alt: в ру/укр раскладке это AltGr, и такие сочетания у пользователя не срабатывали (проверено).
    public string HotkeyToggle { get; set; } = "Alt+Shift+M";
    public string HotkeyPlayPause { get; set; } = "";
    public string HotkeyNext { get; set; } = "";
    public string HotkeyPrev { get; set; } = "";
    public string HotkeyPasteNext { get; set; } = "Alt+Shift+V";
    // Win+V зарезервовано Windows — беремо сусіднє сочетання
    public string HotkeyClipboard { get; set; } = "Win+Alt+V";

    public string HotkeyStrip { get; set; } = "Alt+Shift+N";
    // Не Win+пробіл: у Windows це перемикання мови
    public string HotkeySearch { get; set; } = "Alt+Space";
    public string HotkeyShot { get; set; } = "PrintScreen";
    /// <summary>Сам Print Screen беремо перехопленням (KeyHook): звичайним способом його вже тримає ShareX, Lightshot чи Windows.</summary>
    [JsonIgnore] public bool ShotByHook => Shots && Hotkeys.TryParse(HotkeyShot, out var mods, out var vk) && mods == 0 && vk == Hotkeys.PrintScreen;

    public (HotkeyAction, string)[] HotkeyMap() =>
    [
        (HotkeyAction.Toggle, HotkeyToggle), (HotkeyAction.PlayPause, HotkeyPlayPause),
        (HotkeyAction.Next, HotkeyNext), (HotkeyAction.Prev, HotkeyPrev), (HotkeyAction.PasteNext, HotkeyPasteNext), (HotkeyAction.ShowClipboard, HotkeyClipboard), (HotkeyAction.Strip, HotkeyStrip), (HotkeyAction.Search, HotkeySearch), (HotkeyAction.Shot, HotkeyShot),
    ];
    /// <summary>Гарячі клавіші вимкнених функцій не займаємо — інші програми можуть ними користуватися.</summary>
    public bool HotkeyEnabled(HotkeyAction a) => a switch
    {
        HotkeyAction.ShowClipboard => ClipboardWindow,
        HotkeyAction.PasteNext => ClipboardQueue && ClipboardHistory,
        HotkeyAction.Toggle => Island,
        HotkeyAction.Strip => Island && IslandMode,
        HotkeyAction.Shot => Shots,
        HotkeyAction.Search => Search,
        _ => true,
    };
    public double WidgetOpacity { get; set; } = 1;
    public double Scale { get; set; } = 1;
    public double CornerRadius { get; set; } = 26;
    public double? Left { get; set; }
    public double? Top { get; set; }

    /// <summary>Папка с настройками и статистикой (%APPDATA%\musisland).</summary>
    public static readonly string Folder =
#if DEBUG
        Environment.GetEnvironmentVariable("MUSISLAND_DATA") ?? // окремий профіль для перевірок поруч із встановленою програмою
#endif
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "musisland");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public static Settings Current { get; } = Load();

    /// <summary>Настроек ещё не было — самый первый запуск (тогда сразу открываем окно настроек).</summary>
    public static bool IsFirstRun { get; private set; }

    static Settings Load()
    {
        MigrateOldFolder();
        IsFirstRun = !File.Exists(FilePath) && !File.Exists(SafeJson.BackupOf(FilePath));
        var s = SafeJson.Read<Settings>(FilePath) ?? new();
        s.Upgrade();
        return s;
    }

    /// <summary>До 2.2.1 «Чорний» з увімкненим відтінком обкладинки не був чорним. Тепер це окремий стиль, вигляд у людини не міняється.</summary>
    void Upgrade()
    {
        if (BlurBackground && IslandLook == "Black") IslandLook = "Tint";
        BlurBackground = false;
    }

    /// <summary>Раньше приложение называлось PcApp — переносим его настройки и статистику один раз.</summary>
    static void MigrateOldFolder()
    {
        try
        {
            var old = Path.Combine(Path.GetDirectoryName(Folder)!, "PcApp");
            if (Directory.Exists(Folder) || !Directory.Exists(old)) return;
            Directory.CreateDirectory(Folder);
            foreach (var f in Directory.GetFiles(old))
                File.Copy(f, Path.Combine(Folder, Path.GetFileName(f))); // копируем, старую папку не трогаем
        }
        catch { /* не вышло — начнём с настроек по умолчанию */ }
    }

    /// <summary>Після кожного збереження: чи вдалося записати на диск.</summary>
    public static event Action<bool>? Saved;

    public void Save()
    {
        var ok = true;
        try
        {
            SafeJson.Write(FilePath, this);
        }
        catch { ok = false; /* диск недоступен — сохраним при следующем изменении */ }
        Saved?.Invoke(ok);
    }

    /// <summary>Копія всіх налаштувань у вибраний файл.</summary>
    public void Export(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>Переносить налаштування з копії. Таймер не чіпаємо: старий спрацював би одразу.</summary>
    /// <returns>false — це не копія налаштувань, нічого не змінено.</returns>
    public bool Import(string path)
    {
        Settings? from;
        try
        {
            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(nameof(IslandMode), out _)) return false;
            from = JsonSerializer.Deserialize<Settings>(json);
            from?.Upgrade();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return false; }
        var plain = new Settings();
        foreach (var p in typeof(Settings).GetProperties())
            if (p.CanWrite && !p.GetMethod!.IsStatic && p.Name is not (nameof(TimerStart) or nameof(TimerEnd) or nameof(TimerLabel)))
                p.SetValue(this, p.GetValue(from) ?? p.GetValue(plain));
        return true;
    }
}

/// <summary>
/// Надёжное хранение JSON. Раньше при неудачном чтении (файл на миг занят, обрезан) молча брались
/// значения по умолчанию, и первое же сохранение затирало ими настройки пользователя.
/// Теперь: запись атомарная (через временный файл) с резервной копией прошлой версии,
/// чтение — с повторами и откатом на копию, а испорченный файл откладывается, а не затирается.
/// </summary>
public static class SafeJson
{
    public static string BackupOf(string path) => Path.ChangeExtension(path, ".bak.json");

    /// <returns>Прочитанный объект или null, если файла нет или он не читается вовсе.</returns>
    public static T? Read<T>(string path) where T : class
    {
        foreach (var file in new[] { path, BackupOf(path) })
        {
            if (!File.Exists(file)) continue;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try { return JsonSerializer.Deserialize<T>(File.ReadAllText(file)); }
                catch (IOException) { Thread.Sleep(100); } // файл на миг занят (например, во время обновления)
                catch (JsonException) { break; }           // испорчен — пробуем резервную копию
            }
        }
        // Не читается ни файл, ни копия: откладываем его в сторону, чтобы новые значения его не затёрли.
        if (File.Exists(path))
            try { File.Copy(path, path + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true); } catch { }
        return null;
    }

    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value));
        // Replace атомарно подменяет файл и кладёт прошлую версию в резервную копию.
        if (File.Exists(path)) File.Replace(tmp, path, BackupOf(path));
        else File.Move(tmp, path);
    }
}

/// <summary>Автозапуск через HKCU\...\Run — без прав администратора.</summary>
public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "musisland";
    const string OldName = "PcApp"; // прежнее имя приложения

    /// <summary>Если автозапуск был включён под старым именем — переносим на новое (с новым путём к exe).</summary>
    public static void MigrateOldName()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (k.GetValue(OldName) == null) return;
            k.DeleteValue(OldName, false);
            k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        }
        catch { /* реестр недоступен — пользователь включит заново в настройках */ }
    }

    public static bool Enabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) != null;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(Name, false);
        }
    }
}
