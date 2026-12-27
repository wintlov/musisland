using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Musisland;

public enum ClipKind { Text, Link, Files, Image }

/// <summary>Запис історії буфера. Картинка лежить окремим зашифрованим файлом (Blob), файли — лише шляхами.</summary>
public sealed class ClipItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ClipKind Kind { get; set; }
    public string? Text { get; set; }
    public List<string>? Files { get; set; }
    public string? Blob { get; set; }
    public string? Hash { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Pinned { get; set; }
    /// <summary>У черзі на послідовне вставлення (гаряча клавіша вставляє найстаріший).</summary>
    public bool Queued { get; set; }
    public DateTime When { get; set; } = DateTime.Now;
    public string? Source { get; set; }

    [JsonIgnore]
    public string Preview => Kind switch
    {
        ClipKind.Files => Files is { Count: > 1 } f ? $"{Path.GetFileName(f[0])} і ще {f.Count - 1}" : Path.GetFileName(Files?.FirstOrDefault() ?? ""),
        ClipKind.Image => $"Зображення {Width}×{Height}",
        _ => (Text ?? "").ReplaceLineEndings(" ").Trim(),
    };

    /// <summary>Чи це той самий вміст (тоді запис піднімається нагору, а не дублюється).</summary>
    public bool SameAs(ClipItem o) => Kind == o.Kind && Kind switch
    {
        ClipKind.Image => Hash != null && Hash == o.Hash,
        ClipKind.Files => Files != null && o.Files != null && Files.SequenceEqual(o.Files, StringComparer.OrdinalIgnoreCase),
        _ => Text == o.Text,
    };
}

/// <summary>
/// Історія буфера обміну ORBIT. Усе на диску зашифровано DPAPI для поточного користувача Windows:
/// %APPDATA%\musisland\clipboard.bin і clips\*.bin (картинки). Очищення справді видаляє файли.
/// </summary>
public sealed class ClipStore
{
    public const int MaxItems = 200;
    public const int MaxTextChars = 100_000;
    readonly string _file, _blobDir;

    public List<ClipItem> Items { get; set; } = [];
    public event Action? Changed;

    public ClipStore(string folder)
    {
        _file = Path.Combine(folder, "clipboard.bin");
        _blobDir = Path.Combine(folder, "clips");
    }

    /// <summary>Додає запис нагору. Такий самий вміст не дублюється — піднімається існуючий запис.</summary>
    public ClipItem Add(ClipItem item)
    {
        if (item.Text is { Length: > MaxTextChars } t) item.Text = t[..MaxTextChars];
        var existing = Items.FirstOrDefault(i => i.SameAs(item));
        if (existing != null)
        {
            if (item.Blob != null && item.Blob != existing.Blob) DeleteBlob(item.Blob); // нова копія тієї ж картинки не потрібна
            Items.Remove(existing);
            existing.When = item.When;
            existing.Source = item.Source ?? existing.Source;
            item = existing;
        }
        Items.Insert(0, item);
        Prune(TimeSpan.Zero, DateTime.Now, notify: false);
        Changed?.Invoke();
        return item;
    }

    /// <summary>Прибирає незакріплене, старше за keep (Zero — без обмеження за часом), і все понад MaxItems.</summary>
    public int Prune(TimeSpan keep, DateTime now, bool notify = true)
    {
        var drop = Items.Where(i => !i.Pinned && keep > TimeSpan.Zero && now - i.When > keep).ToList();
        drop.AddRange(Items.Where(i => !i.Pinned).Skip(MaxItems).Except(drop));
        foreach (var i in drop) { Items.Remove(i); DeleteBlob(i.Blob); }
        if (drop.Count > 0 && notify) Changed?.Invoke();
        return drop.Count;
    }

    public IEnumerable<ClipItem> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return Items;
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Items.Where(i =>
        {
            var hay = i.Kind == ClipKind.Files ? string.Join(" ", i.Files ?? []) : i.Kind == ClipKind.Image ? i.Preview : i.Text ?? "";
            if (i.Source != null) hay += " " + i.Source;
            return words.All(w => hay.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        });
    }

    public void Remove(ClipItem item)
    {
        if (Items.Remove(item)) { DeleteBlob(item.Blob); Changed?.Invoke(); }
    }

    public void TogglePin(ClipItem item) { item.Pinned = !item.Pinned; Changed?.Invoke(); }

    public void ToggleQueue(ClipItem item) { item.Queued = !item.Queued; Changed?.Invoke(); }

    /// <summary>Найстаріший запис черги — він вставляється першим.</summary>
    public ClipItem? NextQueued() => Items.Where(i => i.Queued).OrderBy(i => i.When).FirstOrDefault();

    public void Touch(ClipItem item)
    {
        Items.Remove(item);
        item.When = DateTime.Now;
        Items.Insert(0, item);
        Changed?.Invoke();
    }

    /// <summary>Видаляє незакріплене (або все, якщо all) разом з файлами картинок. Повертає кількість.</summary>
    public int Clear(bool all = false)
    {
        var drop = Items.Where(i => all || !i.Pinned).ToList();
        foreach (var i in drop) { Items.Remove(i); DeleteBlob(i.Blob); }
        if (all && Directory.Exists(_blobDir))
            foreach (var f in Directory.GetFiles(_blobDir)) TryDelete(f); // і «загублені» файли, якщо такі є
        if (drop.Count > 0 || all) Changed?.Invoke();
        return drop.Count;
    }

