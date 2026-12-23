using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Logging;

namespace Musisland;

// ORBIT AirBridge: передача файлів у локальній мережі, сумісна з LocalSend v2 (на iPhone — застосунок LocalSend).
// Реалізовано з нуля за публічним описом протоколу; перевірено на реальному iPhone (prototypes/airbridge).

public record DeviceInfo(string Alias, string Version, string? DeviceModel, string? DeviceType, string? Fingerprint,
    int? Port, string? Protocol, bool? Download, bool? Announce = null);
public record FileDto(string Id, string FileName, long Size, string FileType, string? Sha256, string? Preview, JsonElement? Metadata);
record PrepareRequest(DeviceInfo Info, Dictionary<string, FileDto> Files);
record PrepareResponse(string SessionId, Dictionary<string, string> Files);

/// <summary>Знайдений пристрій. Fingerprint — SHA-256 його TLS-сертифіката.</summary>
public sealed record Peer(DeviceInfo Info, string Ip)
{
    public string Fingerprint => Info.Fingerprint ?? "";
    public bool IsPhone => Info.DeviceType is "mobile";
    public string Url => $"{Info.Protocol ?? "https"}://{Ip}:{Info.Port ?? AirBridge.Port}";
}

/// <summary>Запит на прийом. CertFingerprint — відбиток клієнтського сертифіката (його не підробити без ключа).</summary>
public sealed record IncomingRequest(string Alias, string? DeviceModel, string Ip, string? CertFingerprint, IReadOnlyList<FileDto> Files)
{
    public long Total => Files.Sum(f => f.Size);
}

public enum TransferState { Asking, Running, Done, Cancelled, Rejected, Failed }

public sealed class Transfer
{
    public bool Incoming { get; init; }
    public string Peer { get; init; } = "";
    public int Files { get; init; }
    public long Total { get; init; }
    public long Done;
    public string Current = "";
    public TransferState State;
    public string? Error;
    public readonly List<string> Saved = [];
    public readonly Stopwatch Clock = Stopwatch.StartNew();
    public double Fraction => Total > 0 ? Math.Clamp((double)Done / Total, 0, 1) : State == TransferState.Done ? 1 : 0;
    public double MbPerSec => Clock.Elapsed.TotalSeconds > 0.5 ? Done / Clock.Elapsed.TotalSeconds / (1 << 20) : 0;
}

public sealed class AirBridge
{
    public const int Port = 53317;
    const string Api = "/api/localsend/v2";
    static readonly IPAddress Group = IPAddress.Parse("224.0.0.167");
    static readonly JsonSerializerOptions J = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    static readonly string KeyPath = Path.Combine(Settings.Folder, "airbridge-key.bin");

    readonly ConcurrentDictionary<string, Peer> _peers = new();
    readonly ConcurrentDictionary<string, string> _pins = new(); // "ip:port" → очікуваний відбиток
    readonly object _lock = new();
    X509Certificate2 _cert = null!;
    HttpClient _http = null!;
    WebApplication? _web;
    UdpClient? _udp;
    Session? _session;           // вхідна сесія
    Transfer? _current;          // поточна передача (одна за раз)
    CancellationTokenSource? _outCts;
    string? _outSession;
    IPAddress? _outIp;
    volatile bool _peerCancelled;

    /// <summary>Лише для самоперевірки: слухати тільки цей ПК на окремому порту, без пошуку пристроїв.</summary>
    internal int? TestPort { get; init; }
    public string Alias { get; set; } = Environment.MachineName;
    public string SaveDir { get; set; } = "";
    public string Fingerprint { get; private set; } = "";
    public bool Running => _web != null;
    /// <summary>Рішення про прийом (UI питає людину або перевіряє довірений пристрій). Викликається не з UI-потоку.</summary>
    public Func<IncomingRequest, CancellationToken, Task<bool>> Ask { get; set; } = (_, _) => Task.FromResult(false);
    public event Action? PeersChanged;
    public event Action<Transfer>? TransferChanged;
    public IReadOnlyCollection<Peer> Peers => _peers.Values.ToList();
    public Transfer? Current => _current;

