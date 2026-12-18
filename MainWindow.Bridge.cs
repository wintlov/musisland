using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Musisland;

public enum IslandTab { Media, Shelf, Devices }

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
        if (Settings.Current.AirBridge) _ = StartBridgeAsync();
        else RefreshDevices();
    }

    /// <summary>Налаштування змінилися: увімкнути або вимкнути AirBridge.</summary>
    void ApplyBridgeSetting()
    {
        _bridge.SaveDir = SaveDir; // папку могли змінити в налаштуваннях
        if (Settings.Current.AirBridge && !BridgeOn && !_bridgeStarting) _ = StartBridgeAsync();
        else if (!Settings.Current.AirBridge && BridgeOn) _ = StopBridgeAsync();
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
        _tab = IslandTab.Devices;
        RefreshShelf();
        await _bridge.SendAsync(peer, paths);
    }

    void OnTransfer(Transfer t)
    {
        _shownTransfer = t;
        UpdateRing(t);
        var active = t.State is TransferState.Asking or TransferState.Running;
        if (active && _progressFill != null && _progressText != null && ReferenceEquals(_progressFill.Tag, t))
        {
            // Лише прогрес — без перебудови панелі
            _progressFill.Width = Math.Max(4, 276 * t.Fraction);
            _progressText.Text = ProgressLine(t);
            return;
        }
        if (!active && _logged.Add(t))
        {
            _bridgeStore.Add(new BridgeStore.HistoryEntry(DateTime.Now, t.Incoming, t.Peer, t.Files, t.Total, t.State.ToString(),
                t.Saved.Count > 0 ? System.IO.Path.GetFileName(t.Saved[0]) : null));
            _bridgeStore.Save();
            if (t is { Incoming: true, State: TransferState.Done, Saved.Count: > 0 })
            {
                _shelf.Add(t.Saved); // отримані файли — одразу на полицю (посилання на збережені копії)
                ShelfSay($"Отримано від {t.Peer}: {t.Saved.Count}");
            }
            // Коротко показати результат, як на iPhone
            if (_island && !_expanded) { _tab = IslandTab.Devices; SetExpanded(true); _peekTimer.Stop(); _peekTimer.Start(); }
        }
        RefreshDevices();
    }

    static string Mb(long b) => b >= 1 << 30 ? $"{b / (double)(1 << 30):0.0} ГБ" : $"{b / (double)(1 << 20):0.#} МБ";

    static string ProgressLine(Transfer t) =>
        t.State == TransferState.Asking ? t.Current
            : $"{t.Fraction * 100:0}% · {Mb(t.Done)} з {Mb(t.Total)}" + (t.MbPerSec > 0 ? $" · {t.MbPerSec:0.#} МБ/с" : "");

    /// <summary>Кільце прогресу в капсулі (права половина).</summary>
    void UpdateRing(Transfer t)
    {
        var active = t.State is TransferState.Asking or TransferState.Running;
        PillRing.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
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

        var header = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = "Пристрої" + (BridgeOn ? " · AirBridge увімкнено" : ""), Foreground = Dim, FontSize = 12,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (BridgeOn)
        {
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            tools.Children.Add(MiniButton("\uE72C", "Шукати пристрої знову", () => _ = _bridge.ScanAsync()));
            tools.Children.Add(MiniButton("\uE7E8", "Вимкнути AirBridge", () => SetBridgeEnabled(false)));
            Grid.SetColumn(tools, 1);
            header.Children.Add(tools);
        }
        DevicesContent.Children.Add(header);

        if (!BridgeOn)
        {
            DevicesContent.Children.Add(Note(_bridgeError ?? (_bridgeStarting ? "Запускаю…"
                : "Обмін файлами з iPhone через LocalSend у вашій Wi-Fi мережі. Ніхто не надішле вам файл без вашої згоди."),
                _bridgeError != null ? Danger : Muted));
            if (!_bridgeStarting)
            {
                DevicesContent.Children.Add(PillButton("Увімкнути AirBridge", accent: true, () => SetBridgeEnabled(true)));
                DevicesContent.Children.Add(Note("Windows може спитати дозвіл брандмауера — дозвольте лише приватні мережі.", Muted));
            }
            return;
        }

        if (_incoming is { } inc) DevicesContent.Children.Add(IncomingCard(inc.Req, inc.Answer));
        else if (_shownTransfer is { } t) DevicesContent.Children.Add(TransferCard(t));

        var peers = _bridge.Peers.OrderByDescending(p => p.IsPhone).ThenBy(p => p.Info.Alias).ToList();
        if (peers.Count == 0)
            DevicesContent.Children.Add(Note("Шукаю… Відкрийте LocalSend на iPhone на вкладці «Отримати».", Muted));
        foreach (var p in peers) DevicesContent.Children.Add(PeerRow(p));

        foreach (var h in _bridgeStore.History.Take(3)) DevicesContent.Children.Add(HistoryRow(h));
    }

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
        card.Children.Add(new TextBlock { Text = $"{req.Alias} хоче надіслати {req.Files.Count} файл(ів) · {Mb(req.Total)}", Foreground = Brushes.White,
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
        var what = t.Files == 1 && t.Current.Length > 0 && t.State != TransferState.Asking ? t.Current : $"{t.Files} файл(ів)";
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
                HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(4, 276 * t.Fraction), Tag = t };
            card.Children.Add(new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = Track, Margin = new Thickness(0, 6, 0, 4), Child = fill });
            _progressFill = fill;
            _progressText = new TextBlock { Text = ProgressLine(t), Foreground = Muted, FontSize = 11 };
            card.Children.Add(_progressText);
        }
        else
            card.Children.Add(new TextBlock { Text = ResultText(t), Foreground = t.State == TransferState.Done ? Dim : Danger, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) });
        return card;
    }

    static string ResultText(Transfer t) => t.State switch
    {
        TransferState.Done => t.Incoming ? $"Отримано {t.Saved.Count} · збережено в {System.IO.Path.GetFileName(SaveDir)} і додано на полицю" : "Надіслано",
        TransferState.Rejected => t.Incoming ? "Відхилено" : t.Error ?? "Пристрій відхилив",
        TransferState.Cancelled => t.Error ?? "Скасовано",
        _ => t.Error ?? "Помилка передачі",
    };

    FrameworkElement PeerRow(Peer p)
    {
        var trusted = _bridgeStore.IsTrusted(p.Fingerprint);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(Glyph(p.IsPhone ? "\uE8EA" : "\uE7F8", 16, Brushes.White));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = p.Info.Alias + (trusted ? "  \uE73E" : ""), Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe Fluent Icons") });
        text.Children.Add(new TextBlock { Text = $"{p.Info.DeviceModel ?? (p.IsPhone ? "Телефон" : "Комп'ютер")} · {p.Ip}", Foreground = Muted, FontSize = 11 });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var hint = new TextBlock { Text = "Надіслати…", Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(hint, 2);
        grid.Children.Add(hint);
        var row = new Border { Child = grid, Background = Row, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand, ToolTip = "Клацніть, щоб вибрати файли, або перетягніть файли на островок" };
        row.MouseEnter += (_, _) => row.Background = TileHover;
        row.MouseLeave += (_, _) => row.Background = Row;
        row.MouseLeftButtonDown += (_, e) => e.Handled = true;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = $"Надіслати на {p.Info.Alias}" };
            _menuOpen = true; // діалог — окреме вікно: островок не згортаємо
            try { if (dlg.ShowDialog() == true) SendTo(p, dlg.FileNames); }
            finally { _menuOpen = false; }
        };
        return row;
    }

    static FrameworkElement HistoryRow(BridgeStore.HistoryEntry h)
    {
        var ok = h.State == nameof(TransferState.Done);
        var what = h.Files == 1 && h.First != null ? h.First : $"{h.Files} файл(ів)";
        return new TextBlock
        {
            Text = $"{(h.Incoming ? "\u2193" : "\u2191")} {h.When:HH:mm} · {what} · {(h.Incoming ? "від" : "на")} {h.Peer}{(ok ? "" : " · " + StateWord(h.State))}",
            Foreground = ok ? Muted : Danger, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 2, 0, 0),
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
