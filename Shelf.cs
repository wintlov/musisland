using System.IO;
using System.Text.Json.Serialization;

namespace Musisland;

/// <summary>Елемент полиці — посилання на оригінальний файл чи папку. Сам файл полиця ніколи не копіює й не видаляє.</summary>
public sealed class ShelfItem
{
    public string Path { get; set; } = "";
    public bool Pinned { get; set; }
    public DateTime Added { get; set; }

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
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try { full = System.IO.Path.GetFullPath(raw); } catch (Exception) { continue; } // некоректний шлях
            if (Items.Any(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase))) continue;
            Items.Add(new ShelfItem { Path = full, Added = DateTime.Now });
            added++;
        }
        if (added > 0) Changed?.Invoke();
        return added;
    }

    public void Remove(ShelfItem item)
    {
        if (Items.Remove(item)) Changed?.Invoke();
    }

    public void TogglePin(ShelfItem item)
    {
        item.Pinned = !item.Pinned;
        Changed?.Invoke();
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
