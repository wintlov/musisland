using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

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
        try { return ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(_blobDir, Path.GetFileName(name))), null, DataProtectionScope.CurrentUser); }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException) { return null; }
    }

    void DeleteBlob(string? name)
    {
        if (name != null) TryDelete(Path.Combine(_blobDir, Path.GetFileName(name)));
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
