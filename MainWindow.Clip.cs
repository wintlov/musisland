using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Musisland;

/// <summary>
/// ORBIT Clipboard: історія буфера обміну у вкладці «Буфер». Вимкнено за замовчуванням.
/// Не записує те, що програми позначили як приватне (менеджери паролів), і програми зі списку винятків.
/// </summary>
public partial class MainWindow
{
    ClipStore _clips = null!;
    readonly DispatcherTimer _clipReadTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly DispatcherTimer _clipPruneTimer = new() { Interval = TimeSpan.FromMinutes(30) };
    bool _clipListening, _clipPaused, _typing;
    uint _ownClipSeq;           // номер зміни буфера, яку зробили ми самі (її не записуємо)
    IntPtr _prevForeground;     // куди повернути фокус після пошуку
    string? _clipStatus;
    int _clipSel = -1;          // вибраний стрілками запис (-1 — немає)
    readonly Dictionary<string, BitmapSource?> _clipThumbs = [];

    const int WM_CLIPBOARDUPDATE = 0x031D;
    [DllImport("user32.dll", SetLastError = true)] static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    static TimeSpan ClipKeep => Settings.Current.ClipboardDays > 0 ? TimeSpan.FromDays(Settings.Current.ClipboardDays) : TimeSpan.Zero;

    ListMotion _clipMotion = null!;
    ClipMarks _clipMarks = null!;
    internal bool ClipMoves => Settings.Current.ClipMotion && Rich;
    bool ClipOpen => _shown && (_expanded || !_island) && ClipPanel.Visibility == Visibility.Visible;

    void InitClip()
    {
        _clipMotion = new ListMotion(ClipItems, ClipScroll, FlyLayer, () => ClipMoves && ClipOpen);
        _clipMarks = new ClipMarks(ShowClipMarks);
        _clips = ClipStore.Load(Settings.Folder);
#if DEBUG
        // Знімки дизайну: MUSISLAND_CLIP_DEMO=1 — окрема тестова історія замість справжньої (щоб не показувати особисте),
        // і через 4 с відкрити вікно буфера.
        if (Environment.GetEnvironmentVariable("MUSISLAND_CLIP_DEMO") != null)
        {
            _clips = new ClipStore(Path.Combine(Path.GetTempPath(), "orbit-clip-demo"));
            _clips.Add(new ClipItem { Kind = ClipKind.Text, Text = "Зустріч з науковим керівником — четвер, 14:00, ауд. 312", When = DateTime.Now.AddDays(-2), Source = "Telegram" });
            _clips.Add(new ClipItem { Kind = ClipKind.Files, Files = [@"C:\Users\Public\Documents\Курсова — розділ 2.docx"], When = DateTime.Now.AddHours(-26), Source = "explorer" });
            _clips.Add(new ClipItem { Kind = ClipKind.Link, Text = "https://github.com/localsend/protocol", When = DateTime.Now.AddMinutes(-40), Source = "chrome" });
            _clips.Add(new ClipItem { Kind = ClipKind.Text, Text = "dotnet build musisland.csproj -c Release", When = DateTime.Now.AddMinutes(-12), Source = "WindowsTerminal" });
            _clips.Add(new ClipItem { Kind = ClipKind.Text, Text = "Привіт! Скинь, будь ласка, фото з пари 🙂", When = DateTime.Now.AddMinutes(-2), Source = "Telegram" });
            var shot = new byte[640 * 360 * 4]; // знімок, як його кладе ShareX: кольори є, прозорість усюди 0
            for (var i = 0; i < shot.Length; i += 4) (shot[i], shot[i + 1], shot[i + 2]) = ((byte)(i / 2560 * 255 / 360), 120, (byte)(i / 4 % 640 * 255 / 640));
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(640, 360, 96, 96, PixelFormats.Bgra32, null, shot, 2560)));
            using (var ms = new MemoryStream()) { png.Save(ms); _clips.Add(new ClipItem { Kind = ClipKind.Image, Blob = _clips.WriteBlob(ms.ToArray()), Width = 640, Height = 360, Source = "ShareX" }); }
            var pin = _clips.Add(new ClipItem { Kind = ClipKind.Text, Text = "student@example.com", When = DateTime.Now.AddDays(-5) });
            pin.Pinned = true;
            _clips.Add(new ClipItem { Kind = ClipKind.Text, Text = string.Concat(Enumerable.Repeat("Дуже довгий текст ", 5000)), When = DateTime.Now.AddMinutes(-3) });
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            if (Environment.GetEnvironmentVariable("MUSISLAND_SELFTEST") != null) Settings.Current.ClipboardHistory = true;
            else if (Environment.GetEnvironmentVariable("MUSISLAND_FX_DEMO") == null) t.Tick += (_, _) => { t.Stop(); Settings.Current.ClipboardHistory = true; ShowClipboardWindow(); _clipWindow?.Command(HookKey.Down); };
            t.Start();
        }
