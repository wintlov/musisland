using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Musisland;

// Віджети «Календар» і «Курс валют».
public partial class MainWindow
{
    static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");
    static readonly Brush Coral = Frozen("#FF7A59");
    DateTime _calendarDay; // день, для якого намальовано календар
    int _calendarShift;    // на скільки місяців погортали
    Rates.Rate[]? _rates;
    DateTime _ratesNext;
    string? _ratesNote;

    /// <summary>Раз на секунду разом з іншими віджетами: опівночі календар перегортається, курс оновлюється раз на 3 години.</summary>
    void MoreWidgetsTick()
    {
        var s = Settings.Current;
        if (!WidgetsOpen)
        {
            if (_calendarShift != 0) { _calendarShift = 0; RefreshWidgets(); }
            return;
        }
        if (s.WidgetCalendar && _calendarDay != DateTime.Today && !_widgetEdit) RefreshWidgets();
        if (s.WidgetRates && DateTime.UtcNow >= _ratesNext) _ = LoadRatesAsync();
    }

    async Task LoadRatesAsync()
    {
        _ratesNext = DateTime.UtcNow.AddHours(3);
        try { _rates = await Rates.LoadAsync(DateTime.Today); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            _ratesNote = "немає зв'язку, спробую ще";
            _ratesNext = DateTime.UtcNow.AddMinutes(1);
        }
        RefreshWidgets();
    }

    static TextBlock Say(string text, double size, Brush ink, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = ink, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    static Border WidgetCard(UIElement child) => new() { CornerRadius = new CornerRadius(16), Background = Frozen("#17FFFFFF"), Padding = new Thickness(14, 11, 14, 11), Margin = new Thickness(0, 0, 0, 12), Child = child };

    void AddCalendar()
    {
        if (!Settings.Current.WidgetCalendar) return;
        var today = _calendarDay = DateTime.Today;
        var month = new DateTime(today.Year, today.Month, 1).AddMonths(_calendarShift);

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Say(Uk.DateTimeFormat.GetDayName(today.DayOfWeek), 12, Coral, bold: true));
        var day = Say($"{today.Day}", 46, Brushes.White, bold: true);
        day.FontFamily = new FontFamily("Segoe UI Variable Display");
        day.Margin = new Thickness(0, -6, 0, -4);
        left.Children.Add(day);
        left.Children.Add(Say(today.ToString("dd MMMM", Uk)[3..], 12, Muted));

        var head = new DockPanel { Margin = new Thickness(4, 0, 0, 3) };
        foreach (var (glyph, step, name) in new[] { ("\uE76C", 1, "Наступний місяць"), ("\uE76B", -1, "Попередній місяць") })
        {
            var arrow = new Border { Width = 24, Height = 18, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = Glyph(glyph, 9, Muted) };
            AutomationProperties.SetName(arrow, name);
            arrow.MouseLeftButtonDown += (_, e) => { e.Handled = true; _calendarShift += step; RefreshWidgets(); };
            DockPanel.SetDock(arrow, Dock.Right);
            head.Children.Add(arrow);
        }
        var title = Uk.DateTimeFormat.GetMonthName(month.Month);
        var caption = Say(char.ToUpper(title[0], Uk) + title[1..] + (month.Year == today.Year ? "" : $" {month.Year}"), 11.5, Brushes.White, bold: true);
        caption.HorizontalAlignment = HorizontalAlignment.Left;
        head.Children.Add(caption);

        var grid = new UniformGrid { Columns = 7 };
        foreach (var d in new[] { "пн", "вт", "ср", "чт", "пт", "сб", "нд" }) grid.Children.Add(Say(d, 9.5, Muted));
        for (var i = 0; i < 42; i++) // завжди шість тижнів, щоб картка не міняла висоту
        {
            var n = i - WidgetMath.MonthLead(month) + 1;
            if (n < 1 || n > DateTime.DaysInMonth(month.Year, month.Month)) { grid.Children.Add(new Border { Height = 17 }); continue; }
            var now = month.AddDays(n - 1) == today;
            grid.Children.Add(new Border
            {
                Height = 17, Width = 22, CornerRadius = new CornerRadius(8.5), Background = now ? Frozen("#FF5B35") : null,
                Child = Say($"{n}", 10.5, now || i % 7 < 5 ? Brushes.White : Muted, now),
            });
        }
        var right = new StackPanel();
        right.Children.Add(head);
        right.Children.Add(grid);

        var both = new Grid();
        both.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        both.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 1);
        left.Margin = new Thickness(0, 0, 14, 0);
        both.Children.Add(left);
        both.Children.Add(right);
        WidgetsContent.Children.Add(WidgetCard(both));
    }

    void AddRates()
    {
        if (!Settings.Current.WidgetRates) return;
        if (_rates is not { } rates)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 10) };
            line.Children.Add(Say("Курс валют  ", 11.5, Brushes.White, bold: true));
            line.Children.Add(Say(_ratesNote ?? "завантажую…", 11.5, Muted));
            WidgetsContent.Children.Add(line);
            return;
        }
        var row = new UniformGrid { Rows = 1 };
        foreach (var r in rates)
        {
            var move = Math.Round(r.Change, 2);
            var ink = move > 0 ? Frozen("#30D158") : move < 0 ? Frozen("#FF6961") : Muted;
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            col.Children.Add(Say(r.Code switch { "USD" => "$ Долар", "EUR" => "€ Євро", _ => "zł Злотий" }, 11, Muted));
            var price = Say(r.Now.ToString("0.00", Uk), 19, Brushes.White, bold: true);
            price.FontFamily = new FontFamily("Segoe UI Variable Display");
            col.Children.Add(price);
            col.Children.Add(Say(move == 0 ? "без змін" : (move > 0 ? "▲ " : "▼ ") + Math.Abs(move).ToString("0.00", Uk), 10.5, ink));
            foreach (FrameworkElement el in col.Children) el.HorizontalAlignment = HorizontalAlignment.Left;
            // Лінія за місяць: від найменшого до найбільшого значення
            double low = r.Days.Min(), span = Math.Max(r.Days.Max() - low, 1e-6);
            col.Children.Add(new System.Windows.Shapes.Polyline
            {
                Stroke = ink, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, Margin = new Thickness(0, 5, 0, 1), HorizontalAlignment = HorizontalAlignment.Left,
                Points = new PointCollection(r.Days.Select((v, i) => new Point(i * 78.0 / Math.Max(1, r.Days.Length - 1), 1 + 18 * (1 - (v - low) / span)))),
            });
            AutomationProperties.SetName(col, $"{r.Code}: {r.Now:0.00} гривні");
            row.Children.Add(col);
        }
        var body = new StackPanel();
        body.Children.Add(row);
        var from = Say($"Нацбанк на {rates[0].Date:dd.MM} · лінія за місяць", 9.5, Muted);
        from.HorizontalAlignment = HorizontalAlignment.Left;
        from.Margin = new Thickness(0, 5, 0, 0);
        body.Children.Add(from);
        WidgetsContent.Children.Add(WidgetCard(body));
    }
}
