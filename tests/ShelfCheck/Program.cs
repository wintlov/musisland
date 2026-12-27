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
byte[] Png(byte alpha)
{
    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(2, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[] { 10, 20, 30, 0, 40, 50, 60, alpha }, 8)));
    using var ms = new MemoryStream();
    enc.Save(ms);
    return ms.ToArray();
}
byte[] Pixels(byte[] png)
{
    var px = new byte[8];
    new System.Windows.Media.Imaging.FormatConvertedBitmap(System.Windows.Media.Imaging.BitmapFrame.Create(new MemoryStream(png)), System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(px, 8, 0);
    return px;
}
var ghost = clips.WriteBlob(Png(0));
Check(Pixels(clips.ReadBlob(ghost)!) is [10, 20, 30, 255, 40, 50, 60, 255], "знімок без прозорості (ShareX) видно, кольори ті самі");
var fixedOnce = clips.ReadBlob(ghost)!;
Check(ReferenceEquals(ClipStore.Visible(fixedOnce), fixedOnce), "полагоджений знімок на диску вже цілий");
var logo = Png(128);
Check(ReferenceEquals(ClipStore.Visible(logo), logo), "справжня напівпрозорість лишається");
Check(!File.ReadAllBytes(Path.Combine(cdir, "clips", blob)).SequenceEqual(new byte[] { 1, 2, 3, 4 }), "картинка на диску зашифрована");
clips.Save();
Check(!File.ReadAllText(Path.Combine(cdir, "clipboard.bin")).Contains("ORBIT-42"), "історія на диску зашифрована (немає відкритого тексту)");
var back2 = ClipStore.Load(cdir);
Check(back2.Items.Count == 3 && back2.Items.Any(i => i.Text == "https://example.com"), "збереження й завантаження історії");
Check(clips.Search("секретне orbit").Count() == 1 && !clips.Search("немає такого").Any(), "пошук за всіма словами без регістру");
clips.TogglePin(clips.Items.First(i => i.Kind == ClipKind.Link));
clips.WriteThumb(blob, [9, 8, 7]);
var thumbFile = Path.Combine(cdir, "clips", Path.ChangeExtension(blob, ".thumb"));
Check(clips.ReadThumb(blob) is [9, 8, 7] && !File.ReadAllBytes(thumbFile).AsSpan().StartsWith(new byte[] { 9, 8, 7 }) && clips.ReadThumb(ghost) == null, "мініатюра зберігається зашифрованою");
Check(clips.Clear() == 2 && clips.Items.Count == 1 && clips.Items[0].Pinned, "очищення лишає закріплене");
clips.WriteThumb(blob, [9]);
Check(!File.Exists(thumbFile), "мініатюра зникає разом із картинкою і сама не повертається");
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

// ---------- Швидкі дії: оригінал не змінюється ніколи ----------
var qa = Path.Combine(dir, "qa"); Directory.CreateDirectory(qa);
string Sha(string p) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)));
var doc = Path.Combine(qa, "Звіт.txt"); File.WriteAllText(doc, "текст звіту");
var sub = Path.Combine(qa, "Папка"); Directory.CreateDirectory(sub); File.WriteAllText(Path.Combine(sub, "a.txt"), "a");
var docHash = Sha(doc);
var zip1 = QuickActions.Zip([doc, sub], qa);
using (var z = System.IO.Compression.ZipFile.OpenRead(zip1))
    Check(z.Entries.Count == 2 && z.Entries.Any(en => en.FullName == "Папка/a.txt"), "ZIP: файли й папка всередині");
var zip2 = QuickActions.Zip([doc], qa);
var zip3 = QuickActions.Zip([doc], qa);
Check(zip2 != zip3 && File.Exists(zip2) && File.Exists(zip3) && Sha(doc) == docHash, "ZIP: другий архів не перезаписує перший, оригінал без змін");

