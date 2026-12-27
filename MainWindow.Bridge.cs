using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace Musisland;

public enum IslandTab { Media, Shelf, Clip, Devices, Widgets }

/// <summary>ORBIT AirBridge в островку: вкладка «Пристрої», запит на прийом, прогрес у капсулі, історія.</summary>
public partial class MainWindow
{
    readonly AirBridge _bridge = new();
    readonly BridgeStore _bridgeStore = BridgeStore.Load();
    (IncomingRequest Req, TaskCompletionSource<bool> Answer)? _incoming;
    bool _trustNext, _bridgeStarting;
    string? _bridgeError;
    Transfer? _shownTransfer;
    readonly HashSet<Transfer> _logged = [];
    Border? _progressFill;
    TextBlock? _progressText;
    static readonly Brush Row = Frozen("#0FFFFFFF"), Track = Frozen("#26FFFFFF"), Muted = Frozen("#8CFFFFFF"), Danger = Frozen("#FF453A");

    static string DefaultSaveDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ORBIT");
    static string SaveDir => Settings.Current.AirBridgeFolder is { Length: > 0 } d ? d : DefaultSaveDir;
    bool BridgeOn => _bridge.Running;

    void InitBridge()
    {
        TabDevices.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowTab(IslandTab.Devices); };
        _bridge.Ask = AskUserAsync;
        _bridge.PeersChanged += () => Dispatcher.BeginInvoke(() => { RefreshDevices(); if (_dragOver || _magnet) RefreshShelf(); });
        _bridge.TransferChanged += t => Dispatcher.BeginInvoke(() => OnTransfer(t));
        if (Settings.Current.AirBridgeOn) _ = StartBridgeAsync();
        else RefreshDevices();
    }

    /// <summary>Налаштування змінилися: увімкнути або вимкнути AirBridge.</summary>
    void ApplyBridgeSetting()
    {
        _bridge.SaveDir = SaveDir; // папку могли змінити в налаштуваннях
        if (Settings.Current.AirBridgeOn && !BridgeOn && !_bridgeStarting) _ = StartBridgeAsync();
        else if (!Settings.Current.AirBridgeOn && BridgeOn) _ = StopBridgeAsync();
    }

    async Task StartBridgeAsync()
    {
        _bridgeStarting = true;
        _bridgeError = null;
        RefreshDevices();
        try
        {
            _bridge.SaveDir = SaveDir;
            await _bridge.StartAsync();
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            // Найчастіше — порт 53317 уже зайнятий (наприклад, LocalSend на цьому ПК)
            _bridgeError = "Порт 53317 зайнятий. Закрийте LocalSend на цьому ПК і спробуйте ще.";
            try { await _bridge.StopAsync(); } catch (Exception) { }
        }
        _bridgeStarting = false;
        RefreshDevices();
        RefreshShelf();
    }

    async Task StopBridgeAsync()
    {
        await _bridge.StopAsync();
        RefreshDevices();
        RefreshShelf();
    }

    void SetBridgeEnabled(bool on)
    {
        Settings.Current.AirBridge = on;
        Settings.Current.Save();
        ApplyBridgeSetting();
        SetVisible(WantVisible);
    }

    void ShowTab(IslandTab tab)
    {
        if (_tab == tab) return;
        CaptureTab();
        _tab = tab;
        _openStack = null;
        RefreshShelf();
    }

    // ---------- прийом: питаємо людину (довіреним пристроям — без питань) ----------

    async Task<bool> AskUserAsync(IncomingRequest req, CancellationToken ct)
    {
        if (_bridgeStore.IsTrusted(req.CertFingerprint)) return true;
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.InvokeAsync(() =>
        {
            _incoming = (req, answer);
            _trustNext = false;
            _tab = IslandTab.Devices;
            _collapseTimer.Stop();
            _peekTimer.Stop();
            SetVisible(WantVisible);
            SetExpanded(true);
            RefreshShelf();
        });
        bool ok;
        using (ct.Register(() => answer.TrySetResult(false))) ok = await answer.Task;
        await Dispatcher.InvokeAsync(() =>
        {
            if (ok && _trustNext && req.CertFingerprint != null) { _bridgeStore.Trust(req.CertFingerprint, req.Alias); _bridgeStore.Save(); }
            _incoming = null;
            RefreshDevices();
            if (_island && !CursorOverCard()) _collapseTimer.Start();
        });
        return ok;
    }

    // ---------- передачі ----------

    async void SendTo(Peer peer, string[] paths)
    {
        if (paths.Length == 0) { ShelfSay("Немає файлів для надсилання"); return; }
        CaptureTab();
        _tab = IslandTab.Devices;
        RefreshShelf();
        await _bridge.SendAsync(peer, paths);
    }

    void OnTransfer(Transfer t)
    {
        _shownTransfer = t;
        UpdateRing(t);
        var active = t.State is TransferState.Asking or TransferState.Running;
        var glow = Settings.Current.TransferGlow;
        if (glow && active) ShowTransferGlow(t);
        else if (glow) ShowTransferDone(t);
        if (!_expanded || !active) ApplyLayout(); // капсула: відсотки, смужка ↔ капсула
        if (t.State == TransferState.Done && (!_logged.Contains(t) || _previewRunning)) PopIsland();
        if (active && _progressFill != null && _progressText != null && ReferenceEquals(_progressFill.Tag, t))
        {
            // Лише прогрес — без перебудови панелі
            _progressFill.Width = Math.Max(4, ProgressWidth * t.Fraction);
            _progressText.Text = ProgressLine(t);
            return;
        }
        if (!active && _logged.Add(t))
        {
            _bridgeStore.Add(new BridgeStore.HistoryEntry(DateTime.Now, t.Incoming, t.Peer, t.Files, t.Total, t.State.ToString(),
                t.Saved.Count > 0 ? System.IO.Path.GetFileName(t.Saved[0]) : null));
            _bridgeStore.Save();
            if (t is { Incoming: true, State: TransferState.Done, Saved.Count: > 0 } && Settings.Current.BridgeToShelf && Settings.Current.ShelfOn)
            {
                _shelf.Add(t.Saved); // отримані файли — одразу на полицю (посилання на збережені копії)
                ShelfSay($"Отримано від {t.Peer}: {t.Saved.Count}");
            }
            // Без обводки — коротко розкрити картку з результатом
            if (!glow && _island && !_expanded) { _tab = IslandTab.Devices; SetExpanded(true); _peekTimer.Stop(); _peekTimer.Start(); }
        }
        RefreshDevices();
    }

    const double ProgressWidth = 300; // ширина смуги в блоці передачі

    static string Mb(long b) => b >= 1 << 30 ? $"{b / (double)(1 << 30):0.0} ГБ" : $"{b / (double)(1 << 20):0.#} МБ";

    static string ProgressLine(Transfer t) =>
        t.State == TransferState.Asking ? t.Current
            : $"{t.Fraction * 100:0}% · {Mb(t.Done)} з {Mb(t.Total)}" + (t.MbPerSec > 0 ? $" · {t.MbPerSec:0.#} МБ/с" : "");

    /// <summary>Кільце прогресу в капсулі (права половина).</summary>
    void UpdateRing(Transfer t)
    {
        var active = t.State is TransferState.Asking or TransferState.Running;
        PillRing.Visibility = active && !Settings.Current.TransferGlow ? Visibility.Visible : Visibility.Collapsed;
        PillRingArc.Stroke = new SolidColorBrush(AccentBrush.Color);
        var f = t.State == TransferState.Asking ? 0.08 : t.Fraction;
        const double c = 8, r = 6.5;
        if (f >= 0.999) { PillRingArc.Data = new EllipseGeometry(new Point(c, c), r, r); return; }
        var a = f * 2 * Math.PI;
        var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
        PillRingArc.Data = new PathGeometry([new PathFigure(new Point(c, c - r),
            [new ArcSegment(end, new Size(r, r), 0, f > 0.5, SweepDirection.Clockwise, true)], false)]);
    }

    // ---------- вкладка «Пристрої» ----------

    void RefreshDevices()
    {
        DevicesContent.Children.Clear();
        _progressFill = null;
        _progressText = null;

        if (!BridgeOn)
        {
            // Порожній стан: запрошення, а не вибачення
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 4) };
            empty.Children.Add(Avatar("\uE8EA", 44));
            empty.Children.Add(new TextBlock { Text = "Обмін з iPhone", Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 2) });
            empty.Children.Add(new TextBlock
            {
                Text = _bridgeError ?? (_bridgeStarting ? "Запускаю…" : "Через LocalSend у вашій Wi-Fi мережі. Без вашої згоди файли не приймаються."),
                Foreground = _bridgeError != null ? Danger : Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                MaxWidth = 270, Margin = new Thickness(0, 0, 0, 10),
            });
            if (!_bridgeStarting)
            {
                var on = PillButton("Увімкнути", accent: true, () => SetBridgeEnabled(true));
                on.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(on);
            }
            DevicesContent.Children.Add(empty);
            return;
        }

        var header = new Grid { Margin = new Thickness(4, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var status = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        status.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = Frozen("#30D158"), Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        status.Children.Add(new TextBlock { Text = "AirBridge", Foreground = Muted, FontSize = 11.5, FontWeight = FontWeights.SemiBold });
        header.Children.Add(status);
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        tools.Children.Add(MiniButton("\uE72C", "Шукати пристрої знову", () => _ = _bridge.ScanAsync()));
        if (Settings.Current.QuickActions) tools.Children.Add(MiniButton("\uE8CB", "Сортувати отримані файли по папках", SortReceived));
        tools.Children.Add(MiniButton("\uE7E8", "Вимкнути AirBridge", () => SetBridgeEnabled(false)));
        Grid.SetColumn(tools, 1);
        header.Children.Add(tools);
        DevicesContent.Children.Add(header);

        if (_incoming is { } inc) DevicesContent.Children.Add(Section(IncomingCard(inc.Req, inc.Answer)));
        else if (_shownTransfer is { } t) DevicesContent.Children.Add(Section(TransferCard(t)));

        var peers = _bridge.Peers.OrderByDescending(p => p.IsPhone).ThenBy(p => p.Info.Alias).ToList();
        if (peers.Count == 0)
            DevicesContent.Children.Add(new TextBlock { Text = "Шукаю пристрої… Відкрийте LocalSend на iPhone, вкладка «Отримати».", Foreground = Muted,
                FontSize = 11.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(10, 6, 10, 10) });
        else
        {
            var grid = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var p in peers) grid.Children.Add(PeerTile(p));
            DevicesContent.Children.Add(grid);
        }

        foreach (var h in _bridgeStore.History.Take(3)) DevicesContent.Children.Add(HistoryRow(h));
    }

    /// <summary>М'яка підкладка для запиту чи передачі — єдиний «блок» на чорному тлі.</summary>
    static Border Section(UIElement child) => new()
    {
        Child = child, Background = Row, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 10, 12, 8), Margin = new Thickness(0, 0, 0, 10),
    };

    static Border Avatar(string glyph, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Frozen("#2C2C2E"), HorizontalAlignment = HorizontalAlignment.Center,
        Child = Glyph(glyph, size * 0.42, Brushes.White),
    };

    static TextBlock Note(string text, Brush fg) => new()
    {
        Text = text, Foreground = fg, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8),
    };

    FrameworkElement PillButton(string text, bool accent, Action action)
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 5, 14, 6), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
            Background = accent ? new SolidColorBrush(AccentBrush.Color) : Track, HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = accent ? Brushes.Black : Brushes.White },
        };
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; action(); };
        return b;
    }

    FrameworkElement IncomingCard(IncomingRequest req, TaskCompletionSource<bool> answer)
    {
        var card = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        card.Children.Add(new TextBlock { Text = $"{req.Alias} хоче надіслати {WidgetMath.Files(req.Files.Count)} · {Mb(req.Total)}", Foreground = Brushes.White,
            FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var names = string.Join(", ", req.Files.Take(3).Select(f => f.FileName)) + (req.Files.Count > 3 ? $" і ще {req.Files.Count - 3}" : "");
        card.Children.Add(new TextBlock { Text = names, Foreground = Muted, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 6) });
        if (req.CertFingerprint != null)
        {
            var trust = new TextBlock { Text = (_trustNext ? "\u2611 " : "\u2610 ") + "Довіряти цьому пристрою (приймати без питань)", Foreground = Dim,
                FontSize = 11, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 6) };
            trust.MouseLeftButtonDown += (_, e) => { e.Handled = true; _trustNext = !_trustNext; RefreshDevices(); };
            card.Children.Add(trust);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(PillButton("Прийняти", accent: true, () => answer.TrySetResult(true)));
        buttons.Children.Add(PillButton("Відхилити", accent: false, () => answer.TrySetResult(false)));
        card.Children.Add(buttons);
        return card;
    }

    FrameworkElement TransferCard(Transfer t)
    {
        var active = t.State is TransferState.Asking or TransferState.Running;
        var card = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var title = new Grid();
        title.ColumnDefinitions.Add(new ColumnDefinition());
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var what = t.Files == 1 && t.Current.Length > 0 && t.State != TransferState.Asking ? t.Current : $"{WidgetMath.Files(t.Files)}";
        title.Children.Add(new TextBlock { Text = (t.Incoming ? "\u2193 " : "\u2191 ") + $"{t.Peer} · {what}", Foreground = Brushes.White, FontSize = 12,
            FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (active)
        {
            var cancel = MiniButton("\uE711", "Скасувати передачу", () => _bridge.Cancel());
            Grid.SetColumn(cancel, 1);
            title.Children.Add(cancel);
        }
        card.Children.Add(title);
        if (active)
        {
            var fill = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(AccentBrush.Color),
                HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(4, ProgressWidth * t.Fraction), Tag = t };
            card.Children.Add(new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = Track, Margin = new Thickness(0, 6, 0, 4), Child = fill });
            _progressFill = fill;
            _progressText = new TextBlock { Text = ProgressLine(t), Foreground = Muted, FontSize = 11 };
            card.Children.Add(_progressText);
        }
        else
        {
            card.Children.Add(new TextBlock { Text = ResultText(t), Foreground = t.State == TransferState.Done ? Settings.Current.TransferGlow ? Frozen("#30D158") : Dim : Danger, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) });
            // Прийшло кілька файлів — одразу до вибору потрібних
            if (t is { Incoming: true, State: TransferState.Done, Saved.Count: > 1 } && _shelf.Items.FirstOrDefault(i => i.Path == t.Saved[0])?.Group is { } group)
            {
                var pick = PillButton("Вибрати файли", accent: true, () => OpenStack(group));
                pick.Margin = new Thickness(0, 8, 0, 2);
                card.Children.Add(pick);
            }
        }
        return card;
    }

    static string ResultText(Transfer t) => t.State switch
    {
        TransferState.Done => t.Incoming ? $"Отримано {t.Saved.Count} · збережено в {System.IO.Path.GetFileName(SaveDir)} і додано на полицю" : "Надіслано",
        TransferState.Rejected => t.Incoming ? "Відхилено" : t.Error ?? "Пристрій відхилив",
        TransferState.Cancelled => t.Error ?? "Скасовано",
        _ => t.Error ?? "Помилка передачі",
    };

    /// <summary>Пристрій — кругла аватарка з іменем; клік відкриває вибір файлів.</summary>
    FrameworkElement PeerTile(Peer p)
    {
        var trusted = _bridgeStore.IsTrusted(p.Fingerprint);
        var avatar = new Grid { Width = 46, Height = 46, HorizontalAlignment = HorizontalAlignment.Center };
        avatar.Children.Add(Avatar(p.IsPhone ? "\uE8EA" : "\uE7F8", 46));
        if (trusted)
            avatar.Children.Add(new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(AccentBrush.Color),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                BorderBrush = Brushes.Black, BorderThickness = new Thickness(1.5), Child = Glyph("\uE73E", 8, Brushes.Black), ToolTip = "Довірений пристрій",
            });
        var stack = new StackPanel { Width = 84 };
        stack.Children.Add(avatar);
        stack.Children.Add(new TextBlock { Text = p.Info.Alias, Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        stack.Children.Add(new TextBlock { Text = p.Info.DeviceModel ?? (p.IsPhone ? "Телефон" : "Комп'ютер"), Foreground = Muted, FontSize = 10.5,
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center });
        var tile = new Border { Child = stack, Padding = new Thickness(4, 6, 4, 6), Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = $"Надіслати на {p.Info.Alias}: клацніть і виберіть файли або перетягніть їх на острівець" };
        tile.MouseEnter += (_, _) => tile.Background = TileHover;
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        tile.MouseLeftButtonDown += (_, e) => e.Handled = true;
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = $"Надіслати на {p.Info.Alias}" };
            _menuOpen = true; // діалог — окреме вікно: островок не згортаємо
            try { if (dlg.ShowDialog() == true) SendTo(p, dlg.FileNames); }
            finally { _menuOpen = false; }
        };
        return tile;
    }

    static FrameworkElement HistoryRow(BridgeStore.HistoryEntry h)
    {
        var ok = h.State == nameof(TransferState.Done);
        var what = h.Files == 1 && h.First != null ? h.First : $"{WidgetMath.Files(h.Files)}";
        return new TextBlock
        {
            Text = $"{(h.Incoming ? "\u2193" : "\u2191")} {h.When:HH:mm} · {what} · {(h.Incoming ? "від" : "на")} {h.Peer}{(ok ? "" : " · " + StateWord(h.State))}",
            Foreground = h.State == nameof(TransferState.Failed) ? Frozen("#B3FF6961") : Muted, // відхилити чи скасувати — це не помилка
            FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 2, 0, 0),
        };
    }

    static string StateWord(string s) => s switch
    {
        nameof(TransferState.Rejected) => "відхилено",
        nameof(TransferState.Cancelled) => "скасовано",
        _ => "помилка",
    };

    public void ForgetTrustedDevices()
    {
        _bridgeStore.Trusted.Clear();
        _bridgeStore.Save();
        RefreshDevices();
    }

    public int TrustedCount => _bridgeStore.Trusted.Count;
}
