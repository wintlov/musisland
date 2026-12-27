using System.Runtime.InteropServices;

namespace Musisland;

public sealed record AppEntry(string Name, string Id);

/// <summary>Застосунки з меню «Пуск» (і звичайні, і з Microsoft Store) — той самий список, що в системній папці «Програми».</summary>
sealed class SearchApps
{
    volatile AppEntry[] _all = [];
    long _read = -1;
    int _busy;

    public AppEntry[] All => _all;

    /// <summary>Перечитати у фоні, якщо минуло понад 5 хвилин: могли щось установити.</summary>
    public void Refresh()
    {
        if (_read >= 0 && Environment.TickCount64 - _read < 300_000 || Interlocked.Exchange(ref _busy, 1) == 1) return;
        var t = new Thread(() =>
        {
            try { _all = Read(); _read = Environment.TickCount64; }
            catch (Exception e) when (e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { } // Провідник саме перезапускається — спробуємо наступного разу
            finally { _busy = 0; }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "SearchApps" };
        t.SetApartmentState(ApartmentState.STA); // Shell вимагає
        t.Start();
    }

    static AppEntry[] Read()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var list = new List<AppEntry>();
        foreach (var i in shell.NameSpace("shell:AppsFolder").Items()) list.Add(new((string)i.Name, (string)i.Path));
        return [.. list.Where(a => a.Name.Length > 0)];
    }

    static readonly string[] Leave = ["uninstall", "удалить", "удаление", "видалити", "деинсталл"];

    /// <summary>Оцінка для запиту. Id дає англійську назву: «notepad» знаходить «Блокнот».</summary>
    public static int Score(AppEntry a, string query)
    {
        var score = SearchMath.Match(a.Name, query);
        if (score == 0 && query.Length > 2 && a.Id.Contains(query, StringComparison.OrdinalIgnoreCase)) score = 45;
        return score > 0 && Leave.Any(w => a.Name.Contains(w, StringComparison.OrdinalIgnoreCase)) ? Math.Max(1, score - 60) : score;
    }
}
