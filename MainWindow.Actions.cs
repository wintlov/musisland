using System.IO;
using System.Windows;
using System.Windows.Controls;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

namespace Musisland;

/// <summary>ORBIT Quick Actions у меню полиці. Оригінали не змінюються; результати з'являються на полиці.</summary>
public partial class MainWindow
{
    bool _actionRunning;

    /// <summary>Пункти швидких дій для плитки (файл або стос) — лише ті, що мають сенс для цих файлів.</summary>
    void AddQuickActions(ContextMenu menu, List<ShelfItem> items)
    {
        if (!Settings.Current.QuickActions) return;
        var paths = items.Where(i => i.Exists).Select(i => i.Path).ToList();
        if (paths.Count == 0) return;
        var images = paths.Where(QuickActions.IsImage).ToList();
        var files = paths.Where(File.Exists).ToList();
        void Add(string header, string icon, Action action)
        {
            var mi = new MenuItem { Header = header, Tag = icon };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());
        Add(paths.Count > 1 ? $"Стиснути в ZIP ({paths.Count})" : "Стиснути в ZIP", "\uF012", () => Run("Стискаю в ZIP…", () => [QuickActions.Zip(paths, OutDir(paths[0]))]));
        if (images.Count > 0)
        {
            var n = images.Count > 1 ? $" ({images.Count})" : "";
            Add("Зменшити фото" + n, "\uE740", () => Run("Зменшую…", () => images.Select(p => QuickActions.Shrink(p, OutDir(p))).ToList()));
            if (images.Any(p => !Path.GetExtension(p).Equals(".jpg", StringComparison.OrdinalIgnoreCase) && !Path.GetExtension(p).Equals(".jpeg", StringComparison.OrdinalIgnoreCase)))
                Add("Конвертувати в JPG" + n, "\uE8AB", () => Run("Конвертую…", () => images.Select(p => QuickActions.ConvertImage(p, QuickActions.ImageFormat.Jpg, OutDir(p), "")).ToList()));
            if (images.Any(p => !Path.GetExtension(p).Equals(".png", StringComparison.OrdinalIgnoreCase)))
                Add("Конвертувати в PNG" + n, "\uE8AB", () => Run("Конвертую…", () => images.Select(p => QuickActions.ConvertImage(p, QuickActions.ImageFormat.Png, OutDir(p), "")).ToList()));
            Add("Прибрати метадані (GPS, камера)" + n, "\uE72E", () => Run("Прибираю метадані…", () => images.Select(p => QuickActions.StripMetadata(p, OutDir(p))).ToList()));
            if (images.Count == 1) Add("Розпізнати текст", "\uE8D3", () => _ = RecognizeTextAsync(images[0]));
        }
        if (files.Count > 0) Add(files.Count > 1 ? $"Перейменувати {files.Count} файли…" : "Перейменувати…", "\uE8AC", () => Rename(files));
    }

    /// <summary>Куди класти результат: поруч з оригіналом або в папку ORBIT; якщо в папку оригіналу не можна писати — теж ORBIT.</summary>
    static string OutDir(string original)
    {
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ORBIT");
        var dir = Settings.Current.QuickActionsNextToOriginal ? Path.GetDirectoryName(original.TrimEnd('\\')) ?? fallback : fallback;
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".orbit-{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return dir;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    /// <summary>Виконати дію у фоні; результати — на полицю окремим стосом; помилка — коротко в заголовку полиці.</summary>
    async void Run(string busy, Func<List<string>> action)
    {
        if (_actionRunning) { ShelfSay("Зачекайте — попередня дія ще триває"); return; }
        _actionRunning = true;
        ShelfSay(busy);
        _shelfStatusTimer.Stop(); // поки працюємо, напис не зникає
        try
        {
            var results = await Task.Run(action);
            var size = results.Where(File.Exists).Sum(f => new FileInfo(f).Length);
            _shelf.Add(results);
            ShelfSay(results.Count == 1 ? $"Готово: {Path.GetFileName(results[0])} · {Mb(size)}" : $"Готово: {results.Count} файли · {Mb(size)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or InvalidOperationException)
        {
            ShelfSay(e is NotSupportedException or FileFormatException ? "Цей формат Windows не відкриває" : $"Не вдалося: {e.Message}");
        }
        finally { _actionRunning = false; }
    }

    // ---------- OCR (вбудований рушій Windows, локально) ----------

    async Task RecognizeTextAsync(string path)
    {
        ShelfSay("Розпізнаю текст…");
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages()
                ?? (OcrEngine.AvailableRecognizerLanguages.FirstOrDefault() is { } lang ? OcrEngine.TryCreateFromLanguage(lang) : null);
            if (engine == null) { ShelfSay("Немає мовного пакета для розпізнавання (Параметри → Мова)"); return; }
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if (Math.Max(decoder.PixelWidth, decoder.PixelHeight) > OcrEngine.MaxImageDimension) { ShelfSay("Зображення завелике для розпізнавання"); return; }
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            var result = await engine.RecognizeAsync(bitmap);
            var text = string.Join(Environment.NewLine, result.Lines.Select(l => l.Text));
            if (text.Length == 0) { ShelfSay("Тексту не знайдено"); return; }
            if (TrySetClipboard(() => Clipboard.SetText(text))) ShelfSay($"Текст скопійовано · {text.Length} символів · {engine.RecognizerLanguage.DisplayName}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            ShelfSay("Не вдалося розпізнати це зображення");
        }
    }

    // ---------- перейменування й сортування: лише з переглядом ----------

    void Rename(List<string> files)
    {
        var start = files.Count == 1 ? Path.GetFileNameWithoutExtension(files[0]) : "Файл";
        var dlg = new PlanWindow(files.Count == 1 ? "Перейменувати файл" : $"Перейменувати {files.Count} файли",
            "Файли лишаться у своїх папках. Перегляньте, що зміниться, і натисніть «Виконати».",
            pattern => string.IsNullOrWhiteSpace(pattern) ? [] : QuickActions.PlanRename(files, pattern), start);
        ShowPlan(dlg, "Перейменовано");
    }

    void SortReceived()
    {
        if (!Directory.Exists(SaveDir)) { ShelfSay("Папка для отриманих ще порожня"); return; }
        var dlg = new PlanWindow("Сортувати отримані файли",
            $"Файли з «{SaveDir}» розкладуться по папках Фото, Відео, Документи, Аудіо, Архіви, Інше.",
            _ => QuickActions.PlanSort(SaveDir), null);
        ShowPlan(dlg, "Розкладено");
    }

    void ShowPlan(PlanWindow dlg, string doneWord)
    {
        _menuOpen = true; // діалог — окреме вікно: островок не згортаємо
        try { dlg.ShowDialog(); }
        finally { _menuOpen = false; }
        if (dlg.Done.Count == 0) return;
        _shelf.Relink(dlg.Done.Select(m => (m.From, m.To))); // плитки полиці йдуть за файлами на нове місце
        ShelfSay($"{doneWord}: {dlg.Done.Count}");
    }
}
