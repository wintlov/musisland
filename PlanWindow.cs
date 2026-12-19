using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Musisland;

/// <summary>
/// Попередній перегляд дій, що переміщують файли (перейменування, сортування): людина бачить «було → стане»
/// і лише після «Виконати» файли рухаються. Нічого не перезаписується.
/// </summary>
sealed class PlanWindow : Window
{
    readonly Func<string, List<QuickActions.Move>> _planner;
    readonly TextBox? _pattern;
    readonly StackPanel _list = new();
    readonly TextBlock _count = new();
    List<QuickActions.Move> _plan = [];
    public List<QuickActions.Move> Done { get; private set; } = [];

    readonly Brush Muted = Theme.Ink(0x8C), Line = Theme.Ink(0x1F), Accent = Frozen("#0A84FF"), Field = Theme.Ink(0x1A), Text = Theme.Ink(0xFF);

    public PlanWindow(string title, string description, Func<string, List<QuickActions.Move>> planner, string? pattern)
    {
        _planner = planner;
        Title = title;
        Width = 480;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Background = Theme.Pick("#1C1C1E", "#FFFFFF");
        Foreground = Text;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        ThemeMode = Theme.IsLight ? ThemeMode.Light : ThemeMode.Dark;

        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var top = new StackPanel();
        top.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock { Text = description, Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) });
        if (pattern != null)
        {
            _pattern = new TextBox { Text = pattern, FontSize = 14, Padding = new Thickness(8, 5, 8, 5), Background = Field, BorderThickness = default, Foreground = Text, CaretBrush = Text };
            _pattern.TextChanged += (_, _) => Rebuild();
            top.Children.Add(new TextBlock { Text = "Нова назва", Foreground = Muted, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            top.Children.Add(_pattern);
            top.Children.Add(new TextBlock { Text = "Кілька файлів отримають номери: «Назва 1», «Назва 2»… Зайняті імена пропускаються.", Foreground = Muted, FontSize = 11, Margin = new Thickness(0, 4, 0, 10) });
        }
        root.Children.Add(top);
        var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderBrush = Line };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var bottom = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _count.Foreground = Muted;
        _count.FontSize = 12;
        _count.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(_count);
        var cancel = new Button { Content = "Скасувати", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        cancel.Click += (_, _) => Close();
        Grid.SetColumn(cancel, 1);
        bottom.Children.Add(cancel);
        var apply = new Button { Content = "Виконати", Padding = new Thickness(14, 5, 14, 5), IsDefault = true, Background = Accent, Foreground = Brushes.White };
        apply.Click += (_, _) => { Done = QuickActions.Apply(_plan); Close(); };
        Grid.SetColumn(apply, 2);
        bottom.Children.Add(apply);
        Grid.SetRow(bottom, 2);
        root.Children.Add(bottom);
        Content = root;
        Loaded += (_, _) => { if (_pattern != null) { _pattern.Focus(); _pattern.SelectAll(); } };
        Rebuild();
    }

    void Rebuild()
    {
        _plan = _planner(_pattern?.Text ?? "");
        _list.Children.Clear();
        foreach (var m in _plan.Take(300))
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new TextBlock { Text = Path.GetFileName(m.From), Foreground = Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            var to = Path.GetDirectoryName(m.To) == Path.GetDirectoryName(m.From) ? Path.GetFileName(m.To) : Path.Combine(Path.GetFileName(Path.GetDirectoryName(m.To)!), Path.GetFileName(m.To));
            row.Children.Add(new TextBlock { Text = "→ " + to, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            _list.Children.Add(row);
        }
        if (_plan.Count == 0) _list.Children.Add(new TextBlock { Text = "Нічого не зміниться.", Foreground = Muted, FontSize = 12 });
        _count.Text = _plan.Count == 0 ? "" : $"Буде переміщено файлів: {_plan.Count}. Нічого не перезаписується.";
    }

    static Brush Frozen(string hex)
    {
        var b = (Brush)new BrushConverter().ConvertFrom(hex)!;
        b.Freeze();
        return b;
    }
}
