using System.IO;
using System.Windows.Media.Imaging;
using Musisland;

// Перевіряє головну обіцянку полиці: вона працює з посиланнями й ніколи не чіпає файли на диску.
var dir = Directory.CreateTempSubdirectory("shelf-check").FullName;
var bad = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {what}"); if (!ok) bad++; }

var a = Path.Combine(dir, "Звіт 2026 — фінал.pdf"); File.WriteAllText(a, "a");
var b = Path.Combine(dir, "photo.jpg"); File.WriteAllText(b, "b");
var folder = Path.Combine(dir, "Папка з файлами"); Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "x.txt"), "x");

var shelf = new Shelf();
var changes = 0; shelf.Changed += () => changes++;
Check(shelf.Add([a, b, folder]) == 3, "додано 3 елементи (файли, папка, Unicode)");
Check(shelf.Add([a, a.ToUpperInvariant(), "", "   "]) == 0, "дублікати й порожні шляхи пропущено");
Check(shelf.Items[2].IsFolder && shelf.Items[0].Name == "Звіт 2026 — фінал.pdf", "папка розпізнана, ім'я з Unicode");

Check(shelf.Stacks().Count == 1 && shelf.Stacks()[0].Count == 3, "три файли одним рухом — один стос");
shelf.Ungroup(shelf.Stacks()[0]);
Check(shelf.Stacks().Count == 3, "стос розібрано на окремі файли");
shelf.TogglePin([shelf.Items[1]]);
Check(shelf.Clear() == 2 && shelf.Items.Count == 1 && shelf.Items[0].Path == b, "очищення лишає закріплене");
Check(File.Exists(a) && File.Exists(b) && Directory.Exists(folder) && File.Exists(Path.Combine(folder, "x.txt")), "після очищення всі оригінали на місці");

shelf.Add([a]);
Check(shelf.Items.Last().Group == null, "один файл — без стосу");
var c1 = Path.Combine(dir, "c1.txt"); File.WriteAllText(c1, "1");
var c2 = Path.Combine(dir, "c2.txt"); File.WriteAllText(c2, "2");
shelf.Add([c1, c2]);
var stack = shelf.Stacks().Last();
shelf.TogglePin(stack);
Check(stack.All(i => i.Pinned), "стос закріплюється цілком");
shelf.TogglePin(stack);
shelf.Remove(stack);
Check(shelf.Stacks().Count == 2 && File.Exists(c1) && File.Exists(c2), "прибраний стос не чіпає файли");
File.Delete(a);
Check(!shelf.Items.First(i => i.Path == a).Exists && shelf.ExistingPaths().SequenceEqual([b]), "зниклий оригінал позначено й не перетягується");

var file = Path.Combine(dir, "shelf.json");
shelf.Save(file);
var back = Shelf.Load(file);
Check(back.Items.Count == 2 && back.Items.Any(i => i.Path == b && i.Pinned), "збереження й завантаження стану");
Check(changes >= 4, "подія Changed спрацьовує");

// Мініатюра: картинка 64×64, верх червоний, низ синій — перевіряємо, що не перевернута
var png = Path.Combine(dir, "orient.png");
var wb = new WriteableBitmap(64, 64, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
var px = new byte[64 * 64 * 4];
for (var y = 0; y < 64; y++) for (var x = 0; x < 64; x++) { var i = (y * 64 + x) * 4; px[i + (y < 32 ? 2 : 0)] = 255; px[i + 3] = 255; }
wb.WritePixels(new System.Windows.Int32Rect(0, 0, 64, 64), px, 64 * 4, 0);
using (var fs = File.Create(png)) { var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(wb)); enc.Save(fs); }
var thumb = ShelfThumbs.Get(png, 64);
if (thumb == null) Check(false, "мініатюра створена");
else
{
    var row = new byte[thumb.PixelWidth * 4];
    thumb.CopyPixels(new System.Windows.Int32Rect(thumb.PixelWidth / 2, 2, 1, 1), row, row.Length, 0);
    Check(row[2] > 200 && row[0] < 60, $"мініатюра не перевернута (верхній піксель BGR {row[0]},{row[1]},{row[2]})");
}
Check(ShelfThumbs.Get(folder, 64) != null, "мініатюра папки");
Check(ShelfThumbs.Get(a, 64) == null, "зниклий файл — без падіння");

