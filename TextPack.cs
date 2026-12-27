using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Musisland;

/// <summary>
/// Файли для читання тексту зі знімка: у програму не входять, завантажуються на прохання людини з нашого ж репозиторію (незмінна мітка text-1).
/// Відбитки записані тут, тож підмінений чи обірваний файл не приживеться.
/// </summary>
static class TextPack
{
    public const string Find = "det.onnx", Read = "rec.onnx", Engine = "onnxruntime.dll";
    /// <param name="Load">Скільки байтів завантажувати (рушій їде стиснутим).</param>
    record Part(string Name, string From, long Load, long Size, string Sha256);
    static readonly Part[] Parts =
    [
        new(Find, "det.onnx", 4826518, 4826518, "a431985659dc921974177a95adcfbb90fd9e51989a5e04d70d0b75f597b6e61d"),
        new(Read, "rec.onnx", 7887627, 7887627, "b3018ef2b09a0250b6e0c8e871c927098363e5fd4df890cc68e8358eb0aaf1bd"),
        new(Engine, "onnxruntime.zip", 7192504, 20602168, "348c3d29d6995eee37e3451825eaddb7ea7400be3afda6ca2286b12bc775f042"),
    ];
    public static readonly int Megabytes = (int)Math.Round(Parts.Sum(p => p.Load) / 1e6);

    static readonly string Folder = Path.Combine(Settings.Folder, "text");
    public static string At(string name) => Path.Combine(Folder, name);

    public static bool Ready => Parts.All(p => new FileInfo(At(p.Name)) is { Exists: true } f && f.Length == p.Size);
    /// <summary>Чи показувати кнопку: увімкнено, і файли на місці.</summary>
    public static bool On => Settings.Current.ShotText && Ready;

    static Task<bool>? _running;
    public static bool Loading => _running is { IsCompleted: false };
    /// <summary>0…1. Приходить із чужого потоку.</summary>
    public static event Action<double>? Progress;

    /// <summary>Завантажує те, чого бракує. Другий виклик чекає на перший.</summary>
    public static Task<bool> GetAsync() => Loading ? _running! : _running = Task.Run(Load);

    static async Task<bool> Load()
    {
        var root = $"https://raw.githubusercontent.com/{Updater.Repo}/text-1/ocr/";
#if DEBUG
        root = Environment.GetEnvironmentVariable("MUSISLAND_TEXTPACK") ?? root;
#endif
        try
        {
            Directory.CreateDirectory(Folder);
            using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            using var http = new HttpClient();
            double all = Parts.Sum(p => p.Load), got = 0;
            foreach (var p in Parts)
            {
                if (File.Exists(At(p.Name)) && Same(await File.ReadAllBytesAsync(At(p.Name), stop.Token), p)) { got += p.Load; continue; }
                using var answer = await http.GetAsync(root + p.From, HttpCompletionOption.ResponseHeadersRead, stop.Token);
                answer.EnsureSuccessStatusCode();
                using var from = await answer.Content.ReadAsStreamAsync(stop.Token);
                var bytes = new byte[p.Load];
                for (var at = 0; at < bytes.Length;)
                {
                    var n = await from.ReadAsync(bytes.AsMemory(at), stop.Token);
                    if (n == 0) return false; // обірвалося
                    at += n;
                    Progress?.Invoke((got += n) / all);
                }
                if (p.From.EndsWith(".zip")) bytes = Unpack(bytes, p);
                if (!Same(bytes, p)) return false;
                await File.WriteAllBytesAsync(At(p.Name) + ".new", bytes, stop.Token);
                File.Move(At(p.Name) + ".new", At(p.Name), overwrite: true);
            }
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException) { return false; }
    }

    static byte[] Unpack(byte[] zip, Part p)
    {
        using var from = (new ZipArchive(new MemoryStream(zip)).GetEntry(p.Name) ?? throw new InvalidDataException()).Open();
        var to = new byte[p.Size];
        from.ReadExactly(to);
        return to;
    }

    static bool Same(byte[] bytes, Part p) => Convert.ToHexString(SHA256.HashData(bytes)).Equals(p.Sha256, StringComparison.OrdinalIgnoreCase);

    static IntPtr _engine;

    /// <summary>Підключає рушій один раз. Саме повним шляхом: у System32 лежить інший onnxruntime.dll, від Windows, старий.</summary>
    public static void Start()
    {
        if (_engine != IntPtr.Zero) return;
        var p = Parts.First(x => x.Name == Engine);
        if (!Same(File.ReadAllBytes(At(Engine)), p)) { File.Delete(At(Engine)); throw new InvalidDataException("onnxruntime.dll"); } // тепер Ready = false, і налаштування завантажать наново
        _engine = NativeLibrary.Load(At(Engine));
    }
}
