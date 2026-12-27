using System.Buffers;
using System.IO;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Text;

namespace Musisland;

public readonly record struct FileHit(string Path, bool Folder, int Score);

/// <summary>
/// Список імен файлів для пошуку. Один раз проходимо по папках (без прав адміністратора), далі Windows сама каже про зміни.
/// Імена лежать підряд малими літерами в одному масиві байтів: так і пам'яті йде мало, і пошук — одне швидке читання масиву.
/// Видалене з масиву не викидаємо: перед показом кожен результат перевіряється на диску.
/// </summary>
public sealed class FileIndex : IDisposable
{
    /// <summary>Names: імена через нульовий байт. Start[i] — де починається ім'я i, старший біт — папка. Parent[i] — номер папки, -1 — диск.</summary>
    sealed record Snap(byte[] Names, uint[] Start, int[] Parent)
    {
        public static readonly Snap Empty = new([], [], []);
        public int At(int i) => (int)(Start[i] & 0x7FFFFFFF);
        public bool Folder(int i) => Start[i] >> 31 != 0;
        public ReadOnlySpan<byte> Name(int i) => Names.AsSpan(At(i), (i + 1 < Start.Length ? At(i + 1) : Names.Length) - At(i) - 1);
        public string Path(int i)
        {
            var name = Encoding.UTF8.GetString(Name(i));
            return Parent[i] < 0 ? name : System.IO.Path.Combine(Path(Parent[i]), name);
        }
    }

    const int RecentMax = 20_000;
    volatile Snap _snap = Snap.Empty;
    readonly HashSet<string> _recent = new(StringComparer.OrdinalIgnoreCase); // нове після проходу
    readonly List<FileSystemWatcher> _watch = [];
    readonly CancellationTokenSource _stop = new();
    readonly AutoResetEvent _again = new(false);
    readonly string[] _roots, _skip;
    readonly string? _saved;

    public int Count => _snap.Start.Length;
    /// <summary>Уже можна шукати: зі збереженого списку чи після проходу.</summary>
    public bool Ready { get; private set; }
    /// <summary>Прохід завершено: видно й те, що змінилося, поки ORBIT не працював.</summary>
    public bool Fresh { get; private set; }
    public TimeSpan Took { get; private set; }

