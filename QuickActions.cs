using System.IO;
using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Musisland;

/// <summary>
/// ORBIT Quick Actions. Головне правило: оригінал ніколи не змінюється і не перезаписується —
/// результат завжди новий файл з унікальним ім'ям. Перейменування й сортування переміщують файли,
/// тому вони спершу будують план (Plan*), який людина бачить і підтверджує, а потім Apply.
/// </summary>
public static class QuickActions
{
    static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif", ".jxr", ".ico" };

    public static bool IsImage(string path) => File.Exists(path) && ImageExt.Contains(Path.GetExtension(path));

    /// <summary>Вільне ім'я: «назва.ext» → «назва (1).ext» → … Існуючий файл ніколи не перезаписується.</summary>
    public static string UniquePath(string dir, string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 0; ; i++)
        {
            var p = Path.Combine(dir, i == 0 ? fileName : $"{stem} ({i}){ext}");
            if (!File.Exists(p) && !Directory.Exists(p)) return p;
        }
    }

    /// <summary>Записати результат через тимчасовий файл і перемістити на вільне ім'я (без перезапису навіть у гонці).</summary>
    static string Commit(string temp, string dir, string fileName)
    {
        for (var attempt = 0; ; attempt++)
        {
            var target = UniquePath(dir, fileName);
            try { File.Move(temp, target, overwrite: false); return target; }
            catch (IOException) when (attempt < 20 && File.Exists(target)) { } // хтось встиг зайняти ім'я
        }
    }

    // ---------- ZIP ----------

    /// <summary>Стиснути файли й папки в один ZIP поруч (або в outDir).</summary>
    public static string Zip(IReadOnlyList<string> paths, string outDir)
    {
        var existing = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existing.Count == 0) throw new FileNotFoundException("Немає файлів");
        var name = existing.Count == 1 ? Path.GetFileNameWithoutExtension(existing[0].TrimEnd('\\')) + ".zip" : $"Архів {DateTime.Now:yyyy-MM-dd HH-mm}.zip";
        var temp = Path.Combine(outDir, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
                foreach (var p in existing)
                {
                    if (File.Exists(p)) zip.CreateEntryFromFile(p, Path.GetFileName(p), CompressionLevel.Optimal);
                    else
                    {
                        var root = Path.GetDirectoryName(Path.GetFullPath(p).TrimEnd('\\'))!;
                        foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                            zip.CreateEntryFromFile(f, Path.GetRelativePath(root, f).Replace('\\', '/'), CompressionLevel.Optimal);
                    }
                }
            return Commit(temp, outDir, name);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // ---------- картинки ----------

    public enum ImageFormat { Jpg, Png }

    /// <summary>
    /// Перекодувати картинку в новий файл: формат, якість JPEG, найбільша сторона (зменшення), без метаданих.
    /// Метадані (GPS, модель камери, дата) не переносяться ніколи — новий файл містить лише пікселі.
    /// </summary>
    public static string ConvertImage(string path, ImageFormat format, string outDir, string suffix, int jpegQuality = 92, int maxSide = 0)
    {
        BitmapSource frame;
        using (var fs = File.OpenRead(path))
        {
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            frame = dec.Frames[0];
            frame = ApplyOrientation(frame, dec.Frames[0].Metadata as BitmapMetadata); // фото з телефона не «ляже на бік» без метаданих
        }
        if (maxSide > 0 && Math.Max(frame.PixelWidth, frame.PixelHeight) > maxSide)
        {
            var k = (double)maxSide / Math.Max(frame.PixelWidth, frame.PixelHeight);
            frame = new TransformedBitmap(frame, new ScaleTransform(k, k));
        }
        if (format == ImageFormat.Jpg && frame.Format != PixelFormats.Bgr24 && frame.Format != PixelFormats.Bgr32)
            frame = Flatten(frame); // у JPEG немає прозорості — кладемо на білий фон, а не на чорний
        BitmapEncoder enc = format == ImageFormat.Jpg ? new JpegBitmapEncoder { QualityLevel = Math.Clamp(jpegQuality, 1, 100) } : new PngBitmapEncoder();
        // Лише пікселі: BitmapFrame.Create(кадр із файла) переносить і метадані (перевірено тестом), тому копіюємо в новий растр
        var pixels = new WriteableBitmap(frame);
        pixels.Freeze();
        enc.Frames.Add(BitmapFrame.Create(pixels));
        var ext = format == ImageFormat.Jpg ? ".jpg" : ".png";
        var temp = Path.Combine(outDir, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var outFs = File.Create(temp)) enc.Save(outFs);
            return Commit(temp, outDir, Path.GetFileNameWithoutExtension(path) + suffix + ext);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>Прибрати метадані, зберігши формат (PNG лишається PNG без втрат; решта — JPEG найвищої якості).</summary>
    public static string StripMetadata(string path, string outDir) =>
        ConvertImage(path, Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) ? ImageFormat.Png : ImageFormat.Jpg, outDir, " (без метаданих)", jpegQuality: 95);

    /// <summary>Зменшити фото: найбільша сторона 2048 px, JPEG 82%.</summary>
    public static string Shrink(string path, string outDir) => ConvertImage(path, ImageFormat.Jpg, outDir, " (зменшено)", jpegQuality: 82, maxSide: 2048);

    static BitmapSource Flatten(BitmapSource src)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, src.PixelWidth, src.PixelHeight));
            dc.DrawImage(src, new System.Windows.Rect(0, 0, src.PixelWidth, src.PixelHeight));
        }
        var rtb = new RenderTargetBitmap(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(v);
        return new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0);
    }

    static BitmapSource ApplyOrientation(BitmapSource src, BitmapMetadata? meta)
    {
        object? o = null;
        try { o = meta?.GetQuery("/app1/ifd/{ushort=274}"); } catch (Exception) { } // не всі формати мають EXIF
        var angle = o is ushort v ? v switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0;
        return angle == 0 ? src : new TransformedBitmap(src, new RotateTransform(angle));
    }

    // ---------- плани переміщення (людина бачить і підтверджує) ----------

    public sealed record Move(string From, string To);

    /// <summary>План перейменування: «Шаблон 1.ext», «Шаблон 2.ext»… Цілі не збігаються між собою й з існуючими файлами.</summary>
    public static List<Move> PlanRename(IReadOnlyList<string> files, string pattern)
    {
        pattern = string.Join("_", pattern.Trim().Split(Path.GetInvalidFileNameChars()));
        var plan = new List<Move>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var n = 1;
        var single = files.Count(File.Exists) == 1;
        foreach (var f in files.Where(File.Exists))
        {
            var dir = Path.GetDirectoryName(f)!;
            var ext = Path.GetExtension(f);
            string target;
            var k = 0;
            // Один файл: «Шаблон», «Шаблон (1)»…; кілька: «Шаблон 1», «Шаблон 2»… (зайняті номери пропускаються)
            do target = Path.Combine(dir, (single ? (k++ == 0 ? pattern : $"{pattern} ({k - 1})") : $"{pattern} {n++}") + ext);
            while ((File.Exists(target) && !string.Equals(target, f, StringComparison.OrdinalIgnoreCase)) || !taken.Add(target));
            if (!string.Equals(target, f, StringComparison.OrdinalIgnoreCase)) plan.Add(new Move(f, target));
        }
        return plan;
    }

    static string Category(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".png" or ".heic" or ".heif" or ".gif" or ".webp" or ".bmp" or ".tif" or ".tiff" or ".dng" => "Фото",
        ".mov" or ".mp4" or ".m4v" or ".avi" or ".mkv" or ".webm" => "Відео",
        ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".rtf" or ".odt" or ".pages" or ".key" or ".numbers" => "Документи",
        ".mp3" or ".m4a" or ".wav" or ".flac" or ".aac" or ".ogg" => "Аудіо",
        ".zip" or ".rar" or ".7z" => "Архіви",
        _ => "Інше",
    };

    /// <summary>План сортування папки: файли верхнього рівня — у підпапки Фото / Відео / Документи / Аудіо / Архіви / Інше.</summary>
    public static List<Move> PlanSort(string dir)
    {
        var plan = new List<Move>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(dir).Where(f => !Path.GetFileName(f).StartsWith('.')).OrderBy(f => f))
        {
            var sub = Path.Combine(dir, Category(Path.GetExtension(f)));
            var name = Path.GetFileName(f);
            var stem = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            string target;
            var i = 0;
            do target = Path.Combine(sub, i++ == 0 ? name : $"{stem} ({i - 1}){ext}");
            while (File.Exists(target) || !taken.Add(target));
            plan.Add(new Move(f, target));
        }
        return plan;
    }

    /// <summary>Виконати план. Ніколи не перезаписує: зайняту за цей час ціль пропускає. Повертає виконані переміщення.</summary>
    public static List<Move> Apply(IEnumerable<Move> plan)
    {
        var done = new List<Move>();
        foreach (var m in plan)
        {
            try
            {
                if (!File.Exists(m.From) || File.Exists(m.To)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(m.To)!);
                File.Move(m.From, m.To, overwrite: false);
                done.Add(m);
            }
            catch (IOException) { } // файл зайнятий іншою програмою — лишаємо на місці
            catch (UnauthorizedAccessException) { }
        }
        return done;
    }
}
