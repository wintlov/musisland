using System.IO;
using System.Text.Json.Serialization;

namespace Musisland;

/// <summary>Елемент полиці — посилання на оригінальний файл чи папку. Сам файл полиця ніколи не копіює й не видаляє.</summary>
public sealed class ShelfItem
{
    public string Path { get; set; } = "";
    public bool Pinned { get; set; }
    public DateTime Added { get; set; }
    /// <summary>Файли, перетягнуті одним рухом, — один стос (однаковий Group). null — окремий файл.</summary>
    public string? Group { get; set; }

    [JsonIgnore] public bool Exists => File.Exists(Path) || Directory.Exists(Path);
    [JsonIgnore] public bool IsFolder => Directory.Exists(Path);
    [JsonIgnore] public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Path;
}

/// <summary>ORBIT File Shelf: список посилань, закріплення, очищення, збереження між запусками.</summary>
public sealed class Shelf
{
    public static readonly string FilePath = System.IO.Path.Combine(Settings.Folder, "shelf.json");

    public List<ShelfItem> Items { get; set; } = [];
    public event Action? Changed;

    /// <summary>Додає шляхи (дублікати й порожні пропускає). Повертає, скільки додано.</summary>
    public int Add(IEnumerable<string> paths)
    {
        var added = 0;
        var batch = new List<ShelfItem>();
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try { full = System.IO.Path.GetFullPath(raw); } catch (Exception) { continue; } // некоректний шлях
            if (Items.Any(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase))) continue;
            var item = new ShelfItem { Path = full, Added = DateTime.Now };
            Items.Add(item);
            batch.Add(item);
            added++;
        }
        if (batch.Count > 1)
        {
            var group = Guid.NewGuid().ToString("N");
            foreach (var i in batch) i.Group = group;
        }
        if (added > 0) Changed?.Invoke();
        return added;
    }

    /// <summary>Стоси в порядку додавання: окремий файл — стос з одного елемента.</summary>
    public List<List<ShelfItem>> Stacks() =>
        Items.GroupBy(i => i.Group ?? "\0" + i.Path).Select(g => g.ToList()).ToList();

    public void Remove(IReadOnlyCollection<ShelfItem> items)
    {
        if (Items.RemoveAll(items.Contains) > 0) Changed?.Invoke();
    }

    /// <summary>Закріплює або відкріплює весь стос разом.</summary>
    public void TogglePin(IReadOnlyCollection<ShelfItem> items)
    {
        var pin = !items.All(i => i.Pinned);
        foreach (var i in items) i.Pinned = pin;
        Changed?.Invoke();
    }

    /// <summary>Розібрати стос на окремі файли.</summary>
    public void Ungroup(IReadOnlyCollection<ShelfItem> items)
    {
        foreach (var i in items) i.Group = null;
        Changed?.Invoke();
    }

    /// <summary>Файли переміщено (перейменування, сортування) — плитки йдуть за ними.</summary>
    public void Relink(IEnumerable<(string From, string To)> moves)
    {
        var changed = false;
        foreach (var (from, to) in moves)
            foreach (var i in Items.Where(i => string.Equals(i.Path, from, StringComparison.OrdinalIgnoreCase)))
            {
                i.Path = to;
                changed = true;
            }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Прибирає з полиці незакріплені елементи. Файли на диску не змінюються.</summary>
    public int Clear()
    {
        var n = Items.RemoveAll(i => !i.Pinned);
        if (n > 0) Changed?.Invoke();
        return n;
    }

    /// <summary>Шляхи, які ще існують на диску (для перетягування назовні).</summary>
    public string[] ExistingPaths() => Items.Where(i => i.Exists).Select(i => i.Path).ToArray();

    public static Shelf Load(string path) => SafeJson.Read<Shelf>(path) ?? new();

    public void Save(string path)
    {
        try { SafeJson.Write(path, this); }
        catch { /* диск недоступний — збережемо при наступній зміні */ }
    }
}
