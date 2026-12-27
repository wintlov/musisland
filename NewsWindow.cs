using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Musisland;

/// <summary>«Що нового»: вийшла нова версія (offer) або програма щойно оновилася.</summary>
sealed class NewsWindow : Window
{
    static readonly Brush Accent = Theme.Brush("#0A84FF");
    readonly Brush _ink = Theme.Ink(0xFF), _soft = Theme.Ink(0xB8), _muted = Theme.Ink(0x8C);

    /// <param name="corner">З'явилося саме: стає в кутку екрана й не забирає фокус.</param>
    public NewsWindow(string title, List<News.Part> parts, Updater.Release? offer, bool corner)
    {
        Title = title;
        Width = 430;
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Min(620, SystemParameters.WorkArea.Height - 32);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = !corner;
        ShowActivated = !corner;
        Topmost = corner;
        ThemeMode = Theme.IsLight ? ThemeMode.Light : ThemeMode.Dark;
        Background = Theme.Pick("#1C1C1E", "#FFFFFF");
        Foreground = _ink;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        WindowStartupLocation = corner ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
        SourceInitialized += (_, _) => Native.RoundCorners(new WindowInteropHelper(this).Handle);
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

        var root = new DockPanel { Margin = new Thickness(22, 20, 22, 18), RenderTransform = new TranslateTransform() };
        var logo = new LogoFace { Width = 46, Height = 46, Margin = new Thickness(0, 0, 14, 0) };
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        names.Children.Add(new TextBlock { Text = offer != null ? $"У вас зараз {Updater.Current}" : parts.FirstOrDefault()?.Date is { Length: > 0 } date ? date : "Що змінилося", FontSize = 12, Foreground = _muted, Margin = new Thickness(0, 2, 0, 0) });
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(logo);
        head.Children.Add(names);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var status = new TextBlock { FontSize = 12, Foreground = _muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var close = new Button { Content = offer != null ? "Пізніше" : "Зрозуміло", Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);
        if (offer != null)
        {
            var install = new Button { Content = "Оновити", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(8, 0, 0, 0), Background = Accent, Foreground = Brushes.White };
            install.Click += async (_, _) =>
            {
                install.IsEnabled = false;
                status.Text = "Завантажую. Потім ORBIT перезапуститься сам.";
                if (await ((App)Application.Current).InstallUpdateAsync()) return;
                status.Text = "Не вдалося завантажити. Спробуйте пізніше.";
                install.IsEnabled = true;
            };
            buttons.Children.Add(install);
        }
        else (close.Background, close.Foreground) = (Accent, Brushes.White);
        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        foot.Children.Add(buttons);
        foot.Children.Add(status);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        foreach (var part in parts)
        {
            if (parts.Count > 1) list.Children.Add(new TextBlock { Text = $"Версія {part.Version}", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 0) });
            foreach (var kind in part.Items.GroupBy(i => i.Kind)) AddKind(list, kind.Key, kind.Select(i => i.Text));
        }
        if (parts.Count == 0) list.Children.Add(new TextBlock { Text = "Опис змін не завантажився.", FontSize = 13, Foreground = _soft, Margin = new Thickness(0, 10, 0, 0) });
        if (offer != null && Uri.TryCreate(offer.PageUrl, UriKind.Absolute, out var page) && page is { Scheme: "https", Host: "github.com" })
        {
            var link = new TextBlock { Text = "Сторінка версії на GitHub", FontSize = 12, Foreground = Accent, Cursor = Cursors.Hand, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
            link.MouseLeftButtonDown += (_, e) => { e.Handled = true; Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true }); };
            list.Children.Add(link);
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = root;

        Loaded += (_, _) =>
        {
            if (corner) (Left, Top) = (SystemParameters.WorkArea.Right - ActualWidth - 16, SystemParameters.WorkArea.Bottom - ActualHeight - 16);
            logo.Poke(click: true);
            if (!SystemParameters.ClientAreaAnimation) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            root.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        };
    }

    void AddKind(StackPanel list, string kind, IEnumerable<string> items)
    {
        var (icon, color) = kind switch { "Додано" => ("\uE710", "#30D158"), "Змінено" => ("\uE72C", "#0A84FF"), "Виправлено" => ("\uE73E", "#FF9F0A"), _ => ("\uE946", "#8E8E93") };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 2) };
        head.Children.Add(new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(6), Background = Theme.Brush(color), Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 11, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
        head.Children.Add(new TextBlock { Text = kind, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        list.Children.Add(head);
        foreach (var text in items)
        {
            var row = new TextBlock { FontSize = 13, LineHeight = 19, Foreground = _soft, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 5, 0, 0) };
            var bits = text.Split("**"); // непарні шматки — жирні
            for (var i = 0; i < bits.Length; i++) row.Inlines.Add(i % 2 == 1 ? new Run(bits[i]) { FontWeight = FontWeights.SemiBold, Foreground = _ink } : new Run(bits[i]));
            list.Children.Add(row);
        }
    }
}
