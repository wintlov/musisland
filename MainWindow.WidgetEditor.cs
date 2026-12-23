using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

// Редактор віджетів прямо у вкладці: що показувати, у якому порядку, якого розміру погода.
public partial class MainWindow
{
    bool _widgetEdit;

    static (string Icon, string Name, bool On) WidgetInfo(string id) => id switch
    {
        "Weather" => ("\uE706", "Погода", Settings.Current.WidgetWeather),
        "Timer" => ("\uE916", "Таймер", Settings.Current.WidgetTimer),
        "System" => ("\uE9D9", "Стан ПК", Settings.Current.WidgetSystem),
        _ => ("\uE968", "Стан сервера", Settings.Current.WidgetServer),
    };

    static void SwitchWidget(string id, bool on)
    {
        var s = Settings.Current;
        if (id == "Weather") s.WidgetWeather = on;
        else if (id == "Timer") s.WidgetTimer = on;
        else if (id == "System") s.WidgetSystem = on;
        else s.WidgetServer = on;
    }

    void EditWidgets(Action change)
    {
        change();
        Settings.Current.Save();
        ApplyTimerPill();
        RefreshWidgets();
    }

    void AddEditButton()
    {
        var open = PillButton("Змінити віджети", accent: false, () => EditWidgets(() => _widgetEdit = true));
        open.HorizontalAlignment = HorizontalAlignment.Center;
        open.Margin = new Thickness(0, 0, 0, 4);
        open.Opacity = 0.75;
        WidgetsContent.Children.Add(open);
    }

    void AddWidgetEditor()
    {
        var order = WidgetMath.Order(Settings.Current.WidgetOrder);
        for (var i = 0; i < order.Length; i++)
        {
            var (at, id) = (i, order[i]);
            var (icon, name, on) = WidgetInfo(id);
            var row = new DockPanel { Height = 38, Margin = new Thickness(8, 0, 6, 0) };
            var toggle = Switch(name, on, () => EditWidgets(() => SwitchWidget(id, !on)));
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            foreach (var (glyph, to, hint) in new[] { ("\uE70D", at + 1, "Нижче"), ("\uE70E", at - 1, "Вище") })
            {
                var can = to >= 0 && to < order.Length;
                var arrow = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = hint, IsEnabled = can, Opacity = can ? 0.8 : 0.2, Child = Glyph(glyph, 11, Brushes.White) };
                AutomationProperties.SetName(arrow, $"{name}: {hint.ToLower()}");
                arrow.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    (order[at], order[to]) = (order[to], order[at]);
                    EditWidgets(() => Settings.Current.WidgetOrder = string.Join(',', order));
                };
                DockPanel.SetDock(arrow, Dock.Right);
                row.Children.Add(arrow);
            }
            row.Children.Add(Glyph(icon, 14, on ? Brushes.White : Muted));
            row.Children.Add(new TextBlock { Text = name, Foreground = on ? Brushes.White : Muted, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(11, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center });
            WidgetsContent.Children.Add(row);

            if (id != "Weather" || !on) continue;
            var small = Settings.Current.WeatherCompact;
            var sizes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(33, 0, 0, 6) };
            sizes.Children.Add(PillButton("З годинами", accent: !small, () => EditWidgets(() => Settings.Current.WeatherCompact = false)));
            sizes.Children.Add(PillButton("Рядок", accent: small, () => EditWidgets(() => Settings.Current.WeatherCompact = true)));
            WidgetsContent.Children.Add(sizes);
        }
        var done = PillButton("Готово", accent: true, () => EditWidgets(() => _widgetEdit = false));
        done.HorizontalAlignment = HorizontalAlignment.Center;
        done.Margin = new Thickness(0, 6, 0, 6);
        WidgetsContent.Children.Add(done);
    }

    static Border Switch(string name, bool on, Action flip)
    {
        var knob = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(on ? 18 : 2, 0, 0, 0) };
        var track = new Border { Width = 38, Height = 22, CornerRadius = new CornerRadius(11), Background = on ? Frozen("#30D158") : Track, Cursor = Cursors.Hand, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = knob };
        AutomationProperties.SetName(track, $"{name}: {(on ? "увімкнено" : "вимкнено")}");
        track.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            track.IsHitTestVisible = false; // другий клік під час руху не перемкне назад
            var slide = new ThicknessAnimation(new Thickness(on ? 2 : 18, 0, 0, 0), Ms(130));
            slide.Completed += (_, _) => flip();
            knob.BeginAnimation(MarginProperty, slide);
        };
        return track;
    }
}
