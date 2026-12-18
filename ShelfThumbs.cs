using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Musisland;

/// <summary>Мініатюри як у Провіднику (фото, відео, PDF, значки папок) через IShellItemImageFactory.</summary>
static class ShelfThumbs
{
    static readonly ConcurrentDictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Task<BitmapSource?> GetAsync(string path, int px) =>
        Cache.TryGetValue(path, out var hit) ? Task.FromResult(hit)
            : Task.Run(() => Cache[path] = Get(path, px)); // у фоні: Shell може довго читати велике відео

    // shortcut: кеш не очищується, поки працює застосунок; при сотнях файлів — обмежити розмір
    public static BitmapSource? Get(string path, int px)
    {
        IntPtr hbm = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
            if (factory.GetImage(new SIZE { cx = px, cy = px }, 0, out hbm) != 0 || hbm == IntPtr.Zero) return null;
            return FromHBitmap(hbm);
        }
        catch (Exception) { return null; } // файл зник або Shell не впорався — покажемо значок-заглушку
        finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); }
    }

    /// <summary>Imaging.CreateBitmapSourceFromHBitmap губить прозорість (чорний фон у значків) — читаємо пікселі самі.</summary>
    static BitmapSource? FromHBitmap(IntPtr hbm)
    {
        if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) return null;
        var stride = bm.bmWidthBytes;
        var pixels = new byte[stride * bm.bmHeight];
        Marshal.Copy(bm.bmBits, pixels, 0, pixels.Length);
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length && !hasAlpha; i += 4) hasAlpha = pixels[i] != 0;
        // Рядки вже йдуть згори вниз (перевірено тестом tests/ShelfCheck)
        var src = BitmapSource.Create(bm.bmWidth, bm.bmHeight, 96, 96, hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, stride);
        src.Freeze();
        return src;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAP bm);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
}
