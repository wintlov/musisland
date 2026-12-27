using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace Musisland;

/// <summary>Перша сторінка налаштувань: великі функції ORBIT, кожну видно й можна вимкнути окремо.</summary>
public partial class SettingsWindow
{
    void InitFeatures()
    {
        // Справжній перемикач живе на сторінці функції, тут — його відображення. Полиця, iPhone й віджети видно лише в острівці
        Feature(IslandOnBox, "Острівець", "Капсула з музикою вгорі екрана", "Острівець", HotkeyAction.Toggle, false);
        Feature(SearchBox, "Швидкий пошук", "Застосунки, файли, дії та приклади", "Пошук", HotkeyAction.Search, false);
        Feature(ShotsBox, "Знімки екрана", "Виділити ділянку, намалювати, скопіювати", "Знімки", HotkeyAction.Shot, false);
        Feature(ShotTextBox, "Текст зі знімка", "", "Знімки", null, false);
        Feature(ClipBox, "Буфер обміну", "Історія скопійованого", "Буфер обміну", HotkeyAction.ShowClipboard, false);
        Feature(ShelfBox, "Полиця", "Тримає файли під рукою", "Полиця", null, true);
        Feature(AirBridgeBox, "Обмін з iPhone", "Файли через LocalSend у вашій Wi-Fi", "iPhone", null, true);
        Feature(WidgetsBox, "Віджети", "Погода, таймер, стан ПК", "Віджети", null, true);
        Feature(LyricsBox, "Текст пісні", "Рядки в такт музиці", "Текст пісні", null, false);
        FeatureGrid.SizeChanged += (_, e) => FeatureGrid.Columns = Math.Clamp((int)(e.NewSize.Width / 330), 1, 3);
    }

    void Feature(CheckBox source, string name, string note, string page, HotkeyAction? key, bool onIsland)
    {
        if (onIsland) source.SetBinding(IsEnabledProperty, new Binding(nameof(CheckBox.IsChecked)) { Source = IslandOnBox });
        var toggle = new CheckBox { Name = "Fx" + source.Name, Content = name, Tag = note, IsChecked = source.IsChecked };
        if (source == ShotTextBox) toggle.SetBinding(TagProperty, new Binding(nameof(Tag)) { Source = source }); // там видно, скільки завантажилось
        Row.SetIcon(toggle, Row.GetIcon(source));
        Row.SetIconBrush(toggle, Row.GetIconBrush(source));
        toggle.SetBinding(IsEnabledProperty, new Binding(nameof(IsEnabled)) { Source = source });
        toggle.Click += (_, _) =>
        {
            source.IsChecked = toggle.IsChecked;
            source.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); // зберігає й застосовує так само, як клік на сторінці функції
        };
        source.Checked += (_, _) => toggle.IsChecked = true;
        source.Unchecked += (_, _) => toggle.IsChecked = false;

        var more = new Button { Style = (Style)Resources["LinkRow"], FontSize = 12.5, Padding = default };
        void Label() => more.Content = "Налаштувати" + (key is { } k && _hotkeyBoxes[k].Text is { Length: > 0 } t ? "   ·   " + Hotkeys.Spoken(t) : "");
        Label();
        if (key is { } action) _hotkeyBoxes[action].TextChanged += (_, _) => Label();
        more.Click += (_, _) => Nav.SelectedItem = Nav.Items.OfType<ListBoxItem>().First(i => (string)i.Content == page);
        FeatureGrid.Children.Add(new Border
        {
            Style = (Style)Resources["Card"], Margin = new Thickness(5),
            Child = new StackPanel { Children = { toggle, new System.Windows.Shapes.Rectangle { Style = (Style)Resources["Line"], Margin = default }, more } },
        });
    }
}