// Фото з метаданими й прозорістю
BitmapSource MakeBitmap(int w, int h, bool alpha)
{
    var px = new byte[w * h * 4];
    for (var i = 0; i < px.Length; i += 4) { px[i] = 40; px[i + 1] = 120; px[i + 2] = 200; px[i + 3] = alpha ? (byte)128 : (byte)255; }
    return BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4);
}
var jpg = Path.Combine(qa, "фото.jpg");
var meta = new BitmapMetadata("jpg") { Title = "секретна підпис", CameraModel = "iPhone 15", Comment = "GPS тут" };
using (var fsj = File.Create(jpg)) { var e1 = new JpegBitmapEncoder(); e1.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(MakeBitmap(4000, 3000, false), System.Windows.Media.PixelFormats.Bgr24, null, 0), null, meta, null)); e1.Save(fsj); }
var jpgHash = Sha(jpg);
var clean = QuickActions.StripMetadata(jpg, qa);
BitmapMetadata? ReadMeta(string p) { using var f = File.OpenRead(p); return BitmapDecoder.Create(f, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].Metadata as BitmapMetadata; }
var m2 = ReadMeta(clean);
Check(ReadMeta(jpg)?.CameraModel == "iPhone 15" && m2?.CameraModel == null && m2?.Title == null, "метадані прибрано з копії, в оригіналі лишились");
var small = QuickActions.Shrink(jpg, qa);
using (var f = File.OpenRead(small)) { var d = BitmapDecoder.Create(f, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0]; Check(Math.Max(d.PixelWidth, d.PixelHeight) == 2048, $"зменшення: найбільша сторона 2048 (вийшло {d.PixelWidth}×{d.PixelHeight})"); }
Check(new FileInfo(small).Length < new FileInfo(jpg).Length && Sha(jpg) == jpgHash, "зменшене менше за оригінал, оригінал без змін");
var pngSrc = Path.Combine(qa, "прозоре.png");
using (var fsp = File.Create(pngSrc)) { var e2 = new PngBitmapEncoder(); e2.Frames.Add(BitmapFrame.Create(MakeBitmap(64, 64, true))); e2.Save(fsp); }
var asJpg = QuickActions.ConvertImage(pngSrc, QuickActions.ImageFormat.Jpg, qa, "");
Check(Path.GetFileName(asJpg) == "прозоре.jpg" && File.Exists(pngSrc), "PNG з прозорістю → JPG, оригінал лишився");
Check(Path.GetFileName(QuickActions.ConvertImage(pngSrc, QuickActions.ImageFormat.Jpg, qa, "")) == "прозоре (1).jpg", "повторна конвертація не перезаписує");

// Перейменування й сортування — лише за планом, без перезапису
var rn = Path.Combine(qa, "rn"); Directory.CreateDirectory(rn);
var r1 = Path.Combine(rn, "IMG_1.heic"); var r2 = Path.Combine(rn, "IMG_2.heic"); var r3 = Path.Combine(rn, "IMG_3.heic");
foreach (var r in new[] { r1, r2, r3 }) File.WriteAllText(r, r);
File.WriteAllText(Path.Combine(rn, "Поїздка 2.heic"), "чужий файл");
var plan = QuickActions.PlanRename([r1, r2, r3], "Поїздка");
Check(plan.Count == 3 && plan.All(m => !File.Exists(m.To)) && plan.Select(m => m.To).Distinct().Count() == 3, "план перейменування обходить зайняті імена");
QuickActions.Apply(plan);
Check(File.ReadAllText(Path.Combine(rn, "Поїздка 2.heic")) == "чужий файл" && Directory.GetFiles(rn).Length == 4, "перейменування нічого не перезаписало й не загубило");
var one = Path.Combine(rn, "x.txt"); File.WriteAllText(one, "x"); File.WriteAllText(Path.Combine(rn, "Нотатка.txt"), "зайнято");
Check(QuickActions.PlanRename([one], "Нотатка") is [{ } single] && Path.GetFileName(single.To) == "Нотатка (1).txt", "один файл на зайняте ім'я → «(1)», без зависання");
var srt = Path.Combine(qa, "srt"); Directory.CreateDirectory(Path.Combine(srt, "Фото"));
File.WriteAllText(Path.Combine(srt, "Фото", "a.jpg"), "старе фото");
foreach (var n2 in new[] { "a.jpg", "b.mov", "c.pdf", "d.xyz" }) File.WriteAllText(Path.Combine(srt, n2), n2);
var sp = QuickActions.PlanSort(srt);
QuickActions.Apply(sp);
Check(File.ReadAllText(Path.Combine(srt, "Фото", "a.jpg")) == "старе фото" && File.Exists(Path.Combine(srt, "Фото", "a (1).jpg"))
    && File.Exists(Path.Combine(srt, "Відео", "b.mov")) && File.Exists(Path.Combine(srt, "Документи", "c.pdf")) && File.Exists(Path.Combine(srt, "Інше", "d.xyz")),
    "сортування по папках без перезапису");

var linkShelf = new Shelf();
var lf = Path.Combine(qa, "link-old.txt"); File.WriteAllText(lf, "l");
linkShelf.Add([lf]);
linkShelf.Relink([(lf, Path.Combine(qa, "link-new.txt"))]);
Check(linkShelf.Items[0].Path.EndsWith("link-new.txt"), "плитка полиці йде за перейменованим файлом");

