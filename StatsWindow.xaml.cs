using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Musisland;

public partial class StatsWindow : Window
{
    static readonly string[] DayNames = ["Нд", "Пн", "Вт", "Ср", "Чт", "Пт", "Сб"];

    public StatsWindow()
    {
        InitializeComponent();
        var w = Stats.Current.Week();
        TodayText.Text = Stats.Format(w.TodaySeconds);
        WeekText.Text = Stats.Format(w.WeekSeconds);

        var max = Math.Max(w.DaySeconds.Max(), 1);
        for (var i = 0; i < 7; i++)
        {
            Chart.ColumnDefinitions.Add(new ColumnDefinition());
            ChartLabels.ColumnDefinitions.Add(new ColumnDefinition());
            var bar = new Border
            {
                Height = Math.Max(4, 120 * w.DaySeconds[i] / max), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(6, 0, 6, 0), CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(i == 6 ? Color.FromRgb(0x8B, 0x7C, 0xFF) : Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
                ToolTip = $"{w.DayDates[i]:d MMMM}: {Stats.Format(w.DaySeconds[i])}",
            };
            Grid.SetColumn(bar, i);
            Chart.Children.Add(bar);
            var label = new TextBlock { Text = DayNames[(int)w.DayDates[i].DayOfWeek], HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.6 };
            Grid.SetColumn(label, i);
            ChartLabels.Children.Add(label);
        }

        Fill(ArtistsList, w.TopArtists);
        Fill(TracksList, w.TopTracks);
    }

    static void Fill(StackPanel list, List<(string Name, double Seconds)> items)
    {
        if (items.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = "Поки порожньо — увімкніть музику.", Opacity = 0.5 });
            return;
        }
        for (var i = 0; i < items.Count; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var n = new TextBlock { Text = $"{i + 1}", Opacity = 0.5 };
            var name = new TextBlock { Text = items[i].Name, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0) };
            var time = new TextBlock { Text = Stats.Format(items[i].Seconds), Opacity = 0.6 };
            Grid.SetColumn(name, 1);
            Grid.SetColumn(time, 2);
            row.Children.Add(n);
            row.Children.Add(name);
            row.Children.Add(time);
            list.Children.Add(row);
        }
    }
}
