using System.Diagnostics;
using System.Media;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Musisland;

/// <summary>
/// ORBIT Widgets: стан ПК, таймер і нагадування, стан сервера. Кожен віджет вмикається окремо;
/// дані збираються лише тоді, коли вкладку видно (таймер — завжди, поки він іде).
/// </summary>
public partial class MainWindow
{
    readonly DispatcherTimer _widgetTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _serverTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    (ulong Idle, ulong Total)? _cpuPrev;
    double _cpu;
    string? _serverState;   // «12 мс» або null — не відповідає
    bool _serverChecked, _timerAlert;
    TextBlock? _cpuText, _ramText, _batText, _timerText;
    Border? _cpuBar, _ramBar;

    static bool WidgetsOn => Settings.Current.WidgetsOn;

    void InitWidgets()
    {
        TabWidgets.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowTab(IslandTab.Widgets); };
        _widgetTimer.Tick += (_, _) => { WidgetTick(); WeatherTick(); MoreWidgetsTick(); };
        InitHold();
        _glassTimer.Tick += (_, _) => _ = GrabGlassAsync();
        _skyTimer.Tick += (_, _) => SkyFrame();
        _widgetTimer.Start();
        _serverTimer.Tick += (_, _) => _ = CheckServerAsync();
        _serverTimer.Start();
        WidgetsPanel.Children.Remove(WidgetTimerBox); // далі його ставить на місце AddTimer
        WidgetLabel.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(RefreshWidgets);
        WidgetLabel.PreviewMouseLeftButtonDown += (_, _) => BeginTyping(WidgetLabel);
        WidgetLabel.TextChanged += (_, _) => WidgetLabelHint.Visibility = WidgetLabel.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        WidgetLabel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; StartTimer(Settings.Current.TimerLastMinutes); }
            else if (e.Key == Key.Escape) { e.Handled = true; EndTyping(); }
        };
        _ = CheckServerAsync();
        RefreshWidgets();
    }

    /// <summary>Раз на секунду: таймер (завжди), показники ПК (лише коли вкладку видно).</summary>
    void WidgetTick()
    {
        if (_widgetEdit && !WidgetsOpen) { _widgetEdit = false; RefreshWidgets(); }
        if (Settings.Current.TimerEnd is { } end)
        {
            if (DateTime.Now >= end) TimerFinished();
            else if (_timerText != null) _timerText.Text = TimeLeft(end);
            ApplyTimerPill();
        }
        if (!WidgetsOn || !Settings.Current.WidgetSystem || !_expanded || WidgetsPanel.Visibility != Visibility.Visible) { _cpuPrev = null; return; }
        UpdateSystemStats();
    }

    // ---------- стан ПК ----------

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    void UpdateSystemStats()
    {
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = (ulong)(kernel + user); // kernel уже містить idle
            if (_cpuPrev is { } prev && total > prev.Total)
                _cpu = 100.0 * (1 - (double)((ulong)idle - prev.Idle) / (total - prev.Total));
            _cpuPrev = ((ulong)idle, total);
        }
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref mem);
        var usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (double)(1UL << 30);
        if (_cpuText != null) _cpuText.Text = $"{Math.Clamp(_cpu, 0, 100):0}%";
        if (_cpuBar != null) _cpuBar.Width = 120 * Math.Clamp(_cpu, 0, 100) / 100;
        if (_ramText != null) _ramText.Text = $"{usedGb:0.0} з {mem.ullTotalPhys / (double)(1UL << 30):0} ГБ";
        if (_ramBar != null) _ramBar.Width = 120 * mem.dwMemoryLoad / 100.0;
        if (_batText != null) _batText.Text = BatteryText();
    }

    static string? BatteryText()
    {
        var p = System.Windows.Forms.SystemInformation.PowerStatus;
        if (p.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) || p.BatteryLifePercent > 1) return null; // настільний ПК
        var pct = (int)Math.Round(p.BatteryLifePercent * 100);
        return p.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? $"{pct}% · заряджається" : $"{pct}%";
    }

    // ---------- сервер ----------

    /// <summary>Чи відповідає сервер: TCP-з'єднання з host:port (за замовчуванням порт 22), час відповіді.</summary>
    async Task CheckServerAsync()
    {
        var target = Settings.Current.ServerHost?.Trim();
        if (!WidgetsOn || !Settings.Current.WidgetServer || string.IsNullOrEmpty(target)) return;
        var (host, port) = WidgetMath.SplitHost(target);
        var sw = Stopwatch.StartNew();
        try
        {
            using var tcp = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await tcp.ConnectAsync(host, port, cts.Token);
            _serverState = $"{sw.ElapsedMilliseconds} мс";
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException) { _serverState = null; }
        _serverChecked = true;
        RefreshWidgets();
    }

    // ---------- таймер і нагадування ----------

    void StartTimer(int minutes)
    {
        Settings.Current.TimerStart = DateTime.Now;
        Settings.Current.TimerEnd = DateTime.Now.AddMinutes(minutes);
        Settings.Current.TimerLabel = WidgetLabel.Text.Trim() is { Length: > 0 } l ? l : null;
        Settings.Current.TimerLastMinutes = minutes;
        Settings.Current.Save(); // нагадування переживе перезапуск ПК
        WidgetLabel.Text = "";
        EndTyping();
        RefreshWidgets();
    }

    void AddMinutes(int minutes)
    {
        if (Settings.Current.TimerEnd is not { } end) return;
        var next = end.AddMinutes(minutes);
        Settings.Current.TimerEnd = next < DateTime.Now.AddSeconds(10) ? DateTime.Now.AddSeconds(10) : next;
        Settings.Current.Save();
        RefreshWidgets();
    }

    void StopTimer()
    {
        Settings.Current.TimerEnd = null;
        Settings.Current.TimerLabel = null;
        Settings.Current.Save();
        _timerAlert = false;
        ApplyTimerPill();
        RefreshWidgets();
        if (_island && !CursorOverCard()) _collapseTimer.Start();
    }

    /// <summary>Час вийшов: звук, островок розкривається й лишається відкритим, доки людина не натисне «Добре».</summary>
    void TimerFinished()
    {
        Settings.Current.TimerEnd = null;
        Settings.Current.Save();
        _timerAlert = true;
        SystemSounds.Asterisk.Play();
        if (_inGame) _gameSummoned = true;
        SetVisible(true);
        _tab = IslandTab.Widgets;
        _collapseTimer.Stop();
        _peekTimer.Stop();
        SetExpanded(true);
        ApplyTimerPill();
        RefreshShelf();
        RefreshWidgets();
    }

    static string TimeLeft(DateTime end) => WidgetMath.TimeLeft(end, DateTime.Now);

    /// <summary>Таймер у капсулі: праворуч маленький лічильник; без музики — і в назві.</summary>
    void ApplyTimerPill()
    {
        var running = Settings.Current.TimerEnd is { } end && WidgetsOn && Settings.Current.WidgetTimer;
        PillTimerChip.Visibility = running && _session != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateTimerLine();
        if (running) PillTimerText.Text = TimeLeft(Settings.Current.TimerEnd!.Value);
        if (_session == null && (running || _timerAlert))
            SetPillText(_timerAlert ? "Час вийшов" : $"\u23F1 {TimeLeft(Settings.Current.TimerEnd!.Value)}" + (Settings.Current.TimerLabel is { } l ? $" · {l}" : ""), lyric: false);
        UpdateNotch();
    }

    // ---------- вкладка «Віджети» ----------

    void RefreshWidgets()
    {
        if (WidgetLabel.IsKeyboardFocused) return; // не вибиваємо поле з-під рук; оновимо, коли закінчать набирати
        WidgetsContent.Children.Clear();
        _cpuText = _ramText = _batText = _timerText = null;
        _cpuBar = _ramBar = null;
        var s = Settings.Current;

        if (_timerAlert)
        {
            var card = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 10) };
            card.Children.Add(Avatar("\uE916", 44));
            card.Children.Add(new TextBlock { Text = s.TimerLabel ?? "Час вийшов", Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 10), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(PillButton("Добре", accent: true, StopTimer));
            row.Children.Add(PillButton("Ще 5 хв", accent: false, () => { _timerAlert = false; WidgetLabel.Text = s.TimerLabel ?? ""; StartTimer(5); }));
            card.Children.Add(row);
            WidgetsContent.Children.Add(card);
            return;
        }

        if (_widgetEdit) { AddWidgetEditor(); return; }
        foreach (var id in WidgetMath.Order(s.WidgetOrder))
            switch (id)
            {
                case "Weather": AddWeather(); break;
                case "Calendar": AddCalendar(); break;
                case "Rates": AddRates(); break;
                case "Timer": AddTimer(s); break;
                case "System": AddSystem(s); break;
                case "Server": AddServer(s); break;
            }

        if (!s.WidgetTimer && !s.WidgetSystem && !s.WidgetServer && !s.WidgetWeather && !s.WidgetCalendar && !s.WidgetRates)
            WidgetsContent.Children.Add(new TextBlock { Text = "Усі віджети вимкнені. Затисніть тут мишку, щоб вибрати потрібні.", Foreground = Muted, FontSize = 12,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(10, 8, 10, 8) });
    }

    void AddTimer(Settings s)
    {
        if (s.WidgetTimer && s.TimerEnd is { } end)
        {
            var grid = new Grid { Margin = new Thickness(4, 0, 0, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            _timerText = new TextBlock { Text = TimeLeft(end), Foreground = Brushes.White, FontSize = 28, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI Variable Display") };
            left.Children.Add(_timerText);
            left.Children.Add(new TextBlock { Text = (s.TimerLabel ?? "Таймер") + $" · до {end:HH:mm}", Foreground = Muted, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
            grid.Children.Add(left);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            btns.Children.Add(PillButton("−1", accent: false, () => AddMinutes(-1)));
            btns.Children.Add(PillButton("+5", accent: false, () => AddMinutes(5)));
            btns.Children.Add(PillButton("Стоп", accent: true, StopTimer));
            Grid.SetColumn(btns, 1);
            grid.Children.Add(btns);
            WidgetsContent.Children.Add(grid);
        }
        else if (s.WidgetTimer)
        {
            var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var m in new[] { 5, 15, 25, 50 }) presets.Children.Add(PillButton($"{m} хв", accent: m == 25, () => StartTimer(m)));
            WidgetsContent.Children.Add(presets);
            WidgetsContent.Children.Add(WidgetTimerBox); // поле нового таймера — поки жоден не йде
        }
    }

    void AddSystem(Settings s)
    {
        if (s.WidgetSystem)
        {
            var sys = new Grid { Margin = new Thickness(4, 2, 0, 6) };
            sys.ColumnDefinitions.Add(new ColumnDefinition());
            sys.ColumnDefinitions.Add(new ColumnDefinition());
            sys.Children.Add(Meter("Процесор", out _cpuText, out _cpuBar));
            var ram = Meter("Пам'ять", out _ramText, out _ramBar);
            Grid.SetColumn(ram, 1);
            sys.Children.Add(ram);
            WidgetsContent.Children.Add(sys);
            if (BatteryText() is { } bat)
            {
                _batText = new TextBlock { Text = bat, Foreground = Muted, FontSize = 11.5 };
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 6) };
                line.Children.Add(new TextBlock { Text = "Батарея  ", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold });
                line.Children.Add(_batText);
                WidgetsContent.Children.Add(line);
            }
            UpdateSystemStats();
        }
    }

    void AddServer(Settings s)
    {
        if (s.WidgetServer)
        {
            var host = s.ServerHost?.Trim();
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 0, 2) };
            var ok = _serverState != null;
            line.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center,
                Fill = string.IsNullOrEmpty(host) || !_serverChecked ? Frozen("#8E8E93") : ok ? Frozen("#30D158") : Frozen("#FF453A") });
            line.Children.Add(new TextBlock { Text = "Сервер  ", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold });
            line.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(host) ? "вкажіть адресу в налаштуваннях" : !_serverChecked ? $"{host} · перевіряю…" : ok ? $"{host} · {_serverState}" : $"{host} · не відповідає",
                Foreground = Muted, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            WidgetsContent.Children.Add(line);
        }
    }

    static FrameworkElement Meter(string title, out TextBlock value, out Border bar)
    {
        var st = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold });
        value = new TextBlock { Text = "…", Foreground = Muted, FontSize = 11.5 };
        Grid.SetColumn(value, 1);
        head.Children.Add(value);
        st.Children.Add(head);
        bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        st.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Track, Margin = new Thickness(0, 5, 0, 0), Width = 120,
            HorizontalAlignment = HorizontalAlignment.Left, Child = bar });
        return st;
    }
}
