using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace Musisland;

/// <summary>Меню значка біля годинника. Створюється щоразу наново: тема й пункти завжди свіжі.</summary>
public partial class TrayMenu : ContextMenu
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    public TrayMenu()
    {
        InitializeComponent();
        (Resources["MenuBack"], Resources["MenuInk"], Resources["MenuDim"]) = (Theme.Pick("#FA1C1C1E", "#FCFFFFFF"), Theme.Ink(0xF2), Theme.Ink(0x80));
        (Resources["MenuLine"], Resources["MenuHover"]) = (Theme.Ink(0x24), Theme.Ink(0x17));
        Placement = PlacementMode.MousePoint;
        // Без цього клік повз меню його не закриває: значок біля годинника фокусу нам не дає
        Opened += (_, _) => { if (PresentationSource.FromVisual(this) is HwndSource s) SetForegroundWindow(s.Handle); };
    }

    public MenuItem Add(string text, string icon, string color, Action click, string keys = "")
    {
        var item = new MenuItem { Header = text, InputGestureText = Hotkeys.Spoken(keys) };
        Row.SetIcon(item, icon);
        Row.SetIconBrush(item, Theme.Brush(color));
        item.Click += (_, _) => click();
        Items.Add(item);
        return item;
    }
}