    /// <summary>saved — файл, у якому список переживає перезапуск.</summary>
    public FileIndex(IEnumerable<string>? roots = null, string? saved = null)
    {
        _saved = saved;
        _roots = [.. roots ?? DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name)];
        _skip = [.. SystemDirs.Where(s => !_roots.Any(r => r.StartsWith(s, StringComparison.OrdinalIgnoreCase)))]; // папку, яку попросили явно, не пропускаємо
        new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "FileIndex" }.Start();
    }

    void Run()
    {
        // Звичайним пріоритетом: це одне читання файлу, і людина може вже шукати
        if (_saved != null && Load(_saved) is { } old) { _snap = old; Ready = true; }
        var calm = Ready; // є збережений список — оновлюємо його неквапом, коли вже все запустилося
        SetThreadPriority(GetCurrentThread(), 0x00010000); // THREAD_MODE_BACKGROUND_BEGIN: диск спершу віддаємо іншим програмам
        foreach (var r in _roots) Watch(r); // спершу стежимо, потім проходимо: зміни посеред проходу не загубляться
        if (calm && _stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20))) return;
        while (!_stop.IsCancellationRequested)
        {
            string[] seen;
            lock (_recent) seen = [.. _recent];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (Walk(_roots, calm, _stop.Token) is not { } snap) return;
            _snap = snap;
            Took = clock.Elapsed;
            lock (_recent) _recent.ExceptWith(seen); // ці вже є в новому списку
            Ready = Fresh = calm = true;
            if (_saved != null) Save(_saved, snap);
            // Список вчасно оновлюють спостерігачі; повний прохід — лише коли змін забагато, і не частіше ніж раз на 10 хв
            _again.WaitOne();
            if (_stop.Token.WaitHandle.WaitOne(TimeSpan.FromMinutes(10))) return;
        }
    }

    // ---------- збережений список ----------

    const int Format = 0x4F524231; // «ORB1»; змінився вигляд файлу — змінити й число, старий тоді просто не прочитається

    void Save(string file, Snap s)
    {
        var tmp = file + ".tmp";
        try
        {
            using (var w = new BinaryWriter(new System.IO.Compression.DeflateStream(File.Create(tmp), System.IO.Compression.CompressionLevel.Fastest)))
            {
                w.Write(Format);
                w.Write(string.Join('|', _roots));
                w.Write(s.Names.Length);
                w.Write(s.Start.Length);
                w.Write(s.Names);
                w.Write(MemoryMarshal.AsBytes(s.Start.AsSpan()));
                w.Write(MemoryMarshal.AsBytes(s.Parent.AsSpan()));
            }
            lock (_watch) // пошук могли щойно вимкнути — тоді файл не потрібен
                if (_stop.IsCancellationRequested) File.Delete(tmp);
                else File.Move(tmp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // немає місця тощо: збережемо іншим разом
    }

    Snap? Load(string file)
    {
        try
        {
            using var r = new BinaryReader(new System.IO.Compression.DeflateStream(File.OpenRead(file), System.IO.Compression.CompressionMode.Decompress));
            if (r.ReadInt32() != Format || r.ReadString() != string.Join('|', _roots)) return null;
            var (bytes, count) = (r.ReadInt32(), r.ReadInt32());
            if (bytes is < 0 or > 1 << 30 || count < 0 || count > bytes) return null;
            var s = new Snap(new byte[bytes], new uint[count], new int[count]);
            r.BaseStream.ReadExactly(s.Names);
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(s.Start.AsSpan()));
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(s.Parent.AsSpan()));
            // Зіпсований файл не має валити пошук: імена йдуть підряд, папка завжди стоїть раніше за свій вміст
            for (var i = 0; i < count; i++)
                if (s.Parent[i] < -1 || s.Parent[i] >= i || (i == 0 ? s.At(0) != 0 : s.At(i) <= s.At(i - 1)) || s.At(i) >= bytes) return null;
            return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException) { return null; } // немає або не читається — зберемо наново
    }

    // ---------- прохід ----------

    static readonly SearchValues<string> Junk = SearchValues.Create(["node_modules", ".git", ".svn", ".vs", "__pycache__", ".venv", "site-packages", "$recycle.bin", "system volume information", "cache", ".cache", "obj"], StringComparison.OrdinalIgnoreCase);
    static readonly string[] SystemDirs = [Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData))!];

    bool Boring(string path)
    {
        foreach (var root in _skip)
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && (path.Length == root.Length || path[root.Length] == '\\')) return true;
        foreach (var part in path.AsSpan().Split('\\')) if (Junk.Contains(path[part])) return true;
        return false;
    }

    static readonly EnumerationOptions Quiet = new() { IgnoreInaccessible = true, AttributesToSkip = 0, BufferSize = 65536 };

    /// <summary>calm — займати не більш як третину одного ядра.</summary>
    Snap? Walk(string[] roots, bool calm, CancellationToken stop)
    {
        // Місце одразу під минулий розмір із запасом: інакше масиви подвоювалися б і пам'яті на мить ішло вдвічі більше
        var room = Math.Max(1 << 16, Count + Count / 16);
        var names = new ArrayBufferWriter<byte>(Math.Max(1 << 20, _snap.Names.Length + _snap.Names.Length / 16));
        var (start, parent) = (new List<uint>(room), new List<int>(room));
        var work = System.Diagnostics.Stopwatch.StartNew();
        var todo = new Stack<(int Id, string Path)>();
        int Add(ReadOnlySpan<char> name, int up, bool folder)
        {
            Span<char> low = stackalloc char[300];
            var n = name.Length <= 300 ? name.ToLowerInvariant(low) : 0;
            start.Add((uint)names.WrittenCount | (folder ? 1u << 31 : 0));
            parent.Add(up);
            var to = names.GetSpan(n * 3 + 1);
            var len = Encoding.UTF8.GetBytes(low[..Math.Max(0, n)], to);
            to[len] = 0;
            names.Advance(len + 1);
            return start.Count - 1;
        }
        foreach (var r in roots) todo.Push((Add(r, -1, true), r));
        while (todo.TryPop(out var dir))
        {
            if (stop.IsCancellationRequested) return null;
            if (calm && work.ElapsedMilliseconds >= 20) { Thread.Sleep(40); work.Restart(); }
            try
            {
                foreach (var _ in new FileSystemEnumerable<bool>(dir.Path, (ref FileSystemEntry e) =>
                {
                    if (!Wanted(ref e)) return false;
                    var id = Add(e.FileName, dir.Id, e.IsDirectory);
                    if (e.IsDirectory) todo.Push((id, e.ToFullPath()));
                    return true;
                }, Quiet)) { }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // папка зникла чи диск від'єднали
        }
        return new Snap(names.WrittenSpan.ToArray(), [.. start], [.. parent]);
    }

    bool Wanted(ref FileSystemEntry e)
    {
        if ((e.Attributes & FileAttributes.Hidden) != 0) return false;
        if (!e.IsDirectory) return true;
        if ((e.Attributes & FileAttributes.ReparsePoint) != 0 && e.ToFileSystemInfo().LinkTarget != null) return false; // посилання водили б по колу; папки OneDrive лишаються
        return !Boring(e.ToFullPath());
    }

    // ---------- зміни ----------

    void Watch(string root)
    {
        try
        {
            var w = new FileSystemWatcher(root) { IncludeSubdirectories = true, InternalBufferSize = 65536, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            w.Created += (_, e) => Arrived(e.FullPath);
            w.Renamed += (_, e) => { Gone(e.OldFullPath); Arrived(e.FullPath); };
            w.Deleted += (_, e) => Gone(e.FullPath);
            w.Error += (_, _) => _again.Set(); // змін більше, ніж влазить у буфер, — пройдемо наново
            w.EnableRaisingEvents = true;
            lock (_watch) { if (_stop.IsCancellationRequested) w.Dispose(); else _watch.Add(w); }
        }
        catch (Exception e) when (e is IOException or ArgumentException) { } // мережевий чи знятий диск: лишиться сам прохід
    }

    void Gone(string path) { lock (_recent) _recent.Remove(path); }

    void Arrived(string path)
    {
        if (Boring(path) || !Remember(path) || !Directory.Exists(path)) return;
        // Перенесена папка: про її вміст Windows окремо не каже
        Task.Run(() =>
        {
            try { foreach (var p in Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true })) if (_stop.IsCancellationRequested || !Boring(p) && !Remember(p)) return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        });
    }

    bool Remember(string path)
    {
        lock (_recent)
        {
            if (_recent.Count < RecentMax) { _recent.Add(path); return true; }
        }
        _again.Set();
        return false;
    }

    // ---------- пошук ----------

    static readonly string[] Home = [.. new[] { Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic }
        .Select(Environment.GetFolderPath).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")).Where(p => p.Length > 0).Select(p => p.ToLowerInvariant() + "\\")];
    static readonly HashSet<string> Dull = [".dll", ".pdb", ".obj", ".pyc", ".map", ".tmp", ".log", ".lock", ".cache", ".mui", ".nupkg", ".resx", ".ini", ".dat"];

    /// <summary>Найкращі збіги. Усі слова мають бути в імені або в назвах папок над ним, хоча б одне — в імені.</summary>
    public List<FileHit> Search(string query, int max, Func<string, int>? bonus = null, CancellationToken stop = default)
    {
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderByDescending(w => w.Length).Select(Encoding.UTF8.GetBytes).ToArray();
        if (words.Length == 0) return [];
        var (snap, best) = (_snap, new PriorityQueue<int, int>());
        var names = snap.Names.AsSpan();
        for (var w = 0; w < words.Length; w++) // кожне слово може бути саме тим, що в імені
        for (int at = 0, id = 0; ;)
        {
            var hit = names[at..].IndexOf(words[w]);
            if (hit < 0 || stop.IsCancellationRequested) break;
            at += hit;
            id = Owner(snap, id, at);
            var name = snap.Name(id);
            if (snap.Parent[id] >= 0 && Rest(snap, id, words, w))
            {
                var score = Score(name, words[w]);
                if (best.Count < 300) best.Enqueue(id, score);
                else best.EnqueueDequeue(id, score);
            }
            at = snap.At(id) + name.Length + 1;
        }
        if (stop.IsCancellationRequested) return [];
        var found = new List<FileHit>();
        while (best.TryDequeue(out var id, out var score)) found.Add(new(snap.Path(id), snap.Folder(id), score));
        lock (_recent)
            foreach (var p in _recent)
            {
                var name = Encoding.UTF8.GetBytes(Path.GetFileName(p).ToLowerInvariant());
                if (words.FirstOrDefault(w => name.AsSpan().IndexOf(w) >= 0) is not { } own) continue;
                var low = Encoding.UTF8.GetBytes(p.ToLowerInvariant());
                if (words.All(w => low.AsSpan().IndexOf(w) >= 0)) found.Add(new(p.ToLowerInvariant(), false, Score(name, own)));
            }
        var result = new List<FileHit>();
        var folders = new Dictionary<string, string?>();
        foreach (var f in found.Select(f => f with { Score = f.Score + Place(f.Path) + (bonus?.Invoke(f.Path) ?? 0) }).OrderByDescending(f => f.Score).ThenBy(f => f.Path.Length).DistinctBy(f => f.Path))
        {
            if (stop.IsCancellationRequested) return [];
            if (Real(f.Path, folders, out var folder) is { } path) result.Add(f with { Path = path, Folder = folder }); // null — уже видалено
            if (result.Count == max) break;
        }
        return result;
    }

    static int Owner(Snap s, int from, int at)
    {
        for (var step = 0; step < 16; step++, from++) if (from + 1 >= s.Start.Length || s.At(from + 1) > at) return from;
        int lo = from, hi = s.Start.Length - 1;
        while (lo < hi) { var mid = (lo + hi + 1) >>> 1; if (s.At(mid) <= at) lo = mid; else hi = mid - 1; }
        return lo;
    }

    /// <summary>Решта слів — в імені чи в папках над ним. Якщо в імені є й попереднє слово, цей запис уже рахували.</summary>
    static bool Rest(Snap s, int id, byte[][] words, int own)
    {
        for (var w = 0; w < words.Length; w++)
        {
            if (w == own) continue;
            if (w < own && s.Name(id).IndexOf(words[w]) >= 0) return false;
            var i = id;
            while (i >= 0 && s.Name(i).IndexOf(words[w]) < 0) i = s.Parent[i];
            if (i < 0) return false;
        }
        return true;
    }

    static int Score(ReadOnlySpan<byte> name, ReadOnlySpan<byte> word)
    {
        var at = name.IndexOf(word);
        var end = at + word.Length;
        var score = at == 0 ? 80 : name[at - 1] is (byte)' ' or (byte)'-' or (byte)'_' or (byte)'.' or (byte)'(' ? 60 : 30;
        if (at == 0 && (end == name.Length || name[end..].LastIndexOf((byte)'.') == 0)) score += 40; // уся назва, з розширенням чи без
        return score - Math.Min(30, (name.Length - word.Length) / 2);
    }

    static int Place(string path)
    {
        var score = -3 * path.AsSpan().Count('\\');
        foreach (var h in Home) if (path.StartsWith(h, StringComparison.Ordinal)) { score += 25; break; }
        return Dull.Contains(Path.GetExtension(path)) ? score - 80 : score;
    }

    /// <summary>Шлях так, як він записаний на диску (у нас лише малі літери). null — такого вже немає.</summary>
    static string? Real(string path, Dictionary<string, string?> folders, out bool folder)
    {
        folder = false;
        if (Path.GetDirectoryName(path) is not { } up) return path.ToUpperInvariant();
        if (!folders.TryGetValue(up, out var real)) real = folders[up] = Real(up, folders, out _);
        if (real == null) return null;
        var h = FindFirstFileW(@"\\?\" + Path.Combine(real, Path.GetFileName(path)), out var d);
        if (h == -1) return null;
        FindClose(h);
        folder = ((FileAttributes)d.Attributes & FileAttributes.Directory) != 0;
        return Path.Combine(real, d.Name);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _again.Set();
        lock (_watch) { foreach (var w in _watch) w.Dispose(); _watch.Clear(); }
        _snap = Snap.Empty;
        lock (_recent) _recent.Clear();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct FindData
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint SizeHigh, SizeLow, R0, R1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Short;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint FindFirstFileW(string path, out FindData data);
    [DllImport("kernel32.dll")] static extern bool FindClose(nint h);
    [DllImport("kernel32.dll")] static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool SetThreadPriority(nint h, int priority);
}