#endif
        _clips.Prune(ClipKeep, DateTime.Now);
        WarmClipThumbs();
        InitRest();
        ApplySearchSetting();
        _clips.Changed += () => { if (Settings.Current.ClipboardHistory) _clips.Save(); RefreshClips(); };
        TabClip.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowTab(IslandTab.Clip); };
        HwndSource.FromHwnd(Handle).AddHook(ClipboardHook);
        _clipReadTimer.Tick += (_, _) => { _clipReadTimer.Stop(); ReadClipboard(); };
        _clipPruneTimer.Tick += (_, _) => _clips.Prune(ClipKeep, DateTime.Now);
        _clipPruneTimer.Start();
        // Поле пошуку: вікно островка не забирає фокус — дозволяємо це лише на час набору
        ClipSearch.PreviewMouseLeftButtonDown += (_, _) => BeginTyping(ClipSearch);
        ClipSearch.TextChanged += (_, _) => { _clipSel = 0; ClipSearchHint.Visibility = ClipSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; RefreshClips(); };
        ClipSearch.PreviewKeyDown += (_, e) =>
        {
            var list = _clips.Search(ClipSearch.Text).Take(60).ToList();
            switch (e.Key)
            {
                case Key.Escape:
                    e.Handled = true;
                    if (_clipMarks.Items.Count > 0) { _clipMarks.Clear(); break; }
                    ClipSearch.Text = "";
                    EndTyping();
                    if (_island) SetExpanded(false); // як Win+V: Esc ховає список одразу
                    break;
                case Key.Down or Key.Up when list.Count > 0:
                    e.Handled = true;
                    _clipSel = Math.Clamp(_clipSel + (e.Key == Key.Down ? 1 : -1), 0, list.Count - 1);
                    RefreshClips();
                    break;
                case Key.Enter when _clipMarks.Items.Count > 0:
                    e.Handled = true;
                    PasteMarked();
                    break;
                case Key.Enter when list.Count > 0:
                    e.Handled = true;
                    PasteClip(list[Math.Clamp(_clipSel, 0, list.Count - 1)], paste: true);
                    break;
            }
        };
        Deactivated += (_, _) => EndTyping(restoreFocus: false);
        ClipItems.PreviewMouseWheel += (_, e) => { ClipScroll.ScrollToVerticalOffset(ClipScroll.VerticalOffset - e.Delta / 3.0); e.Handled = true; };
        ApplyClipSetting();
    }

    /// <summary>Налаштування змінилися: почати або припинити запис історії.</summary>
    void ApplyClipSetting()
    {
        var on = Settings.Current.ClipboardHistory;
        if (on && !_clipListening) _clipListening = AddClipboardFormatListener(Handle);
        else if (!on && _clipListening) { RemoveClipboardFormatListener(Handle); _clipListening = false; }
        _clips.Prune(ClipKeep, DateTime.Now);
        RefreshClips();
        ClipWindowChanged(); // Win+V могли ввімкнути чи вимкнути
    }

    IntPtr ClipboardHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Буфер часто змінюється кілька разів поспіль — читаємо один раз після паузи
        if (msg == WM_CLIPBOARDUPDATE) { _clipReadTimer.Stop(); _clipReadTimer.Start(); }
        return IntPtr.Zero;
    }

    // ---------- запис ----------

    void ReadClipboard()
    {
        if (!Settings.Current.ClipboardHistory || _clipPaused || GetClipboardSequenceNumber() == _ownClipSeq) return;
        var source = ClipboardOwnerName();
        if (source != null && ExcludedApps().Contains(source)) return;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (Clipboard.GetDataObject() is not { } data || IsPrivate(data)) return;
                var item = CaptureItem(data);
                if (item == null) return;
                item.Source = source;
                _clips.Add(item);
                return;
            }
            catch (COMException) { Thread.Sleep(60); } // буфер на мить зайнятий іншою програмою
            catch (ExternalException) { Thread.Sleep(60); }
        }
    }

    static HashSet<string> ExcludedApps() =>
        new((Settings.Current.ClipboardExcludedApps ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);

    static string? ClipboardOwnerName()
    {
        var owner = GetClipboardOwner();
        if (owner == IntPtr.Zero) return null;
        GetWindowThreadProcessId(owner, out var pid);
        try { return Process.GetProcessById((int)pid).ProcessName; }
        catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// Програми позначають приватне цими форматами (так роблять KeePass, 1Password, Bitwarden, браузери для паролів).
    /// Їх поважають і історія Windows (Win+V), і ми.
    /// </summary>
    static bool IsPrivate(IDataObject data)
    {
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return true;
        const string f = "CanIncludeInClipboardHistory"; // 0 — «не зберігати в історії»
        if (data.GetDataPresent(f) && data.GetData(f) is MemoryStream ms && ms.Length >= 4)
        {
            var b = new byte[4];
            ms.Position = 0;
            ms.ReadExactly(b);
            if (BitConverter.ToInt32(b) == 0) return true;
        }
        return false;
    }

    ClipItem? CaptureItem(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            return new ClipItem { Kind = ClipKind.Files, Files = [.. files] };
        // Текст раніше картинки: Word і Excel кладуть до тексту ще й знімок, а людині потрібен текст
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
        {
            var t = text.Trim();
            var link = !t.Contains(' ') && !t.Contains('\n') && Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";
            return new ClipItem { Kind = link ? ClipKind.Link : ClipKind.Text, Text = text };
        }
        if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bmp)
        {
            if ((long)bmp.PixelWidth * bmp.PixelHeight > 40_000_000) return null; // shortcut: гігантські знімки не зберігаємо
            var png = ClipStore.Encode(ClipStore.Visible(bmp));
            if (png.Length > 30 << 20) return null;
            return new ClipItem { Kind = ClipKind.Image, Blob = _clips.WriteBlob(png), Hash = Convert.ToHexString(SHA256.HashData(png)),
                Width = bmp.PixelWidth, Height = bmp.PixelHeight };
        }
        return null;
    }

    // ---------- вставлення ----------

    /// <summary>Покласти запис у буфер і (якщо paste) вставити в програму, де стоїть курсор.</summary>
    async void PasteClip(ClipItem item, bool paste)
    {
        if (!PutOnClipboard(item)) return;
        _clips.Touch(item);
        EndTyping();
        if (!paste) { ClipSay("Скопійовано"); return; }
        await SendPasteAsync();
        ClipSay("Вставлено");
    }

    /// <summary>Позначені у вкладці записи — разом туди, де курсор.</summary>
    void PasteMarked()
    {
        var items = _clipMarks.Items.ToList();
        _clipMarks.Clear();
        EndTyping();
        PasteMany(items, paste: true);
    }

    /// <summary>Кілька записів за раз. Тексти йдуть одним вставленням, картинки — кожна своїм: буфер тримає лише одну.</summary>
    internal async void PasteMany(List<ClipItem> items, bool paste)
    {
        var target = IntPtr.Zero;
        foreach (var step in ClipStore.Merge(items))
        {
            // shortcut: програма не каже, коли забрала вміст буфера, тож чекаємо сталий час; якщо якась не встигає — збільшити
            if (target != IntPtr.Zero) await Task.Delay(500);
            if (target != IntPtr.Zero && GetForegroundWindow() != target) { ClipSay("Зупинено: відкрилось інше вікно"); return; }
            if (!PutOnClipboard(step)) continue; // файлів уже немає — решту все одно вставляємо
            if (!paste) return;
            await SendPasteAsync();
            target = GetForegroundWindow();
        }
        if (target != IntPtr.Zero) ClipSay($"Вставлено: {items.Count}");
    }

    /// <summary>Ctrl+V у програму на передньому плані (після того, як людина відпустить Alt/Shift/Win гарячої клавіші).</summary>
    static async Task SendPasteAsync()
    {
        static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        for (var i = 0; i < 40 && (Held(0x12) || Held(0x10) || Held(0x5B) || Held(0x5C)); i++) await Task.Delay(25); // Alt, Shift, Win
        await Task.Delay(40);
        const byte VK_CONTROL = 0x11, VK_V = 0x56;
        const uint KEYUP = 2;
        keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
        keybd_event(VK_V, 0, 0, UIntPtr.Zero);
        keybd_event(VK_V, 0, KEYUP, UIntPtr.Zero);
        keybd_event(VK_CONTROL, 0, KEYUP, UIntPtr.Zero);
    }

    // ---------- для окремого вікна буфера (ClipboardWindow) ----------

    ClipboardWindow? _clipWindow;
    KeyHook? _keyHook;

    /// <summary>Вікно буфера з'явилось чи сховалось — оновити, які клавіші перехоплюємо.</summary>
    internal void ClipWindowChanged()
    {
        var s = Settings.Current;
        var nav = _clipWindow is { IsVisible: true };
        if (_keyHook == null && !nav && !s.ReplaceWinV && !s.ShotByHook) return;
        _keyHook ??= new KeyHook(key => Dispatcher.BeginInvoke(() =>
        {
            if (key == HookKey.OpenClipboard) ShowClipboardWindow();
            else if (key == HookKey.Shot) Native.Tap(Hotkeys.ShotKey);
            else _clipWindow?.Command(key);
        }));
        _keyHook.Set(winV: s.ReplaceWinV && s.ClipboardWindow, nav, marks: s.ClipMulti, shot: s.ShotByHook && !_holdKeys);
    }

    bool _holdKeys; // у налаштуваннях вводять нове сполучення
    internal void HoldKeys(bool hold) { _holdKeys = hold; ClipWindowChanged(); }
    internal ClipStore Clips => _clips;
    internal BitmapSource? ClipThumbFor(ClipItem item) => ClipThumb(item);
    internal void EnableClipHistoryFromWindow() => EnableClipHistory();

    /// <summary>Вставити з вікна буфера: фокус і так лишився у програмі, тож просто тиснемо Ctrl+V.</summary>
    internal async void PasteFromWindow(ClipItem item, bool paste)
    {
        if (!PutOnClipboard(item)) return;
        _clips.Touch(item);
        if (paste) await SendPasteAsync();
    }

    /// <summary>Гаряча клавіша: окреме вікно буфера біля текстового курсора.</summary>
    public void ShowClipboardWindow()
    {
        if (!Settings.Current.ClipboardWindow) return;
        if (_clipWindow is { IsVisible: false } old && old.Light != Theme.IsLight) { old.Close(); _clipWindow = null; } // тема змінилась
        _clipWindow ??= new ClipboardWindow(this);
        if (_clipWindow.IsVisible) { _clipWindow.Hide(); return; } // повторне натискання — сховати
        Native.MaskModifiers(); // Alt із гарячої клавіші сам по собі відкрив би меню браузера й закрив його спливне вікно
        _clipWindow.ShowNearCaret(GetForegroundWindow());
    }

    bool PutOnClipboard(ClipItem item)
    {
        try
        {
            switch (item.Kind)
            {
                case ClipKind.Files:
                    var existing = new StringCollection();
                    foreach (var f in item.Files ?? []) if (File.Exists(f) || Directory.Exists(f)) existing.Add(f);
                    if (existing.Count == 0) { ClipSay("Файлів уже немає на диску"); return false; }
                    Clipboard.SetFileDropList(existing);
                    break;
                case ClipKind.Image:
                    if (_clips.ReadBlob(item.Blob) is not { } png) { ClipSay("Зображення не читається"); return false; }
                    var dec = new PngBitmapDecoder(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    Clipboard.SetImage(dec.Frames[0]);
                    break;
                default:
                    Clipboard.SetText(item.Text ?? "");
                    break;
            }
            _ownClipSeq = GetClipboardSequenceNumber();
            return true;
        }
        catch (COMException) { ClipSay("Буфер зайнятий, спробуйте ще"); return false; }
    }

    /// <summary>Гаряча клавіша «вставити наступний з черги».</summary>
    public void PasteNext()
    {
        if (_clips.NextQueued() is not { } next) { ClipSay("Черга порожня — додайте записи кнопкою «+»"); return; }
        next.Queued = false;
        PasteClip(next, paste: true);
    }

    /// <summary>Гаряча клавіша: островок одразу на «Буфері» з активним пошуком — як Win+V, лише клавіатурою.</summary>
    public void ShowClipboardByHotkey()
    {
        if (_typing && _tab == IslandTab.Clip) { ClipSearch.Text = ""; EndTyping(); if (_island) SetExpanded(false); return; } // повторне натискання — сховати
        if (_inGame) _gameSummoned = true; else _userHidden = false;
        SetVisible(true);
        _tab = IslandTab.Clip;
        _clipSel = 0;
        _collapseTimer.Stop();
        _peekTimer.Stop();
        SetExpanded(true);
        RefreshShelf();
        if (!Settings.Current.ClipboardHistory) return; // покажемо запрошення увімкнути
        ClipSearch.Text = "";
        BeginTyping();
        RefreshClips();
    }

    /// <summary>Набір у полі островка (пошук у буфері, підпис нагадування): вікну тимчасово дозволено фокус.</summary>
    void BeginTyping(TextBox? box = null)
    {
        if (_typing) { (box ?? ClipSearch).Focus(); return; }
        _typing = true; // поки набираємо — не згортаємо
        _prevForeground = GetForegroundWindow();
        Native.SetNoActivate(Handle, false);
        Activate();
        (box ?? ClipSearch).Focus();
    }

    void EndTyping(bool restoreFocus = true)
    {
        if (!_typing) return;
        _typing = false;
        _clipSel = -1;
        Keyboard.ClearFocus();
        Native.SetNoActivate(Handle, true);
        if (restoreFocus && _prevForeground != IntPtr.Zero) SetForegroundWindow(_prevForeground); // назад у програму, куди вставляємо
        _prevForeground = IntPtr.Zero;
        if (_island && !CursorOverCard()) _collapseTimer.Start();
    }

    void ClipSay(string text)
    {
        _clipStatus = text;
        RefreshClipStatus();
        _shelfStatusTimer.Stop();
        _shelfStatusTimer.Start();
    }

    // ---------- вкладка «Буфер» ----------

    void RefreshClipStatus()
    {
        var queued = _clips.Items.Count(i => i.Queued);
        ClipStatus.Text = _clipStatus
            ?? (_clipMarks.Items.Count > 0 ? "Клік додає або прибирає · Shift+клік — усі до цього" : null)
            ?? (_clipPaused ? "Запис на паузі"
            : queued > 0 && Settings.Current.ClipboardQueue ? $"У черзі {queued} · {Settings.Current.HotkeyPasteNext} вставляє наступний"
            : $"{_clips.Items.Count} записів · клік — вставити");
    }

    void ShowClipMarks()
    {
        var on = _clipMarks.Items.Count > 0;
        ClipMarkBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ClipMarkBar.Content = on ? _clipMarks.Bar(Brushes.White, Track, PasteMarked) : null;
        ClipSearchPart.Opacity = ClipPauseBtn.Opacity = ClipClearBtn.Opacity = on ? 0 : 1; // не ховаємо: поле пошуку втратило б фокус
        ClipSearchPart.IsHitTestVisible = ClipPauseBtn.IsHitTestVisible = ClipClearBtn.IsHitTestVisible = !on;
        ClipSearch.IsReadOnly = on;
        RefreshClipStatus();
    }

    void RefreshClips()
    {
        var on = Settings.Current.ClipboardHistory;
        ClipOff.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        ClipOn.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on)
        {
            if (ClipOff.Children.Count > 0) return;
            // Запрошення: що це і чим захищено
            ClipOff.Children.Add(Avatar("\uE77F", 44));
            ClipOff.Children.Add(new TextBlock { Text = "Історія буфера обміну", Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 2) });
            ClipOff.Children.Add(new TextBlock
            {
                Text = "Текст, посилання, картинки й файли. Зберігається зашифрованим лише на цьому ПК. Паролі з менеджерів паролів не записуються.",
                Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 280, Margin = new Thickness(0, 0, 0, 10),
            });
            var btn = PillButton("Увімкнути", accent: true, EnableClipHistory);
            btn.HorizontalAlignment = HorizontalAlignment.Center;
            ClipOff.Children.Add(btn);
            return;
        }
        ClipPauseBtn.Content = _clipPaused ? "\uE768" : "\uE769";
        ClipPauseBtn.ToolTip = _clipPaused ? "Продовжити запис" : "Пауза запису";
        _clipMotion.Shoot();
        ClipItems.Children.Clear();
        _clipMarks.Rebuild(_clips.Items);
        var list = _clips.Search(ClipSearch.Text).Take(60).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var row = ClipRow(list[i], selected: i == _clipSel && _typing, list);
            ClipItems.Children.Add(row);
            if (i == _clipSel && _typing) row.Loaded += (_, _) => row.BringIntoView();
        }
        if (list.Count == 0)
            ClipItems.Children.Add(new TextBlock
            {
                Text = _clips.Items.Count == 0 ? "Скопіюйте щось — і воно з'явиться тут" : "Нічого не знайдено",
                Foreground = Muted, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 14),
            });
        ShowClipMarks();
        _clipMotion.Play();
    }

    FrameworkElement ClipRow(ClipItem item, bool selected, List<ClipItem> shown)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement icon;
        if (item.Kind == ClipKind.Image)
        {
            var b = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(7), Background = Frozen("#2C2C2E") };
            if (ClipThumb(item) is { } src) b.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
            icon = b;
        }
        else
            icon = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(7), Background = Frozen("#2C2C2E"),
                Child = Glyph(item.Kind switch { ClipKind.Link => "\uE71B", ClipKind.Files => "\uE8B7", _ => "\uE8C8" }, 14, Dim),
            };
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(icon);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = item.Preview, Foreground = item.Kind == ClipKind.Link ? Frozen("#64D2FF") : Brushes.White, FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 34, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = Ago(item.When) + (item.Source != null ? $" · {item.Source}" : "") + (item.Queued ? " · у черзі" : "") + (item.Pinned ? " · закріплено" : ""),
            Foreground = Muted, FontSize = 10.5, Margin = new Thickness(0, 1, 0, 0) });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Margin = new Thickness(6, 0, 0, 0) };
        if (Settings.Current.ClipboardQueue)
            actions.Children.Add(MiniButton(item.Queued ? "\uE738" : "\uE710", item.Queued ? "Прибрати з черги" : "До черги (вставляти по черзі гарячою клавішею)", () => _clips.ToggleQueue(item)));
        actions.Children.Add(MiniButton(item.Pinned ? "\uE77A" : "\uE718", item.Pinned ? "Відкріпити" : "Закріпити (не зникне після очищення)", () => _clips.TogglePin(item)));
        actions.Children.Add(MiniButton("\uE711", "Видалити з історії", () => _clips.Remove(item)));
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        var row = new Border { Child = grid, CornerRadius = new CornerRadius(10), Padding = new Thickness(6, 5, 6, 5), Margin = new Thickness(0, 0, 0, 2),
            Background = selected ? TileHover : Brushes.Transparent, Cursor = Cursors.Hand,
            ToolTip = "Клік або Enter — вставити туди, де курсор · Ctrl+клік — вибрати кілька · правий клік — інші дії" };
        row.Tag = item;
        _clipMotion.Press(row);
        _clipMarks.Attach(grid, row, item);
        row.MouseEnter += (_, _) => { row.Background = TileHover; actions.Visibility = Visibility.Visible; };
        row.MouseLeave += (_, _) => { row.Background = selected ? TileHover : Brushes.Transparent; actions.Visibility = Visibility.Collapsed; };
        row.MouseLeftButtonDown += (_, e) => e.Handled = true;
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!_clipMarks.Click(item, shown)) PasteClip(item, paste: true); };
        row.ContextMenu = ClipMenu(item);
        return row;
    }

    ContextMenu ClipMenu(ClipItem item)
    {
        var menu = new ContextMenu();
        void Add(string header, string icon, Action action)
        {
            var mi = new MenuItem { Header = header, Tag = icon };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        Add("Вставити", "\uE77F", () => PasteClip(item, paste: true));
        Add("Лише скопіювати", "\uE8C8", () => PasteClip(item, paste: false));
        if (item.Kind == ClipKind.Link) Add("Відкрити посилання", "\uE774", () => OpenLink(item.Text!));
        if (item.Kind == ClipKind.Files && item.Files is { Count: > 0 } files)
        {
            Add("Показати в папці", "\uE838", () => { if (File.Exists(files[0]) || Directory.Exists(files[0])) Process.Start("explorer.exe", $"/select,\"{files[0]}\""); else ClipSay("Файлів уже немає"); });
            if (Settings.Current.ShelfOn) Add("На полицю", "\uE7B8", () => { _shelf.Add(files); ClipSay("Додано на полицю"); });
        }
        // Надсилання — лише на довірені пристрої і лише цією явною дією
        if (BridgeOn)
            foreach (var p in _bridge.Peers.Where(p => _bridgeStore.IsTrusted(p.Fingerprint)).Take(3))
                Add($"Надіслати на {p.Info.Alias}", p.IsPhone ? "\uE8EA" : "\uE7F8", () => SendClip(item, p));
        if (Settings.Current.ClipboardQueue) Add(item.Queued ? "Прибрати з черги" : "До черги", "\uE710", () => _clips.ToggleQueue(item));
        Add(item.Pinned ? "Відкріпити" : "Закріпити", "\uE718", () => _clips.TogglePin(item));
        menu.Items.Add(new Separator());
        Add("Видалити з історії", "\uE711", () => _clips.Remove(item));
        TrackMenu(menu);
        return menu;
    }

    void OpenLink(string url)
    {
        if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
    }

    /// <summary>Текст і картинка надсилаються тимчасовим файлом, який видаляється після передачі.</summary>
    async void SendClip(ClipItem item, Peer peer)
    {
        string[] paths;
        string? temp = null;
        if (item.Kind == ClipKind.Files) paths = [.. (item.Files ?? []).Where(f => File.Exists(f) || Directory.Exists(f))];
        else
        {
            var dir = Directory.CreateTempSubdirectory("orbit-clip").FullName;
            temp = dir;
            var file = item.Kind == ClipKind.Image ? Path.Combine(dir, "Зображення.png") : Path.Combine(dir, item.Kind == ClipKind.Link ? "Посилання.txt" : "Текст.txt");
            if (item.Kind == ClipKind.Image) File.WriteAllBytes(file, _clips.ReadBlob(item.Blob) ?? []);
            else File.WriteAllText(file, item.Text ?? "");
            paths = [file];
        }
        _tab = IslandTab.Devices;
        RefreshShelf();
        try { await _bridge.SendAsync(peer, paths); }
        finally { if (temp != null) try { Directory.Delete(temp, true); } catch (IOException) { } }
    }

    BitmapSource? ClipThumb(ClipItem item)
    {
        if (item.Blob == null) return null;
        return _clipThumbs.TryGetValue(item.Blob, out var cached) ? cached : _clipThumbs[item.Blob] = Thumb(item.Blob);
    }

    BitmapSource? Thumb(string blob)
    {
        if (_clips.ReadThumb(blob) is { } ready && Decoded(ready, 0, 0) is { } small) return small;
        if (Picture(blob, width: 64) is not { } made) return null;
        using var ms = new MemoryStream();
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(made) } }.Save(ms);
        _clips.WriteThumb(blob, ms.ToArray());
        return made;
    }

    /// <summary>Зменшена картинка запису. Можна кликати не з потоку вікна.</summary>
    BitmapSource? Picture(string? blob, int width = 0, int height = 0)
        => _clips.ReadBlob(blob) is { } png ? Decoded(png, width, height) : null;

    static BitmapSource? Decoded(byte[] png, int width, int height)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.StreamSource = new MemoryStream(png);
            (bi.DecodePixelWidth, bi.DecodePixelHeight) = (width, height);
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            // BitmapImage до кінця тримає весь StreamSource: мініатюра в кілька кілобайтів берегла б у пам'яті цілий знімок
            var small = new WriteableBitmap(bi);
            small.Freeze();
            return small;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or COMException) { return null; }
    }

    internal Task<BitmapSource?> ClipPicture(ClipItem item) => Task.Run(() => Picture(item.Blob, height: 180));

    /// <summary>Мініатюри готуємо у фоні після запуску, щоб перше відкриття буфера не чекало на читання всіх знімків.</summary>
    async void WarmClipThumbs()
    {
        if (!Settings.Current.ClipboardHistory) { _clipsWarm = true; return; }
        await Task.Delay(3000);
        foreach (var blob in _clips.Items.Select(i => i.Blob).OfType<string>().ToList())
            if (!_clipThumbs.ContainsKey(blob) && await Task.Run(() => Thumb(blob)) is { } thumb) _clipThumbs.TryAdd(blob, thumb);
        _clipsWarm = true;
        _ = Task.Run(Updater.Tidy);
    }
    bool _clipsWarm;

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 1 ? "щойно" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} хв тому" : d.TotalDays < 1 ? $"{(int)d.TotalHours} год тому" : t.ToString("dd.MM HH:mm");
    }

    void ClipPause_Click(object sender, RoutedEventArgs e) { _clipPaused = !_clipPaused; RefreshClips(); }

    void ClipClear_Click(object sender, RoutedEventArgs e)
    {
        var n = _clips.Clear();
        ClipSay(n > 0 ? $"Видалено {n} · закріплені лишились" : "Закріплені лишаються");
    }

    void EnableClipHistory()
    {
        Settings.Current.ClipboardHistory = true;
        Settings.Current.Save();
        ApplyClipSetting();
    }

    /// <summary>З налаштувань: видалити всю історію, разом із закріпленим.</summary>
    public int ClearAllClips()
    {
        var n = _clips.Clear(all: true);
        _clips.DeleteFile();
        _clipThumbs.Clear();
        return n;
    }
}
