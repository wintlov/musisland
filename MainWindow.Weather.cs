using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Musisland;

// Віджет погоди. Мережа — лише коли вкладку «Віджети» відкрито, не частіше разу на 15 хвилин.
public partial class MainWindow
{
    readonly DispatcherTimer _skyTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    Weather.Report? _weather;
    string? _weatherCity, _weatherNote; // для якого міста запитували; чому погоди немає
    DateTime _weatherNext, _weatherAt;
    WeatherScene? _sky;

    bool WidgetsOpen => _shown && WidgetsOn && (_expanded || !_island) && WidgetsPanel.Visibility == Visibility.Visible;

    /// <summary>Раз на секунду разом з іншими віджетами.</summary>
    void WeatherTick()
    {
        var s = Settings.Current;
        var open = WidgetsOpen && s.WidgetWeather;
        _skyTimer.IsEnabled = open && s.WeatherMotion && Rich && _sky != null;
        if (open && !string.IsNullOrWhiteSpace(s.WeatherCity) && (s.WeatherCity != _weatherCity || DateTime.UtcNow >= _weatherNext)) _ = LoadWeatherAsync(s.WeatherCity);
    }

    async Task LoadWeatherAsync(string city)
    {
        if (city != _weatherCity || DateTime.UtcNow - _weatherAt > TimeSpan.FromHours(1)) { _weather = null; _weatherNote = null; } // годинної давнини прогноз уже не «зараз»
        _weatherCity = city;
        _weatherNext = DateTime.UtcNow.AddMinutes(15);
        try
        {
            var r = await Weather.LoadAsync(city);
            if (city != _weatherCity) return; // поки чекали, місто змінили
            var fresh = _weather == null;
            _weather = r;
            _weatherNote = r == null ? "такого міста не знайдено" : null;
            _weatherAt = DateTime.UtcNow;
            if (fresh) { RefreshWidgets(); if (WidgetsOpen) PlayWeather(); return; }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            if (city != _weatherCity) return;
            _weatherNote = "немає зв'язку, спробую ще";
            _weatherNext = DateTime.UtcNow.AddMinutes(1);
        }
        RefreshWidgets();
    }

    void AddWeather()
    {
        _sky = null;
        _wxTemp = null;
        _wxHours = null;
        var s = Settings.Current;
        if (!s.WidgetWeather) return;
        if (_weather is not { } w || s.WeatherCity != _weatherCity)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 10) };
            line.Children.Add(new TextBlock { Text = "Погода  ", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold });
            line.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(s.WeatherCity) ? "вкажіть місто в налаштуваннях" : _weatherNote ?? "завантажую…", Foreground = Muted, FontSize = 11.5 });
            WidgetsContent.Children.Add(line);
            return;
        }
        var (code, day) = (w.Code, w.Day);
#if DEBUG
        // MUSISLAND_WEATHER_DEMO=61 або 61n — будь-яка погода (n — ніч)
        if (Environment.GetEnvironmentVariable("MUSISLAND_WEATHER_DEMO") is { } demo) (code, day) = (int.Parse(demo.TrimEnd('n')), !demo.EndsWith('n'));
#endif
        TextBlock T(string text, double size, double opacity = 1, bool bold = false) => new()
        {
            Text = text, FontSize = size, Foreground = Brushes.White, Opacity = opacity, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _sky = new WeatherScene(Weather.KindOf(code), day) { Time = SkyTime };
        if (s.WeatherCompact)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 84, 0) };
            var big = _wxTemp = new CountText { Text = Weather.Degrees(w.Temp), FontSize = 27, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };
            big.FontFamily = new FontFamily("Segoe UI Variable Display");
            big.Margin = new Thickness(0, 0, 12, 2);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(T(w.City, 12, bold: true));
            text.Children.Add(T(Weather.Text(code), 11.5, 0.9));
            big.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(big);
            line.Children.Add(text);
            AddTile(62, line);
            return;
        }
        var now = new StackPanel { Margin = new Thickness(14, 9, 84, 0), VerticalAlignment = VerticalAlignment.Top };
        now.Children.Add(T(w.City, 12, bold: true));
        var temp = _wxTemp = new CountText { Text = Weather.Degrees(w.Temp), FontSize = 31, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };
        temp.FontFamily = new FontFamily("Segoe UI Variable Display");
        temp.Margin = new Thickness(0, -3, 0, -2);
        now.Children.Add(temp);
        now.Children.Add(T($"{Weather.Text(code)} · відчувається {Weather.Degrees(w.Feels)}", 11.5, 0.9));
        var hours = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(6, 0, 6, 8), VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var h in w.Hours)
        {
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            // Імовірність опадів — лише коли вона щось означає
            var top = T(h.RainChance >= 30 ? $"{h.RainChance}%" : " ", 9.5, 1, bold: true);
            top.Foreground = Frozen("#A8DBFF");
            foreach (var el in new FrameworkElement[] { T($"{h.Time:HH:mm}", 10.5, 0.8), new WeatherIcon(Weather.KindOf(h.Code), h.Day), top, T(Weather.Degrees(h.Temp), 12, bold: true) })
            {
                el.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(el);
            }
            hours.Children.Add(col);
        }
        _wxHours = hours;
        AddTile(160, now, hours);

        void AddTile(double height, params FrameworkElement[] over)
        {
            var tile = new Grid { Height = height, Margin = new Thickness(0, 0, 0, 12), ToolTip = $"Вітер {w.Wind:0} м/с · оновлено {_weatherAt.ToLocalTime():HH:mm} · дані Open-Meteo.com\nЗатисніть, щоб змінити віджети" };
            AutomationProperties.SetName(tile, $"Погода, {w.City}: {Weather.Degrees(w.Temp)}, {Weather.Text(code)}");
            tile.Children.Add(_sky);
            foreach (var el in over) tile.Children.Add(el);
            WidgetsContent.Children.Add(tile);
        }
    }

    static double SkyTime => Environment.TickCount64 % 86_400_000 / 1000.0;

    void SkyFrame()
    {
        if (!WidgetsOpen || !Rich || _sky == null) { _skyTimer.Stop(); return; }
        if (_flowing) return;
        _sky.Time = SkyTime;
        _sky.InvalidateVisual();
    }
}
