using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Musisland;

/// <summary>
/// Позначені записи буфера: номер на значку показує, яким за порядком запис вставиться.
/// Почати можна кліком по значку, Ctrl+клік або пробілом у вікні; далі звичайний клік додає й прибирає, Shift+клік бере всі до цього.
/// </summary>
sealed class ClipMarks(Action changed)
{
    readonly Dictionary<ClipItem, (Border Badge, Border Row)> _badges = [];
    static readonly Brush Blue = Frozen("#0A84FF"), Empty = Frozen("#80000000");
    ClipItem? _last;

    public List<ClipItem> Items { get; } = [];
    static bool On => Settings.Current.ClipMulti;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0; // вікна без фокуса, тож Keyboard.Modifiers про це не знає

    public void Clear()
    {
        if (Items.Count == 0) return;
        Items.Clear();
        Paint();
    }

    public void Toggle(ClipItem item)
    {
        if (!On) return;
        if (!Items.Remove(item)) Items.Add(item);
        _last = item;
        Paint();
    }

    /// <summary>Клік по рядку. false — звичайний клік: вставити один запис.</summary>
    public bool Click(ClipItem item, List<ClipItem> shown)
    {
        if (!On) return false;
        if (Held(0x10) && Items.Count > 0 && _last != null && shown.IndexOf(_last) is >= 0 and var from)
        {
            var to = shown.IndexOf(item);
            for (var i = from; ; i += Math.Sign(to - from))
            {
                if (!Items.Contains(shown[i])) Items.Add(shown[i]);
                if (i == to) break;
            }
            _last = item;
            Paint();
            return true;
        }
        if (Items.Count == 0 && !Held(0x11) && !Held(0x10)) return false;
        Toggle(item);
        return true;
    }

    /// <summary>Перед перебудовою списку: забути старі рядки й записи, яких уже немає.</summary>
    public void Rebuild(List<ClipItem> alive)
    {
        _badges.Clear();
        if (!On) Items.Clear();
        else Items.RemoveAll(i => !alive.Contains(i));
    }

    /// <summary>Номер на куті значка. Сам значок (перша колонка рядка) стає кнопкою «позначити».</summary>
    public void Attach(Grid grid, Border row, ClipItem item)
    {
        if (!On) return;
        var badge = new Border
        {
            Width = 17, Height = 17, CornerRadius = new CornerRadius(8.5), BorderBrush = Brushes.White, BorderThickness = new Thickness(1.3),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(19, 0, 0, -3),
            Child = new TextBlock { FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var spot = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        spot.Children.Add(badge);
        spot.MouseLeftButtonUp += (_, e) => { if (Held(0x10)) return; e.Handled = true; Toggle(item); };
        grid.Children.Add(spot);
        _badges[item] = (badge, row);
        row.MouseEnter += (_, _) => Show(item, badge, over: true);
        row.MouseLeave += (_, _) => Show(item, badge, over: false);
        Show(item, badge, over: false);
    }

    void Show(ClipItem item, Border badge, bool over)
    {
        var n = Items.IndexOf(item) + 1;
        badge.Visibility = n > 0 || over || Items.Count > 0 ? Visibility.Visible : Visibility.Hidden;
        badge.Background = n > 0 ? Blue : Empty;
        ((TextBlock)badge.Child).Text = n > 0 ? n.ToString() : "";
    }

    void Paint()
    {
        foreach (var (item, (badge, row)) in _badges) Show(item, badge, row.IsMouseOver);
        changed();
    }

    static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFrom(hex)!; b.Freeze(); return b; }

    /// <summary>Панель «Вибрано N · Скасувати · Вставити N».</summary>
    public UIElement Bar(Brush ink, Brush soft, Action paste)
    {
        FrameworkElement Button(string text, Brush back, Brush fore, Action action)
        {
            var b = new Border { Background = back, CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 3, 11, 4), Margin = new Thickness(6, 0, 0, 0), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, Foreground = fore, FontSize = 11.5, FontWeight = FontWeights.SemiBold } };
            b.MouseLeftButtonDown += (_, e) => e.Handled = true;
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; action(); };
            return b;
        }
        var bar = new DockPanel { VerticalAlignment = VerticalAlignment.Center, LastChildFill = false };
        bar.Children.Add(new TextBlock { Text = $"Вибрано {Items.Count}", Foreground = ink, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        foreach (var b in new[] { Button($"Вставити {Items.Count}", Blue, Brushes.White, paste), Button("Скасувати", soft, ink, Clear) })
        {
            DockPanel.SetDock(b, Dock.Right);
            bar.Children.Add(b);
        }
        return bar;
    }
}