    sealed class Session
    {
        public required string Id;
        public required IPAddress Ip;
        public required Dictionary<string, (FileDto File, string Token)> Files;
        public required Transfer Transfer;
        public readonly HashSet<string> Done = [];
        public readonly CancellationTokenSource Cts = new();
        public DateTime LastActivity = DateTime.UtcNow;
    }

    // ---------- запуск і зупинка ----------

    public async Task StartAsync()
    {
        if (_web != null) return;
        _cert = LoadOrCreateCert();
        Fingerprint = Convert.ToHexString(SHA256.HashData(_cert.RawData));
        _http = CreateHttp();
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = null; // великі відео
            void Secure(ListenOptions l) => l.UseHttps(new HttpsConnectionAdapterOptions
            {
                ServerCertificate = _cert,
                // Клієнтський сертифікат — це «паспорт» пристрою: за ним впізнаємо довірені пристрої
                ClientCertificateMode = Microsoft.AspNetCore.Server.Kestrel.Https.ClientCertificateMode.AllowCertificate,
                ClientCertificateValidation = (_, _, _) => true,
            });
            if (TestPort is { } test) k.ListenLocalhost(test, Secure); else k.ListenAnyIP(Port, Secure);
        });
        var app = b.Build();
        app.MapGet(Api + "/info", () => Results.Json(Me(), J));
        app.MapPost(Api + "/register", async (HttpContext ctx) =>
        {
            var info = await ReadJson<DeviceInfo>(ctx);
            if (info != null) AddPeer(info with { Fingerprint = ClientFingerprint(ctx) ?? info.Fingerprint }, RemoteIp(ctx).ToString());
            return Results.Json(Me(), J);
        });
        app.MapPost(Api + "/prepare-upload", (Delegate)PrepareUpload);
        app.MapPost(Api + "/upload", (Delegate)Upload);
        app.MapPost(Api + "/cancel", (Delegate)CancelFromPeer);
        await app.StartAsync();
        _web = app;
        if (TestPort != null) return;
        StartDiscovery();
        await AnnounceAsync();
    }

    public async Task StopAsync()
    {
        Cancel();
        _udp?.Dispose();
        _udp = null;
        if (_web is { } web) { _web = null; await web.StopAsync(); await web.DisposeAsync(); }
        _peers.Clear();
        PeersChanged?.Invoke();
    }

    public async Task ScanAsync()
    {
        _peers.Clear();
        PeersChanged?.Invoke();
        await AnnounceAsync();
    }

    /// <summary>Скасувати поточну передачу (будь-якого напрямку).</summary>
    public void Cancel()
    {
        _outCts?.Cancel();
        lock (_lock) _session?.Cts.Cancel();
    }

    // ---------- сертифікат (ключ зашифровано DPAPI для поточного користувача) ----------

    static X509Certificate2 LoadOrCreateCert()
    {
        try
        {
            if (File.Exists(KeyPath))
                return X509CertificateLoader.LoadPkcs12(ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), null, DataProtectionScope.CurrentUser), null);
        }
        catch (CryptographicException) { /* ключ пошкоджено або з іншого облікового запису — створимо новий */ }
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=ORBIT AirBridge", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var c = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        var pfx = c.Export(X509ContentType.Pfx);
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllBytes(KeyPath, ProtectedData.Protect(pfx, null, DataProtectionScope.CurrentUser));
        return X509CertificateLoader.LoadPkcs12(pfx, null);
    }

    HttpClient CreateHttp()
    {
        var h = new HttpClientHandler
        {
            // LocalSend по HTTPS вимагає клієнтський сертифікат (перевірено на iPhone)
            ClientCertificateOptions = ClientCertificateOption.Manual,
            ClientCertificates = { _cert },
            // Сертифікати самопідписані: звіряємо відбиток, отриманий під час пошуку
            ServerCertificateCustomValidationCallback = (req, cert, _, _) =>
                cert != null && (req.RequestUri == null || !_pins.TryGetValue(req.RequestUri.Authority, out var expected)
                    || string.Equals(Convert.ToHexString(SHA256.HashData(cert.RawData)), expected, StringComparison.OrdinalIgnoreCase)),
        };
        return new HttpClient(h) { Timeout = Timeout.InfiniteTimeSpan };
    }

    DeviceInfo Me(bool? announce = null) => new(Alias, "2.1", "Windows", "desktop", Fingerprint, Port, "https", false, announce);

    // ---------- пошук ----------

    static IEnumerable<IPAddress> LocalIPv4() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.SupportsMulticast)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address);

    void StartDiscovery()
    {
        var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
        foreach (var ip in LocalIPv4())
            try { udp.JoinMulticastGroup(Group, ip); } catch (SocketException) { /* інтерфейс без multicast */ }
        _udp = udp;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                UdpReceiveResult r;
                try { r = await udp.ReceiveAsync(); }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { return; }
                DeviceInfo? info;
                try { info = JsonSerializer.Deserialize<DeviceInfo>(r.Buffer, J); } catch (JsonException) { continue; }
                if (info?.Fingerprint == null || info.Fingerprint == Fingerprint) continue;
                var ip = r.RemoteEndPoint.Address.ToString();
                AddPeer(info, ip);
                if (info.Announce == true) _ = ReplyTo(info, ip);
            }
        });
    }

    void AddPeer(DeviceInfo info, string ip)
    {
        if (string.IsNullOrEmpty(info.Fingerprint) || info.Fingerprint == Fingerprint) return;
        var peer = new Peer(info, ip);
        _peers[info.Fingerprint] = peer;
        _pins[new Uri(peer.Url).Authority] = info.Fingerprint;
        PeersChanged?.Invoke();
    }

    async Task ReplyTo(DeviceInfo info, string ip)
    {
        try
        {
            using var cts = new CancellationTokenSource(3000);
            (await _http.PostAsJsonAsync($"{info.Protocol ?? "https"}://{ip}:{info.Port ?? Port}{Api}/register", Me(), J, cts.Token)).Dispose();
        }
        catch (Exception) { await SendMulticast(Me(announce: false)); } // запасний шлях за протоколом
    }

    Task AnnounceAsync() => SendMulticast(Me(announce: true));

    static async Task SendMulticast(DeviceInfo info)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(info, J);
        foreach (var ip in LocalIPv4())
        {
            try
            {
                using var s = new UdpClient(new IPEndPoint(ip, 0));
                s.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
                await s.SendAsync(bytes, new IPEndPoint(Group, Port));
            }
            catch (SocketException) { }
        }
    }

    // ---------- прийом ----------

    static IPAddress RemoteIp(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress ?? IPAddress.None;
        return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
    }

    static string? ClientFingerprint(HttpContext ctx) =>
        ctx.Connection.ClientCertificate is { } c ? Convert.ToHexString(SHA256.HashData(c.RawData)) : null;

    static async Task<T?> ReadJson<T>(HttpContext ctx) where T : class
    {
        try { return await JsonSerializer.DeserializeAsync<T>(ctx.Request.Body, J); }
        catch (JsonException) { return null; }
    }

    async Task<IResult> PrepareUpload(HttpContext ctx)
    {
        var req = await ReadJson<PrepareRequest>(ctx);
        if (req?.Info == null || req.Files == null || req.Files.Count == 0 || req.Files.Values.Any(f => f.Size < 0 || string.IsNullOrEmpty(f.FileName)))
            return Results.StatusCode(400);
        var ip = RemoteIp(ctx);
        lock (_lock)
        {
            if (_current is { State: TransferState.Asking or TransferState.Running }) return Results.StatusCode(409);
            if (_session != null && DateTime.UtcNow - _session.LastActivity < TimeSpan.FromMinutes(2)) return Results.StatusCode(409);
            _session = null;
        }
        var t = new Transfer { Incoming = true, Peer = req.Info.Alias, Files = req.Files.Count, Total = req.Files.Values.Sum(f => f.Size), State = TransferState.Asking };
        Publish(t);
        bool accept;
        using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted))
        {
            wait.CancelAfter(TimeSpan.FromSeconds(60));
            try { accept = await Ask(new IncomingRequest(req.Info.Alias, req.Info.DeviceModel, ip.ToString(), ClientFingerprint(ctx), req.Files.Values.ToList()), wait.Token); }
            catch (OperationCanceledException) { accept = false; }
        }
        if (!accept) { t.State = TransferState.Rejected; Publish(t); return Results.StatusCode(403); }
        Directory.CreateDirectory(SaveDir);
        var s = new Session
        {
            Id = Guid.NewGuid().ToString("N"), Ip = ip, Transfer = t,
            Files = req.Files.ToDictionary(kv => kv.Key, kv => (kv.Value, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)))),
        };
        lock (_lock)
        {
            if (_session != null) return Results.StatusCode(409);
            _session = s;
        }
        t.State = TransferState.Running;
        Publish(t);
        return Results.Json(new PrepareResponse(s.Id, s.Files.ToDictionary(kv => kv.Key, kv => kv.Value.Token)), J);
    }

    async Task<IResult> Upload(HttpContext ctx)
    {
        string? sid = ctx.Request.Query["sessionId"], fid = ctx.Request.Query["fileId"], token = ctx.Request.Query["token"];
        if (sid == null || fid == null || token == null) return Results.StatusCode(400);
        Session? s;
        FileDto file;
        lock (_lock)
        {
            s = _session;
            if (s == null || s.Id != sid || !s.Ip.Equals(RemoteIp(ctx)) || !s.Files.TryGetValue(fid, out var entry) || entry.Token != token || s.Done.Contains(fid))
                return Results.StatusCode(403);
            file = entry.File;
            s.LastActivity = DateTime.UtcNow;
        }
        var t = s.Transfer;
        t.Current = file.FileName;
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(s.Cts.Token, ctx.RequestAborted);
        var part = Path.Combine(SaveDir, $".{Guid.NewGuid():N}.part");
        string? final = null;
        var startDone = t.Done;
        try
        {
            long got = 0, lastPublish = 0;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var fs = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous))
            {
                var buf = new byte[1 << 20];
                int n;
                while ((n = await ctx.Request.Body.ReadAsync(buf, abort.Token)) > 0)
                {
                    got += n;
                    if (got > file.Size) return Fail(t, 400, "Файл більший за заявлений розмір");
                    sha.AppendData(buf, 0, n);
                    await fs.WriteAsync(buf.AsMemory(0, n), abort.Token);
                    t.Done = startDone + got;
                    if (t.Clock.ElapsedMilliseconds - lastPublish > 250) { lastPublish = t.Clock.ElapsedMilliseconds; s.LastActivity = DateTime.UtcNow; Publish(t); }
                }
            }
            if (got != file.Size) return Fail(t, 400, $"Отримано {got} з {file.Size} байт");
            var hash = Convert.ToHexString(sha.GetHashAndReset());
            if (!string.IsNullOrEmpty(file.Sha256) && !hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) return Fail(t, 422, "Контрольна сума не збігається");
            final = MoveToUnique(part, SaveDir, SafeName(file.FileName));
            lock (_lock)
            {
                t.Saved.Add(final);
                s.Done.Add(fid);
                if (s.Done.Count == s.Files.Count && _session == s) { _session = null; t.State = TransferState.Done; }
            }
            Publish(t);
            return Results.Ok();
        }
        catch (OperationCanceledException) { return Fail(t, 500, null, TransferState.Cancelled); }
        catch (IOException e) { return Fail(t, 500, e.Message); }
        finally
        {
            if (final == null)
            {
                try { File.Delete(part); } catch (IOException) { }
                lock (_lock) if (_session == s) _session = null; // невдалий файл завершує сесію, щоб не блокувати наступну
            }
        }
    }

    IResult Fail(Transfer t, int code, string? why, TransferState state = TransferState.Failed)
    {
        if (t.State is TransferState.Running) { t.State = state; t.Error = why; Publish(t); }
        return Results.StatusCode(code);
    }

    IResult CancelFromPeer(HttpContext ctx)
    {
        var sid = (string?)ctx.Request.Query["sessionId"];
        var ip = RemoteIp(ctx);
        lock (_lock)
        {
            // Отримувач скасував нашу відправку (iPhone шле /cancel на сервер відправника — перевірено)
            if (_outSession != null && _outSession == sid && ip.Equals(_outIp))
            {
                _peerCancelled = true;
                _outCts?.Cancel();
                return Results.Ok();
            }
            if (_session == null || _session.Id != sid || !_session.Ip.Equals(ip)) return Results.StatusCode(403);
            _session.Cts.Cancel();
            if (_session.Transfer.State == TransferState.Running) _session.Transfer.State = TransferState.Cancelled;
            Publish(_session.Transfer);
            _session = null;
        }
        return Results.Ok();
    }

    void Publish(Transfer t)
    {
        _current = t;
        TransferChanged?.Invoke(t);
    }

    // ---------- безпечні імена ----------

    /// <summary>Лише ім'я файла: ніяких «..\», дисків, зарезервованих імен Windows і заборонених символів.</summary>
    // shortcut: підпапки від відправника сплющуються; зберігати структуру — коли знадобиться передача папок
    public static string SafeName(string name)
    {
        name = name.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.', ' ');
        if (name.Length == 0) name = "file";
        if (name.Length > 200) name = name[..(200 - Path.GetExtension(name).Length)] + Path.GetExtension(name);
        if (Regex.IsMatch(Path.GetFileNameWithoutExtension(name), @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])$", RegexOptions.IgnoreCase)) name = "_" + name;
        return name;
    }

    /// <summary>Ніколи не перезаписує: «фото.jpg» → «фото (1).jpg» → «фото (2).jpg»…</summary>
    public static string MoveToUnique(string part, string dir, string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (var i = 0; ; i++)
        {
            var target = Path.Combine(dir, i == 0 ? name : $"{stem} ({i}){ext}");
            if (File.Exists(target) || Directory.Exists(target)) continue;
            try { File.Move(part, target, overwrite: false); return target; }
            catch (IOException) when (File.Exists(target)) { } // хтось встиг створити — пробуємо наступне
        }
    }

    // ---------- відправка ----------

    /// <summary>Надіслати файли (папки розгортаються). Повертає підсумок для показу.</summary>
    public async Task<Transfer> SendAsync(Peer peer, IEnumerable<string> paths)
    {
        var list = new List<FileInfo>();
        foreach (var p in paths)
        {
            if (File.Exists(p)) list.Add(new FileInfo(p));
            else if (Directory.Exists(p)) list.AddRange(Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Select(f => new FileInfo(f)));
        }
        var t = new Transfer { Incoming = false, Peer = peer.Info.Alias, Files = list.Count, Total = list.Sum(f => f.Length) };
        lock (_lock)
        {
            if (_current is { State: TransferState.Asking or TransferState.Running }) { t.State = TransferState.Failed; t.Error = "Уже йде інша передача"; return t; }
            _current = t;
        }
        if (list.Count == 0) { t.State = TransferState.Failed; t.Error = "Немає файлів"; Publish(t); return t; }
        using var cts = new CancellationTokenSource();
        _outCts = cts;
        _peerCancelled = false;
        var ct = cts.Token;
        try
        {
            t.State = TransferState.Asking;
            t.Current = "Рахую контрольні суми…";
            Publish(t);
            var dtos = new List<(FileInfo Fi, FileDto Dto)>();
            foreach (var fi in list)
            {
                string hash;
                await using (var fs = fi.OpenRead()) hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
                dtos.Add((fi, new FileDto(Guid.NewGuid().ToString("N"), fi.Name, fi.Length, MimeOf(fi.Extension), hash, null,
                    JsonSerializer.SerializeToElement(new { modified = fi.LastWriteTimeUtc.ToString("O"), accessed = fi.LastAccessTimeUtc.ToString("O") }))));
            }
            t.Current = "Чекаю підтвердження на пристрої…";
            Publish(t);
            var body = new PrepareRequest(Me(), dtos.ToDictionary(d => d.Dto.Id, d => d.Dto));
            using var r = await _http.PostAsJsonAsync($"{peer.Url}{Api}/prepare-upload", body, J, ct);
            if (r.StatusCode == HttpStatusCode.NoContent) { t.State = TransferState.Done; Publish(t); return t; }
            if (!r.IsSuccessStatusCode)
            {
                t.State = r.StatusCode == HttpStatusCode.Forbidden ? TransferState.Rejected : TransferState.Failed;
                t.Error = StatusText((int)r.StatusCode);
                Publish(t);
                return t;
            }
            var prep = await r.Content.ReadFromJsonAsync<PrepareResponse>(J, ct) ?? throw new HttpRequestException("Порожня відповідь");
            lock (_lock) { _outSession = prep.SessionId; _outIp = IPAddress.TryParse(peer.Ip, out var ip) ? ip : null; }
            t.State = TransferState.Running;
            foreach (var (fi, dto) in dtos)
            {
                if (!prep.Files.TryGetValue(dto.Id, out var token)) continue; // отримувач узяв не все
                t.Current = dto.FileName;
                var url = $"{peer.Url}{Api}/upload?sessionId={Uri.EscapeDataString(prep.SessionId)}&fileId={Uri.EscapeDataString(dto.Id)}&token={Uri.EscapeDataString(token)}";
                await using var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var start = t.Done;
                long last = 0;
                var content = new StreamContent(new ProgressStream(fs, got =>
                {
                    t.Done = start + got;
                    if (t.Clock.ElapsedMilliseconds - last > 250) { last = t.Clock.ElapsedMilliseconds; Publish(t); }
                }), 1 << 20);
                content.Headers.ContentLength = dto.Size;
                content.Headers.ContentType = new("application/octet-stream");
                using var up = await _http.PostAsync(url, content, ct);
                if (_peerCancelled) throw new OperationCanceledException();
                if (!up.IsSuccessStatusCode) { t.State = TransferState.Failed; t.Error = StatusText((int)up.StatusCode); Publish(t); return t; }
                t.Saved.Add(fi.FullName);
            }
            t.State = TransferState.Done;
            Publish(t);
        }
        catch (OperationCanceledException)
        {
            t.State = TransferState.Cancelled;
            t.Error = _peerCancelled ? "Скасовано на пристрої" : null;
            Publish(t);
            if (!_peerCancelled && _outSession is { } sid)
                try
                {
                    using var c = new CancellationTokenSource(3000);
                    (await _http.PostAsync($"{peer.Url}{Api}/cancel?sessionId={Uri.EscapeDataString(sid)}", null, c.Token)).Dispose();
                }
                catch (Exception) { }
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            t.State = TransferState.Failed;
            t.Error = "Пристрій недоступний";
            Publish(t);
        }
        finally
        {
            lock (_lock) { _outSession = null; _outIp = null; }
            _outCts = null;
        }
        return t;
    }

    static string StatusText(int code) => code switch
    {
        401 => "Пристрій вимагає PIN",
        403 => "Пристрій відхилив",
        409 => "Пристрій зайнятий іншою передачею",
        422 => "Контрольна сума не збіглася",
        429 => "Забагато запитів",
        _ => $"Помилка пристрою ({code})",
    };

    static string MimeOf(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".heic" => "image/heic", ".gif" => "image/gif", ".webp" => "image/webp",
        ".mp4" => "video/mp4", ".mov" => "video/quicktime", ".mp3" => "audio/mpeg", ".pdf" => "application/pdf",
        ".txt" => "text/plain", ".zip" => "application/zip", _ => "application/octet-stream",
    };

    sealed class ProgressStream(Stream inner, Action<long> report) : Stream
    {
        long _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Tick(inner.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Tick(await inner.ReadAsync(buffer, ct));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        int Tick(int n) { _pos += n; report(_pos); return n; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>Довірені пристрої (за відбитком сертифіката) та історія передач: %APPDATA%\musisland\airbridge.json.</summary>
public sealed class BridgeStore
{
    public static readonly string FilePath = Path.Combine(Settings.Folder, "airbridge.json");
    public List<TrustedDevice> Trusted { get; set; } = [];
    public List<HistoryEntry> History { get; set; } = [];

    public sealed record TrustedDevice(string Fingerprint, string Alias);
    public sealed record HistoryEntry(DateTime When, bool Incoming, string Peer, int Files, long Bytes, string State, string? First);

    public bool IsTrusted(string? fingerprint) =>
        !string.IsNullOrEmpty(fingerprint) && Trusted.Any(t => string.Equals(t.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase));

    public void Trust(string fingerprint, string alias)
    {
        if (!IsTrusted(fingerprint)) Trusted.Add(new TrustedDevice(fingerprint, alias));
    }

    public void Add(HistoryEntry e)
    {
        History.Insert(0, e);
        if (History.Count > 30) History.RemoveRange(30, History.Count - 30);
    }

    public static BridgeStore Load() => SafeJson.Read<BridgeStore>(FilePath) ?? new();

    public void Save()
    {
        try { SafeJson.Write(FilePath, this); }
        catch { /* диск недоступний — збережемо наступного разу */ }
    }
}