    // ---------- зашифроване сховище ----------

    public string WriteBlob(byte[] data)
    {
        Directory.CreateDirectory(_blobDir);
        var name = Guid.NewGuid().ToString("N") + ".bin";
        File.WriteAllBytes(Path.Combine(_blobDir, name), ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
        return name;
    }

    public byte[]? ReadBlob(string? name)
    {
        if (name == null) return null;
        var path = Path.Combine(_blobDir, Path.GetFileName(name));
        byte[] data;
        try { data = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser); }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException) { return null; }
        var seen = Visible(data);
        if (seen != data) // знімок, збережений версією до 2.2, лагодимо й на диску
        {
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, ProtectedData.Protect(seen, null, DataProtectionScope.CurrentUser));
                File.Replace(tmp, path, null); // лише поверх наявного: запис могли вже видалити
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { TryDelete(tmp); }
        }
        return seen;
    }

    /// <summary>
    /// Програми (ShareX, «Ножиці») кладуть у буфер знімок із порожнім каналом прозорості, і WPF читає його як цілком прозорий.
    /// Якщо прозорий кожен піксель, канал зайвий — прибираємо його. Інакше повертає ті самі дані.
    /// </summary>
    public static BitmapSource Visible(BitmapSource image)
    {
        if (image.Format != PixelFormats.Bgra32) return image;
        var stride = image.PixelWidth * 4;
        var px = new byte[stride * image.PixelHeight];
        image.CopyPixels(px, stride, 0);
        for (var i = 3; i < px.Length; i += 4) if (px[i] != 0) return image;
        return BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Bgr32, null, px, stride);
    }

    public static byte[] Visible(byte[] png)
    {
        if (png.Length < 26 || png[0] != 0x89 || png[1] != 'P' || png[25] != 6) return png; // 6 — PNG із прозорістю; решту не розпаковуємо
        try
        {
            var frame = new PngBitmapDecoder(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            return Visible(frame) is var seen && seen == frame ? png : Encode(seen);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException) { return png; }
    }

    public static byte[] Encode(BitmapSource image)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Кілька записів на вставлення в найменшу кількість кроків: сусідні тексти — один текст, кожен із нового рядка; сусідні файли — один список.
    /// </summary>
    public static List<ClipItem> Merge(IEnumerable<ClipItem> items)
    {
        var steps = new List<ClipItem>();
        foreach (var i in items)
        {
            var kind = i.Kind == ClipKind.Link ? ClipKind.Text : i.Kind;
            if (kind != ClipKind.Image && steps.LastOrDefault() is { } last && last.Kind == kind)
            {
                if (kind == ClipKind.Text) last.Text = last.Text!.TrimEnd('\r', '\n') + Environment.NewLine + i.Text;
                else last.Files = [.. last.Files!.Union(i.Files ?? [], StringComparer.OrdinalIgnoreCase)];
            }
            else steps.Add(kind == ClipKind.Image ? i : new ClipItem { Kind = kind, Text = i.Text ?? "", Files = [.. i.Files ?? []] }); // копія: історію не змінюємо
        }
        return steps;
    }

    string ThumbPath(string blob) => Path.Combine(_blobDir, Path.GetFileNameWithoutExtension(blob) + ".thumb");

    /// <summary>Готова мініатюра: з нею запуск не розшифровує й не розпаковує всі знімки історії. Зашифрована так само.</summary>
    public byte[]? ReadThumb(string blob)
    {
        try { return ProtectedData.Unprotect(File.ReadAllBytes(ThumbPath(blob)), null, DataProtectionScope.CurrentUser); }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException) { return null; }
    }

    public void WriteThumb(string blob, byte[] png)
    {
        if (!File.Exists(Path.Combine(_blobDir, Path.GetFileName(blob)))) return; // запис уже видалили
        try { File.WriteAllBytes(ThumbPath(blob), ProtectedData.Protect(png, null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // не вийшло — наступного разу зробимо наново
    }

    void DeleteBlob(string? name)
    {
        if (name == null) return;
        TryDelete(Path.Combine(_blobDir, Path.GetFileName(name)));
        TryDelete(ThumbPath(name));
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static ClipStore Load(string folder)
    {
        var store = new ClipStore(folder);
        try
        {
            if (File.Exists(store._file))
            {
                var json = ProtectedData.Unprotect(File.ReadAllBytes(store._file), null, DataProtectionScope.CurrentUser);
                store.Items = JsonSerializer.Deserialize<List<ClipItem>>(json) ?? [];
            }
        }
        catch (Exception e) when (e is IOException or CryptographicException or JsonException)
        {
            // Не читається (інший обліковий запис або пошкодження) — починаємо з порожньої історії, старий файл відкладаємо
            try { File.Move(store._file, store._file + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}"); } catch (IOException) { }
        }
        return store;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllBytes(tmp, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(Items), null, DataProtectionScope.CurrentUser));
            File.Move(tmp, _file, overwrite: true); // атомарно: обрив не зіпсує історію
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* збережемо при наступній зміні */ }
    }

    /// <summary>Видалити файл історії повністю (коли історію вимкнули й очистили).</summary>
    public void DeleteFile() => TryDelete(_file);
}
