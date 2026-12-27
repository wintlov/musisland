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
            catch (Exception) { } // чужі розширення Shell можуть кинути будь-що, а виняток у цьому потоці закрив би програму; спробуємо наступного разу
            finally { _busy = 0; }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "SearchApps" };
        t.SetApartmentState(ApartmentState.STA); // Shell вимагає
        t.Start();
    }

    /// <summary>Без dynamic: він кешує об'єкти Shell від потоку, якого вже немає, і наступне читання падає.</summary>
    public static AppEntry[] Read()
    {
        SHCreateItemFromParsingName("shell:AppsFolder", 0, typeof(IShellItem).GUID, out var folder);
        folder.BindToHandler(0, new Guid("94f60519-2850-4924-aa5a-d15e84868039") /* BHID_EnumItems */, typeof(IEnumShellItems).GUID, out var items);
        var list = new List<AppEntry>();
        while (items.Next(1, out var i, out var got) == 0 && got == 1)
        {
            if (i.GetDisplayName(0, out var name) == 0 && i.GetDisplayName(0x80018001 /* назва всередині папки, тобто Id */, out var id) == 0 && name.Length > 0) list.Add(new(name, id));
            Marshal.ReleaseComObject(i);
        }
        return [.. list];
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(nint pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid what, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IEnumShellItems items);
        void GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumShellItems { [PreserveSig] int Next(uint count, out IShellItem item, out uint got); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, nint pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem item);

    static readonly string[] Leave = ["uninstall", "удалить", "удаление", "видалити", "деинсталл"];

    /// <summary>Оцінка для запиту. Id дає англійську назву: «notepad» знаходить «Блокнот».</summary>
    public static int Score(AppEntry a, string query)
    {
        var score = SearchMath.Match(a.Name, query);
        if (score == 0 && query.Length > 2 && a.Id.Contains(query, StringComparison.OrdinalIgnoreCase)) score = 45;
        return score > 0 && Leave.Any(w => a.Name.Contains(w, StringComparison.OrdinalIgnoreCase)) ? Math.Max(1, score - 60) : score;
    }
}