// ---------- Віджети ----------
Check(WidgetMath.SplitHost("192.168.0.10") == ("192.168.0.10", 22) && WidgetMath.SplitHost("nas.local:2222") == ("nas.local", 2222)
    && WidgetMath.SplitHost("host:99999") == ("host:99999", 22), "адреса сервера: типовий порт 22, власний порт, некоректний порт");
{
    var w = Weather.Parse("Київ", """{"current":{"time":"2026-12-23T02:00","temperature_2m":4.1,"apparent_temperature":0.2,"weather_code":3,"is_day":0,"wind_speed_10m":3.62},"hourly":{"time":["2026-12-23T02:00","2026-12-23T03:00","2026-12-23T04:00"],"temperature_2m":[4.1,3.7,-3.3],"weather_code":[3,61,71],"precipitation_probability":[18,33,null],"is_day":[0,0,1]}}""");
    Check(w is { Temp: 4.1, Code: 3, Day: false, Hours.Length: 2 } && w.Hours[0] is { Code: 61, RainChance: 33, Time.Hour: 3 } && w.Hours[1] is { Day: true, RainChance: 0, Temp: -3.3 }, "погода: розбір відповіді, поточна година не повторюється");
    Check(Weather.ParsePlace("""{"generationtime_ms":0.2}""") == null && Weather.ParsePlace("""{"results":[{"name":"Київ","latitude":50.45,"longitude":30.52}]}""") == ("Київ", 50.45, 30.52), "погода: місто є / немає");
    Check(Weather.KindOf(0) == Weather.Kind.Clear && Weather.KindOf(3) == Weather.Kind.Cloudy && Weather.KindOf(45) == Weather.Kind.Fog && Weather.KindOf(63) == Weather.Kind.Rain && Weather.KindOf(75) == Weather.Kind.Snow
        && Weather.KindOf(81) == Weather.Kind.Rain && Weather.KindOf(86) == Weather.Kind.Snow && Weather.KindOf(95) == Weather.Kind.Storm, "погода: коди WMO");
    Check(Weather.Degrees(3.6) == "+4°" && Weather.Degrees(-3.2) == "−3°" && Weather.Degrees(-0.3) == "0°", "погода: градуси");
}
Check(string.Join(',', WidgetMath.Order(null)) == "Weather,Calendar,Rates,Timer,System,Server" && string.Join(',', WidgetMath.Order("System,Weather")) == "System,Weather,Calendar,Rates,Timer,Server"
    && string.Join(',', WidgetMath.Order("Server,x,Server,")) == "Server,Weather,Calendar,Rates,Timer,System", "порядок віджетів: типовий, частковий, зіпсований");
{
    byte[] white = [255, 255, 255, 0], dark = [20, 10, 30, 0];
    var ink = LookMath.InkAlpha([.. dark, .. white], 0.3) / 255.0;
    Check(255 * (1 - ink) <= 0.46 * 255 && LookMath.InkAlpha(dark, 0.3) == 77, "стилі: білий текст читається і на білому тлі, темне майже не затемнюємо");
    var flat = Enumerable.Repeat((byte)90, 6 * 6 * 4).ToArray();
    Check(LookMath.Blur(flat, 6, 6)[(3 * 6 + 3) * 4] == 90 && LookMath.Blur(flat, 6, 6)[0] == 90, "стилі: розмиття не міняє рівного кольору");
    Check(LookMath.Glassy([0, 0, 0, 0]) is [46, 46, 46, 0] && LookMath.Glassy([255, 255, 255, 0]) is [255, 255, 255, 0], "стилі: скло над чорним вікном світліше за чорний острівець");
    Check(Native.OneMonitor(0, 0, 1920, 1080, 0, 0, 1920, 1080) && !Native.OneMonitor(-1920, 0, 1920, 1080, 0, 0, 1920, 1080) && !Native.OneMonitor(0, 0, 1920, 1032, 0, 0, 1920, 1080), "гра накриває один монітор, вибір ділянки знімка — кілька");
    Check(Native.NotGame("ShareX") && Native.NotGame("SnippingTool") && !Native.NotGame("cs2"), "програми для знімків екрана — не гра");
}
{
    var stay = new StayOpen();
    Check(stay.Shrunk(350, 400, 180, 100, 300, 1000) && stay.Holds(100, 300, 3900) && !stay.Holds(100, 300, 4000), "картка зменшилась під мишею: чекає 3 секунди");
    Check(!stay.Holds(100, 450, 2000) && !stay.Holds(500, 300, 2000), "мишу відвели вбік: не чекає");
    Check(stay.Shrunk(350, 180, 150, 100, 300, 2000) && stay.Holds(100, 390, 4500), "кілька змін поспіль: пам'ятає найбільшу висоту");
    stay.Reset();
    Check(!stay.Holds(100, 300, 2100) && !stay.Shrunk(350, 400, 180, 100, 100, 3000) && !stay.Shrunk(350, 400, 180, 100, 450, 3000), "миша на картці чи давно поза нею: звичайна поведінка");
    stay.Chose(350, 180, 380, 260, 0);
    Check(stay.Holds(390, 250, 100) && !stay.Holds(390, 350, 100), "після пункту меню чекає біля курсора");
}
Check(WidgetMath.Files(1) == "1 файл" && WidgetMath.Files(3) == "3 файли" && WidgetMath.Files(12) == "12 файлів" && WidgetMath.Files(21) == "21 файл", "відмінювання «файл»");
{ var t0 = new DateTime(2026, 1, 1); Check(WidgetMath.TimerLeft(t0, t0.AddMinutes(20), t0.AddMinutes(5)) == 0.75 && WidgetMath.TimerLeft(t0, t0, t0) == 0 && WidgetMath.TimerLeft(t0, t0.AddMinutes(1), t0.AddMinutes(9)) == 0, "залишок таймера"); }
var now0 = new DateTime(2026, 12, 19, 10, 0, 0);
Check(WidgetMath.TimeLeft(now0.AddSeconds(245), now0) == "4:05" && WidgetMath.TimeLeft(now0.AddSeconds(3723), now0) == "1:02:03"
    && WidgetMath.TimeLeft(now0.AddSeconds(-5), now0) == "0:00", "формат залишку таймера");

