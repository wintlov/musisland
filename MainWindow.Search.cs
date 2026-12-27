using System.IO;
using System.Runtime.InteropServices;

namespace Musisland;

public sealed record OrbitAction(string Name, string Words, string Icon, Action Run);

/// <summary>Швидкий пошук (Alt+пробіл). Поки вимкнено — ні списку файлів, ні вікна, ні спостерігачів за дисками.</summary>
public partial class MainWindow
{
    SearchWindow? _searchWindow;
    SearchApps? _searchApps;
    FileIndex? _files;
    Dictionary<string, int> _searchUsed = [];
    static string FilesSaved => Path.Combine(Settings.Folder, "files.bin");
    static string SearchUsedFile => Path.Combine(Settings.Folder, "search.json");

    internal SearchApps Apps => _searchApps!;
    internal FileIndex? Files => _files;

    /// <summary>Після запуску й кожної зміни налаштувань.</summary>
    void ApplySearchSetting()
    {
        var s = Settings.Current;
        if (s.Search && _searchApps == null)
        {
            _searchUsed = SafeJson.Read<Dictionary<string, int>>(SearchUsedFile) ?? [];
            _searchApps = new SearchApps();
            _searchApps.Refresh();
        }
        else if (!s.Search && _searchApps != null)
        {
            _searchApps = null;
            _searchWindow?.Close();
            _searchWindow = null;
            _searchUsed = [];
            Forget(SearchUsedFile, SafeJson.BackupOf(SearchUsedFile)); // що відкривали — теж слід: вимкнули пошук, прибираємо
        }
        if (s.Search && s.SearchFiles) _files ??= new FileIndex(saved: FilesSaved);
        else if (_files != null)
        {
            _files.Dispose();
            _files = null;
            _calm = 0;
            Forget(FilesSaved);
        }
    }

    static void Forget(params string[] files)
    {
        foreach (var f in files) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void ShowSearch()
    {
        if (!Settings.Current.Search || _searchApps == null) return;
        if (_searchWindow is { IsVisible: true }) { _searchWindow.Leave(); return; } // повторне натискання — сховати
        if (_searchWindow is { } old && old.Skin != SearchWindow.SkinNow) { old.Close(); _searchWindow = null; } // тема чи вигляд змінились
        _searchApps.Refresh();
        Native.MaskModifiers(); // відпущений Alt інакше відкрив би меню вікна й забрав набір
        (_searchWindow ??= new SearchWindow(this)).Open(GetForegroundWindow());
    }

    /// <summary>Чим частіше відкривають, тим вище.</summary>
    internal int SearchBonus(string key) => _searchUsed.TryGetValue(key.ToLowerInvariant(), out var n) ? Math.Min(45, 12 + n * 6) : 0;

    internal void SearchUsed(string key)
    {
        key = key.ToLowerInvariant();
        _searchUsed = new(_searchUsed) { [key] = _searchUsed.GetValueOrDefault(key) + 1 }; // нова копія: пошук читає її з іншого потоку
        if (_searchUsed.Count > 300) _searchUsed = _searchUsed.OrderByDescending(p => p.Key == key ? int.MaxValue : p.Value).Take(200).ToDictionary();
        try { SafeJson.Write(SearchUsedFile, _searchUsed); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Дії ORBIT, доступні зараз: вимкнених функцій тут немає.</summary>
    internal List<OrbitAction> OrbitActions(string query)
    {
        var s = Settings.Current;
        var list = new List<OrbitAction>
        {
            new("Пауза / грати", "музика пауза грати play pause", "\uE768", () => _ = MediaCommand(HotkeyAction.PlayPause)),
            new("Наступний трек", "музика далі next", "\uE893", () => _ = MediaCommand(HotkeyAction.Next)),
            new("Попередній трек", "музика назад prev", "\uE892", () => _ = MediaCommand(HotkeyAction.Prev)),
            new("Текст пісні", "слова lyrics караоке", "\uE8BD", OpenLyricsWindow),
            new("Налаштування ORBIT", "settings параметри orbit", "\uE713", () => ((App)System.Windows.Application.Current).ShowSettings()),
        };
        if (s.Island) list.Add(new("Показати або сховати острівець", "острівець orbit", "\uE7F4", ToggleByUser));
        if (s.Shots) list.Add(new("Знімок екрана", "скріншот скриншот screenshot print screen", "\uE7A8", ShotLater));
        if (s.Island && s.IslandMode) list.Add(new("Острівець ↔ смужка", "моноброва смужка", "\uE73F", ToggleStrip));
        if (s.ClipboardWindow) list.Add(new("Буфер обміну", "clipboard історія", "\uE77F", ShowClipboardWindow));
        if (s.WidgetsOn && s.WidgetTimer)
        {
            var minutes = int.TryParse(string.Concat(query.Where(char.IsAsciiDigit)), out var n) && n is > 0 and <= 600 ? n : 25;
            list.Add(new($"Таймер на {minutes} хв", $"timer {minutes}", "\uE916", () => StartTimer(minutes)));
        }
        return list;
    }

    internal void SearchToShelf(string path) => _shelf.Add([path]);

    internal void SearchCopy(string path)
    {
        try { System.Windows.Clipboard.SetFileDropList([path]); } catch (COMException) { } // буфер на мить зайнятий іншою програмою
    }
}