// ---------- Історія буфера (ClipStore) ----------
var cdir = Path.Combine(dir, "clipdata");
var clips = new ClipStore(cdir);
clips.Add(new ClipItem { Kind = ClipKind.Text, Text = "секретне слово ORBIT-42" });
clips.Add(new ClipItem { Kind = ClipKind.Link, Text = "https://example.com" });
clips.Add(new ClipItem { Kind = ClipKind.Text, Text = "секретне слово ORBIT-42" });
Check(clips.Items.Count == 2 && clips.Items[0].Text == "секретне слово ORBIT-42", "однаковий текст не дублюється, а піднімається нагору");
var blob = clips.WriteBlob([1, 2, 3, 4]);
var img = clips.Add(new ClipItem { Kind = ClipKind.Image, Blob = blob, Hash = "h1", Width = 2, Height = 2 });
Check(clips.ReadBlob(blob) is [1, 2, 3, 4], "картинка читається назад");
Check(!File.ReadAllBytes(Path.Combine(cdir, "clips", blob)).SequenceEqual(new byte[] { 1, 2, 3, 4 }), "картинка на диску зашифрована");
clips.Save();
Check(!File.ReadAllText(Path.Combine(cdir, "clipboard.bin")).Contains("ORBIT-42"), "історія на диску зашифрована (немає відкритого тексту)");
var back2 = ClipStore.Load(cdir);
Check(back2.Items.Count == 3 && back2.Items.Any(i => i.Text == "https://example.com"), "збереження й завантаження історії");
Check(clips.Search("секретне orbit").Count() == 1 && !clips.Search("немає такого").Any(), "пошук за всіма словами без регістру");
clips.TogglePin(clips.Items.First(i => i.Kind == ClipKind.Link));
Check(clips.Clear() == 2 && clips.Items.Count == 1 && clips.Items[0].Pinned, "очищення лишає закріплене");
Check(clips.ReadBlob(blob) == null && !File.Exists(Path.Combine(cdir, "clips", blob)), "очищення видаляє файл картинки з диска");
var old = clips.Add(new ClipItem { Kind = ClipKind.Text, Text = "старе", When = DateTime.Now.AddDays(-10) });
old.When = DateTime.Now.AddDays(-10);
clips.Items.First(i => i.Pinned).When = DateTime.Now.AddDays(-30);
Check(clips.Prune(TimeSpan.FromDays(7), DateTime.Now) == 1 && clips.Items.Count == 1, "термін зберігання прибирає старе, крім закріпленого");
for (var n = 0; n < ClipStore.MaxItems + 20; n++) clips.Add(new ClipItem { Kind = ClipKind.Text, Text = $"t{n}" });
Check(clips.Items.Count(i => !i.Pinned) == ClipStore.MaxItems, $"не більше {ClipStore.MaxItems} записів");
var q1 = clips.Items[5]; var q2 = clips.Items[2];
clips.ToggleQueue(q2); clips.ToggleQueue(q1);
Check(clips.NextQueued() == q1, "черга віддає найстаріший запис першим");
clips.Clear(all: true);
Check(clips.Items.Count == 0 && (!Directory.Exists(Path.Combine(cdir, "clips")) || Directory.GetFiles(Path.Combine(cdir, "clips")).Length == 0), "повне очищення видаляє все");

Directory.Delete(dir, true);
Console.WriteLine(bad == 0 ? "Усі перевірки пройдено." : $"{bad} помилок");
return bad == 0 ? 0 : 1;