// ---------- Клавіші вікна буфера ----------
static HookKey K(int vk, bool win = false, bool ctrl = false, bool alt = false, bool shift = false, bool winV = false, bool nav = false, bool marks = false, bool shot = false) =>
    KeyHook.Decide(vk, win, ctrl, alt, shift, winV, nav, marks, shot);
Check(K(0x2C, shot: true) == HookKey.Shot && K(0x2C, shot: true, nav: true) == HookKey.Shot && K(0x2C) == HookKey.None && K(0x2C, nav: true) == HookKey.None
    && K(0x2C, alt: true, shot: true) == HookKey.None && K(0x2C, win: true, shot: true) == HookKey.None && K(0x2C, ctrl: true, shot: true) == HookKey.None && K(0x2C, shift: true, shot: true) == HookKey.None,
    "Print Screen забираємо лише сам і лише з увімкненими знімками");
{
    var own = new Settings { Shots = true };
    Check(Hotkeys.TryParse("PrintScreen", out var m, out var v) && m == 0 && v == 0x2C && Hotkeys.Format(System.Windows.Input.Key.PrintScreen, 0) is { } f && Hotkeys.TryParse(f, out m, out v) && v == 0x2C
        && own.ShotByHook && !new Settings().ShotByHook && !new Settings { Shots = true, HotkeyShot = "Ctrl+Shift+S" }.ShotByHook, "Print Screen розбирається, а інше сполучення береться звичайним способом");
    var off = new Settings { Island = false, IslandMode = true, AirBridge = true, Search = true };
    Check(!off.ShelfOn && !off.AirBridgeOn && !off.WidgetsOn && !off.HotkeyEnabled(HotkeyAction.Toggle) && !off.HotkeyEnabled(HotkeyAction.Strip) && off.HotkeyEnabled(HotkeyAction.Search) && !off.HotkeyEnabled(HotkeyAction.Shot)
        && new Settings().ShelfOn, "вимкнений острівець вимикає лише те, що живе в ньому");
}
{
    // Вибір ділянки знімка
    var room = new System.Windows.Size(1920, 1080);
    static System.Windows.Point P(double x, double y) => new(x, y);
    var r = ShotMath.Between(P(500, 400), P(100, 200), room);
    Check(r == new System.Windows.Rect(100, 200, 400, 200) && ShotMath.Between(P(1900, 1000), P(2500, -50), room) == new System.Windows.Rect(1900, 0, 20, 1000), "знімок: тягнути можна в будь-який бік, але не за екран");
    Check(ShotMath.Hit(r, P(101, 199), 6) == (ShotEdge.Left | ShotEdge.Top) && ShotMath.Hit(r, P(500, 300), 6) == ShotEdge.Right && ShotMath.Hit(r, P(300, 300), 6) == ShotEdge.All
        && ShotMath.Hit(r, P(520, 300), 6) == ShotEdge.None && ShotMath.Hit(System.Windows.Rect.Empty, P(0, 0), 6) == ShotEdge.None, "знімок: край, кут, середина, повз");
    Check(ShotMath.Drag(r, ShotEdge.All, new(-500, 5000), room) == new System.Windows.Rect(0, 880, 400, 200)
        && ShotMath.Drag(r, ShotEdge.Right, new(-450, 99), room) == new System.Windows.Rect(50, 200, 50, 200)
        && ShotMath.Drag(r, ShotEdge.Left | ShotEdge.Top, new(-20, 10), room) == new System.Windows.Rect(80, 210, 420, 190), "знімок: ділянка їде й тягнеться, край переходить через протилежний");
    var bar = new System.Windows.Size(480, 46);
    foreach (var sel in new[] { r, new(0, 0, 1920, 1080), new(0, 0, 30, 30), new(1890, 1050, 30, 30), new(10, 20, 100, 1050) })
    {
        var at = ShotMath.Bar(sel, bar, room);
        Check(at.X >= 0 && at.Y >= 0 && at.X + bar.Width <= room.Width && at.Y + bar.Height <= room.Height, $"знімок: панель на екрані для {sel}");
    }
    // Дрібний візерунок (чорні й білі стовпчики) після розмиття — рівний сірий, і в неповних клітинках біля краю теж
    var stripes = new byte[100 * 70 * 4];
    for (var i = 0; i < stripes.Length; i++) stripes[i] = (byte)(i / 4 % 2 * 255);
    var soft = ShotMath.Coarse(System.Windows.Media.Imaging.BitmapSource.Create(100, 70, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, stripes, 400), 24);
    var left = new byte[soft.PixelWidth * soft.PixelHeight * 4];
    soft.CopyPixels(left, soft.PixelWidth * 4, 0);
    Check(soft.PixelWidth == 5 && soft.PixelHeight == 3 && left.Where((_, i) => i % 4 != 3).All(v => Math.Abs(v - 127) <= ShotMath.Noise + 1), "знімок: розмиття не лишає деталей");
    Check(ShotMath.OneScript("Qw3rtу_O011 aудит Рython Wi-Fi пароль ПК1 i") == "Qw3rty_O011 аудит Python Wi-Fi пароль ПК1 i", "текст зі знімка: слово лише однією абеткою");
    Check(ShotMath.Rows([(new(200, 12, 50, 20), "світ"), (new(10, 50, 90, 20), "далі"), (new(10, 10, 90, 20), "Привіт,")]) == "Привіт, світ" + Environment.NewLine + "далі", "текст зі знімка: рядки й порядок");
    (System.Windows.Rect, string) At(double x, double y, string s) => (new(x, y, 100, 16), s);
    var nl = Environment.NewLine;
    Check(ShotMath.Rows([At(0, 0, "а"), At(0, 24, "б"), At(0, 48, "в"), At(300, 11, "1"), At(300, 37, "2"), At(300, 61, "3")]) == $"а{nl}б{nl}в{nl}{nl}1{nl}2{nl}3"
        && ShotMath.Rows([At(0, 0, "а"), At(0, 24, "б"), At(0, 48, "в"), At(300, 1, "1"), At(300, 25, "2"), At(300, 48, "3")]) == $"а 1{nl}б 2{nl}в 3", "текст зі знімка: колонки окремо, таблиця впоперек");
    var dots = ShotMath.Pixels(new(1535.7, 863.8, 1, 1), 1.25, 1920, 1080);
    Check(dots.X + dots.Width <= 1920 && dots.Y + dots.Height <= 1080 && dots.Width >= 1 && dots.Height >= 1 && ShotMath.Pixels(new(10, 20, 100, 50), 1.5, 1920, 1080) == new System.Windows.Int32Rect(15, 30, 150, 75), "знімок: пікселі не виходять за край і враховують масштаб");
}
Check(K(0x56, win: true, winV: true) == HookKey.OpenClipboard && K(0x56, win: true) == HookKey.None
    && K(0x56, win: true, shift: true, winV: true) == HookKey.None && K(0x56, ctrl: true, winV: true, nav: true) == HookKey.None,
    "Win+V забираємо лише з увімкненим налаштуванням; Ctrl+V і Win+Shift+V не чіпаємо");
