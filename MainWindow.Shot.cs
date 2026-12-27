using System.ComponentModel;
using System.IO;
using System.Windows.Media.Imaging;
using Screen = System.Windows.Forms.Screen;

namespace Musisland;

/// <summary>Знімок ділянки екрана (Print Screen). Екран завмирає: на кожному моніторі своє вікно зі щойно знятою картинкою.</summary>
public partial class MainWindow
{
    readonly List<ShotWindow> _shots = [];

    public void ShowShot()
    {
        if (!Settings.Current.Shots) return;
        if (_shots.Count > 0) { CloseShots(); return; } // повторне натискання — передумали
        try
        {
            // Спершу зняти всі монітори, а вже тоді показувати вікна — інакше вони потрапили б у кадр
            var ready = Screen.AllScreens.Select(s => (Screen: s, Image: ShotWindow.Grab(s.Bounds))).ToList();
            foreach (var (screen, image) in ready) _shots.Add(new ShotWindow(this, screen, image));
        }
        catch (Win32Exception) { _shots.Clear(); System.Media.SystemSounds.Beep.Play(); return; } // заблокований екран знімати не можна
        var here = Screen.FromPoint(System.Windows.Forms.Cursor.Position).DeviceName;
        foreach (var w in _shots.OrderBy(w => w.Device == here)) w.Open(first: w.Device == here); // останнім — те, що отримає клавіатуру
    }

    /// <summary>З пошуку: його вікно має встигнути зникнути, щоб не потрапити в кадр.</summary>
    async void ShotLater() { await Task.Delay(180); ShowShot(); }

    internal void CloseShots()
    {
        var all = _shots.ToArray();
        _shots.Clear();
        foreach (var w in all) w.Close();
        if (all.Length > 0) _ = CleanShots();
    }

    /// <summary>Знімок усіх моніторів — десятки мегабайтів поза .NET, сам він їх не квапиться віддавати.</summary>
    async Task CleanShots()
    {
        await Task.Delay(2000);
        if (_shots.Count == 0) await Rest();
    }

    /// <summary>Ділянка лише одна: почали на іншому моніторі — тут знімаємо.</summary>
    internal void ShotStarted(ShotWindow by) { foreach (var w in _shots) if (w != by) w.Clear(); }

    /// <summary>Полиця тримає файли, тож знімок спершу стає файлом.</summary>
    internal bool ShotToShelf(BitmapSource image)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ORBIT");
        var file = Path.Combine(dir, ShotMath.FileName(DateTime.Now));
        try { Directory.CreateDirectory(dir); ShotWindow.Write(image, file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        _shelf.Add([file]);
        return true;
    }
}