Check(new[] { 0x26, 0x28, 0x0D, 0x1B, 0x41 }.All(vk => K(vk, winV: true) == HookKey.None) && K(0x41, nav: true) == HookKey.Typing
    && K(0x43, ctrl: true, nav: true) == HookKey.None,
    "без вікна буфера стрілки, Enter і Esc ідуть програмі; набір тексту ховає вікно, Ctrl+C — ні");
Check(K(0x0D, nav: true) == HookKey.Paste && K(0x0D, ctrl: true, nav: true) == HookKey.CopyOnly && K(0x1B, nav: true) == HookKey.Close
    && K(0x09, alt: true, nav: true) == HookKey.None && K(0x2E, nav: true) == HookKey.None && K(0x2E, shift: true, nav: true) == HookKey.Delete,
    "клавіші вікна буфера");

Check(K(0x20, nav: true, marks: true) == HookKey.Mark && K(0x20, nav: true) == HookKey.Typing && K(0x20, marks: true) == HookKey.None, "пробіл позначає лише у вікні буфера й коли це ввімкнено");

// ---------- Швидкий пошук ----------
Check(SearchMath.Calc("125*8") == 1000 && SearchMath.Calc("(2+3)^2") == 25 && SearchMath.Calc("200+10%") == 220 && SearchMath.Calc("1,5 / 3") == 0.5 && SearchMath.Calc("-5+2*3") == 1 && SearchMath.Calc("20%") == 0.2 && SearchMath.Calc("100-20%") == 80, "калькулятор рахує");
Check(new[] { "2026", "1/0", "2+", "(2+3", "2+3)", "a+b", "", "+", "1.2.3+1", "10.5", "-5" }.All(t => SearchMath.Calc(t) is null or -5) && SearchMath.Show(0.1 + 0.2) == "0,3", "калькулятор мовчить, коли це не приклад");
Check(SearchMath.OtherLayouts("ntktuhfv").Contains("телеграм") && SearchMath.OtherLayouts("сркщьу").Contains("chrome"), "інша розкладка");
Check(SearchMath.Match("Visual Studio Code", "vsc") == 75 && SearchMath.Match("Visual Studio Code", "studio") == 85 && SearchMath.Match("Telegram", "te") == 100 && SearchMath.Match("Telegram", "xyz") == 0 && SearchMath.Match("Telegram", " ") == 0, "оцінка назв");
{
    var root = Directory.CreateTempSubdirectory("orbit-index").FullName + "\\";
    void Put(string p) { var f = Path.Combine(root, p); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, "x"); }
    foreach (var p in new[] { @"Робота\Звіт.docx", @"Робота\старий звіт за рік.docx", @"node_modules\звіт.js", "інше.txt", "звіт.dll" }) Put(p);
    using var ix = new FileIndex([root]);
    for (var i = 0; i < 100 && !ix.Ready; i++) Thread.Sleep(50);
    List<string> Q(string q) => [.. ix.Search(q, 8).Select(h => h.Path[root.Length..])];
    Check(Q("звіт") is [@"Робота\Звіт.docx", @"Робота\старий звіт за рік.docx", "звіт.dll"], "пошук файлів: точна назва вище, службові нижче або зовсім ні: " + string.Join(" | ", Q("звіт")));
    Check(Q("робота рік") is [@"Робота\старий звіт за рік.docx"] && Q("РОБОТА").FirstOrDefault() == "Робота" && Q("немаєтакого").Count == 0 && Q(" ").Count == 0, "пошук файлів: слова з назви папки, великі літери");
    Put(@"Робота\новий.txt"); File.Delete(Path.Combine(root, @"Робота\Звіт.docx")); Directory.Move(Path.Combine(root, "Робота"), Path.Combine(root, "Архів")); Thread.Sleep(500);
    Check(Q("новий") is [@"Архів\новий.txt"] && Q("звіт").FirstOrDefault() == @"Архів\старий звіт за рік.docx" && Q("звіт").Count == 2, "пошук файлів: нове, видалене й перенесене: " + string.Join(" | ", Q("звіт").Concat(Q("новий"))));
    ix.Dispose();

    // Список переживає перезапуск: одразу шукаємо у збереженому, а зміни, зроблені без нас, підхоплює прохід
    var saved = Path.Combine(Path.GetTempPath(), "orbit-index-" + Guid.NewGuid().ToString("N") + ".bin");
    void Until(Func<bool> done) { for (var i = 0; i < 600 && !done(); i++) Thread.Sleep(50); }
    using (var run1 = new FileIndex([root], saved)) Until(() => run1.Fresh && File.Exists(saved));
    Put("без нас.txt"); File.Delete(Path.Combine(root, "інше.txt"));
    using (var run2 = new FileIndex([root], saved))
    {
        Until(() => run2.Ready);
        Check(run2.Ready && run2.Search("новий", 5).Count == 1 && run2.Search("інше", 5).Count == 0, "збережений список: шукає одразу, видаленого не показує");
        Until(() => run2.Fresh);
        Check(run2.Search("без нас", 5).Count == 1, "збережений список: нове з'являється після проходу");
        Until(() => { try { using var _ = File.Open(saved, FileMode.Open, FileAccess.Read, FileShare.None); return new FileInfo(saved).Length > 0; } catch (IOException) { return false; } });
    }
    var good = File.ReadAllBytes(saved);
    var fine = true;
    foreach (var spoiled in new[] { [], [1, 2, 3], good[..(good.Length / 2)], [.. good.Select((x, n) => n % 7 == 3 ? (byte)(x ^ 0x55) : x)] })
    {
        File.WriteAllBytes(saved, spoiled);
        using var run3 = new FileIndex([root], saved);
        Until(() => run3.Fresh);
        fine &= run3.Fresh && run3.Search("новий", 5).Count == 1;
    }
    Check(fine, "зіпсований збережений список: збираємо наново, а не падаємо");
    Thread.Sleep(200);
    File.Delete(saved);
    Directory.Delete(root, true);
}

{
    // Щоразу з нового потоку, як у програмі
    var (counts, clock2) = (new List<int>(), System.Diagnostics.Stopwatch.StartNew());
    var errors = 0;
    for (var i = 0; i < 12; i++)
    {
        var t = new Thread(() => { try { var a = SearchApps.Read(); if (a.All(x => x.Id.Length > 0)) counts.Add(a.Length); } catch (Exception e) { errors++; Console.WriteLine(e.Message); } });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        if (i % 4 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); }
    }
    Check(errors == 0 && counts.Count == 12 && counts[0] > 20 && counts.Distinct().Count() == 1, $"застосунки читаються повторно: {counts.FirstOrDefault()} за {clock2.ElapsedMilliseconds / 12} мс, помилок {errors}");
}

// ---------- Кілька записів разом ----------
{
    ClipItem T(string s, ClipKind k = ClipKind.Text) => new() { Kind = k, Text = s };
    ClipItem Fs(params string[] f) => new() { Kind = ClipKind.Files, Files = [.. f] };
    var (first, pic) = (T("раз\r\n"), new ClipItem { Kind = ClipKind.Image, Blob = "b" });
    var steps = ClipStore.Merge([first, T("https://a.b", ClipKind.Link), pic, Fs("1", "2"), Fs("2", "3"), T("три")]);
    Check(steps.Count == 4 && steps[0].Text == "раз" + Environment.NewLine + "https://a.b" && steps[1] == pic && steps[2].Files!.SequenceEqual(["1", "2", "3"]) && steps[3].Text == "три",
        "кілька записів: тексти й файли зливаються, порядок зберігається");
    Check(first.Text == "раз\r\n" && ClipStore.Merge([]).Count == 0, "злиття не змінює історію");
}

// ---------- Хвилі й видимість плеєра ----------
var pill = new System.Windows.Rect(60, 0, 240, 40);
var len = LiquidEdge.Perimeter(pill, 20);
var closed = (LiquidEdge.At(pill, 20, 0).P - LiquidEdge.At(pill, 20, len - 1e-6).P).Length < 1e-3;
var smooth = Enumerable.Range(0, 2000).All(i => (LiquidEdge.At(pill, 20, len * i / 2000).P - LiquidEdge.At(pill, 20, len * ((i + 1) % 2000) / 2000).P).Length < len / 2000 * 1.01);
Check(closed && smooth, "контур капсули замкнений і без стрибків");
var calm = LiquidEdge.Outline(pill, 20, LiquidEdge.PillReach, new WaveState(3, 0, 1, 1, 1, 1)).Bounds;
var loud = Enumerable.Range(0, 200).Select(i => LiquidEdge.Outline(pill, 20, LiquidEdge.PillReach, new WaveState(i * 0.1, 1, 1, 1, 1, 1)).Bounds).ToList();
Check(Math.Abs(calm.Bottom - 40) < 0.05 && loud.All(b => b.Top > -0.1 && b.Bottom > 41 && b.Bottom <= 40 + LiquidEdge.PillReach * LiquidEdge.MaxSwell),
    "без музики край рівний, верх нерухомий, на найгучнішому не виходить за відведене місце");
System.Windows.Rect fullCard = new(0, 0, 360, 250), notch = new(125, -6, 110, 12);
foreach (var style in new[] { "Flow", "Drop", "Funnel", "Spring" })
{
    var shapes = Enumerable.Range(0, 201).Select(i => IslandFlow.Shape(style, fullCard, 26, notch, i / 200.0).Bounds).ToList();
    bool Near(System.Windows.Rect a, System.Windows.Rect b) => Math.Abs(a.Left - b.Left) < 1 && Math.Abs(a.Right - b.Right) < 1 && Math.Abs(a.Bottom - b.Bottom) < 1;
    var step = shapes.Zip(shapes.Skip(1), (a, b) => Math.Max(Math.Abs(a.Bottom - b.Bottom), Math.Abs(a.Width - b.Width))).Max();
    Check(Near(shapes[0], fullCard) && Near(shapes[^1], notch) && step < 6 && shapes.All(b => b.Left >= -0.1 && b.Right <= 360.1),
        $"перетікання «{style}»: від картки до смужки без стрибків (найбільший крок {step:0.0} px)");
}
PlayerWindow.Box scr = new(0, 0, 1920, 1080), win = new(200, 200, 1000, 800);
Check(PlayerWindow.VisibleShare(win, [], [scr]) == 1 && PlayerWindow.VisibleShare(win, [scr], [scr]) == 0
    && PlayerWindow.VisibleShare(win, [new(200, 200, 600, 800)], [scr]) == 0.5 && PlayerWindow.VisibleShare(new(-900, 0, -100, 800), [], [scr]) == 0,
    "видимість вікна: відкрите, закрите, наполовину, поза екраном");

Check(WidgetMath.MonthLead(new DateTime(2026, 12, 5)) == 1 && WidgetMath.MonthLead(new DateTime(2026, 2, 1)) == 6 && WidgetMath.MonthLead(new DateTime(2026, 6, 1)) == 0, "календар: з якого дня тижня починається місяць");
{
    var r = Rates.Parse("USD", """[{"exchangedate":"23.12.2026","rate_per_unit":45.1318},{"exchangedate":"22.12.2026","rate_per_unit":45.2383}]""");
    Check(r.Now == 45.1318 && Math.Abs(r.Change + 0.1065) < 1e-9 && r.Date == new DateTime(2026, 12, 23), "курс НБУ: останній день і зміна");
}
{
    var copy = Path.Combine(dir, "копія.json");
    var end = DateTime.Now;
    new Settings { IslandLook = "Glass", WeatherCity = "Львів", Swipes = true, TimerEnd = DateTime.Now.AddDays(-1) }.Export(copy);
    var s = new Settings { TimerEnd = end };
    Check(s.Import(copy) && s is { IslandLook: "Glass", WeatherCity: "Львів", Swipes: true } && s.TimerEnd == end, "копія налаштувань відновлюється, таймер лишається");
    File.WriteAllText(copy, "{}");
    Check(!s.Import(copy) && s.WeatherCity == "Львів", "чужий файл налаштувань не чіпає");
    File.WriteAllText(copy, """{"IslandMode":true,"Theme":null}""");
    Check(s.Import(copy) && s.IslandMode && s.Theme == "System", "копія старої версії: бракує полів — беремо типові");
}

Directory.Delete(dir, true);
{
    var f = Path.Combine(Path.GetTempPath(), "orbit-look-check.json");
    string After(string json) { File.WriteAllText(f, json); var s = new Settings(); s.Import(f); return s.IslandLook; }
    Check(After("""{"IslandMode":true,"IslandLook":"Black","BlurBackground":true}""") == "Tint" && After("""{"IslandMode":true,"IslandLook":"Black","BlurBackground":false}""") == "Black"
        && After("""{"IslandMode":true,"IslandLook":"Glass","BlurBackground":true}""") == "Glass", "старі налаштування: чорний з відтінком стає «Відтінком», решта як була");
    File.Delete(f);
}
{
    const string log = "# Журнал\r\n\r\n## [Не опубліковано]\r\n\r\n### Додано\r\n- **Вікно:** опис `X`\r\n  далі\r\n\r\n## [2.7.1] — 27.12.2026\r\n### Виправлено\r\n- Екран\r\n\r\n## [2.7.0] — 26.12.2026\r\n### Додано\r\n- Текст\r\n### Змінено\r\n- Запуск\r\n";
    string All(string? after, string upto) => string.Join(" | ", News.Since(log, after == null ? null : new(after), new(upto)).Select(p => $"{p.Version} {string.Join(", ", p.Items.Select(i => $"{i.Kind}={i.Text}"))}"));
    Check(All(null, "2.8.0") == "2.8.0 Додано=**Вікно:** опис X далі" && News.Since(log, new("2.7.0"), new("2.7.1")).Last().Date == "27.12.2026", "що нового: лише остання версія");
    Check(All("2.6.0", "2.8.0").StartsWith("2.8.0 ") && All("2.6.0", "2.8.0").EndsWith("| 2.7.1 Виправлено=Екран | 2.7.0 Додано=Текст, Змінено=Запуск"), "що нового: пропущені версії теж видно");
    Check(All("2.8.0", "2.8.0") == "" && News.Since("", null, new("2.8.0")).Count == 0, "що нового: порожньо, коли показувати нічого");
    var real = File.ReadAllText(Path.Combine(AppContext.BaseDirectory.Split("tests")[0], "CHANGELOG.md"));
    var version = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(AppContext.BaseDirectory.Split("tests")[0], "musisland.csproj")), "<Version>(.+?)<").Groups[1].Value;
    Check(News.Since(real, null, new(version)) is [var now] && now.Version == new Version(version) && now.Items.All(i => i.Kind != ""), $"у журналі описано версію {version}");
}
Console.WriteLine(bad == 0 ? "Усі перевірки пройдено." : $"{bad} помилок");
return bad == 0 ? 0 : 1;
