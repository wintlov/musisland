// ORBIT AirBridge — прототип передачі файлів у локальній мережі, сумісний з протоколом LocalSend v2.
// Реалізовано з нуля за публічним описом протоколу (github.com/localsend/protocol), без чужого коду.
//
//   airbridge                     інтерактивно: пошук, прийом (з підтвердженням), відправка
//   airbridge serve               без консолі: приймає ТІЛЬКИ з 127.0.0.1 (для самотесту), решту відхиляє
//   airbridge send <ip[:port]> <файли/папки...>   разова відправка за адресою
//   airbridge check               самоперевірка безпечних імен файлів
// Параметри: --port 53317  --dir <куди зберігати>  --data <папка ключа>  --alias <ім'я>
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace Orbit.AirBridge;

record DeviceInfo(string Alias, string Version, string? DeviceModel, string? DeviceType, string? Fingerprint,
    int? Port, string? Protocol, bool? Download, bool? Announce = null);
record FileDto(string Id, string FileName, long Size, string FileType, string? Sha256, string? Preview, JsonElement? Metadata);
record PrepareRequest(DeviceInfo Info, Dictionary<string, FileDto> Files);
record PrepareResponse(string SessionId, Dictionary<string, string> Files);
record Peer(DeviceInfo Info, string Ip);

sealed class Session
{
    public required string Id;
    public required IPAddress Ip;
    public required Dictionary<string, (FileDto File, string Token)> Files;
    public readonly HashSet<string> Done = [];
    public readonly CancellationTokenSource Cts = new();
    public DateTime LastActivity = DateTime.UtcNow;
}

static class Program
{
    const string Api = "/api/localsend/v2";
    const int DefaultPort = 53317;
    static readonly IPAddress Group = IPAddress.Parse("224.0.0.167");
    static readonly JsonSerializerOptions J = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    static int _port = DefaultPort;
    static string _dir = "", _alias = Environment.MachineName;
    static bool _serveOnly;
    static X509Certificate2 _cert = null!;
    static string _fingerprint = "";
    static readonly ConcurrentDictionary<string, Peer> Peers = new();
    static readonly ConcurrentDictionary<string, string> Pins = new(); // "ip:port" → очікуваний відбиток сертифіката
    static readonly object SessionLock = new();
    static Session? _session;
    static TaskCompletionSource<string>? _pendingAnswer;
    static CancellationTokenSource? _sendCts;
    static bool _trace;
    // Вихідна передача: отримувач може скасувати її запитом /cancel на наш сервер
    static string? _outSession;
    static IPAddress? _outIp;
    static CancellationTokenSource? _outCancel;
    static volatile bool _peerCancelled;
    static HttpClient _http = null!;

    static async Task<int> Main(string[] argv)
    {
        Console.OutputEncoding = Console.InputEncoding = Encoding.UTF8;
        var args = new List<string>(argv);
        string? Opt(string name) { var i = args.IndexOf(name); if (i < 0 || i + 1 >= args.Count) return null; var v = args[i + 1]; args.RemoveRange(i, 2); return v; }
        _port = int.TryParse(Opt("--port"), out var p) ? p : DefaultPort;
        _dir = Opt("--dir") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ORBIT");
        var data = Opt("--data") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "orbit");
        _alias = Opt("--alias") ?? _alias;
        _trace = args.Remove("--trace");
        var cmd = args.Count > 0 ? args[0] : "";

        if (cmd == "check") return SelfCheck();

        Directory.CreateDirectory(data);
        _cert = LoadOrCreateCert(data);
        _fingerprint = Convert.ToHexString(SHA256.HashData(_cert.RawData));
        _http = CreateHttp();

        if (cmd == "send")
        {
            if (args.Count < 3) { Console.WriteLine("airbridge send <ip[:port]> <файли...>"); return 2; }
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            return await Send(NormalizeTarget(args[1]), args.Skip(2).ToArray(), cts.Token) ? 0 : 1;
        }

        _serveOnly = cmd == "serve";
        Directory.CreateDirectory(_dir);
        var web = await StartServer();
        StartDiscovery();
        Console.WriteLine($"AirBridge «{_alias}» · порт {_port} · файли → {_dir}");
        Console.WriteLine($"Відбиток: {_fingerprint[..16]}…");
        await Announce();

        if (_serveOnly) { await Task.Delay(Timeout.Infinite); return 0; }

        Console.CancelKeyPress += (_, e) => { if (_sendCts != null) { e.Cancel = true; _sendCts.Cancel(); } };
        Console.WriteLine("Команди: scan · list · send <№|ip[:port]> <шлях...> · quit");
        while (Console.ReadLine() is { } line)
        {
            if (_pendingAnswer is { } ans) { _pendingAnswer = null; ans.TrySetResult(line.Trim()); continue; }
            var t = Tokenize(line);
            if (t.Count == 0) continue;
            switch (t[0])
            {
                case "quit" or "exit": await web.StopAsync(); return 0;
                case "scan": Peers.Clear(); await Announce(); await Task.Delay(2500); PrintPeers(); break;
                case "list": PrintPeers(); break;
                case "send" when t.Count >= 3:
                    var list = Peers.Values.ToList();
                    string target;
                    if (int.TryParse(t[1], out var n) && n >= 1 && n <= list.Count)
                    {
                        var peer = list[n - 1];
                        target = $"{peer.Info.Protocol ?? "https"}://{peer.Ip}:{peer.Info.Port ?? DefaultPort}";
                        if (peer.Info.Fingerprint is { } fp) Pins[new Uri(target).Authority] = fp;
                    }
                    else target = NormalizeTarget(t[1]);
                    _sendCts = new CancellationTokenSource();
                    try { await Send(target, t.Skip(2).ToArray(), _sendCts.Token); }
                    finally { _sendCts = null; }
                    break;
                default: Console.WriteLine("Команди: scan · list · send <№|ip[:port]> <шлях...> · quit"); break;
            }
        }
        await web.StopAsync();
        return 0;
    }

    // ---------- сертифікат ----------

    static X509Certificate2 LoadOrCreateCert(string dir)
    {
        var path = Path.Combine(dir, "airbridge-cert.pfx");
        if (!File.Exists(path))
        {
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=ORBIT AirBridge", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var c = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
            // shortcut: ключ лежить у %APPDATA% без шифрування; у v0.2 — захистити через DPAPI
            File.WriteAllBytes(path, c.Export(X509ContentType.Pfx));
        }
        return X509CertificateLoader.LoadPkcs12FromFile(path, null);
    }

    static HttpClient CreateHttp()
    {
        var h = new HttpClientHandler
        {
            // LocalSend по HTTPS вимагає клієнтський сертифікат: з нього отримувач бере відбиток відправника
            ClientCertificateOptions = ClientCertificateOption.Manual,
            ClientCertificates = { _cert },
            // Сертифікати в LocalSend самопідписані. Якщо відбиток пристрою відомий з пошуку — звіряємо його,
            // інакше (відправка за IP) довіряємо першому з'єднанню.
            ServerCertificateCustomValidationCallback = (req, cert, _, _) =>
            {
                if (cert == null) return false;
                if (req.RequestUri == null || !Pins.TryGetValue(req.RequestUri.Authority, out var expected)) return true;
                var actual = Convert.ToHexString(SHA256.HashData(cert.RawData));
                if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return true;
                Console.WriteLine($"\n⚠ Відбиток сертифіката {req.RequestUri.Authority} не збігається (очікував {expected[..Math.Min(16, expected.Length)]}…, отримав {actual[..16]}…). З'єднання розірвано.");
                return false;
            },
        };
        return new HttpClient(h) { Timeout = Timeout.InfiniteTimeSpan };
    }

    static DeviceInfo Me(bool? announce = null) =>
        new(_alias, "2.1", "Windows", "desktop", _fingerprint, _port, "https", false, announce);

    // ---------- пошук пристроїв ----------

    static IEnumerable<IPAddress> LocalIPv4() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.SupportsMulticast)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address);

    static void StartDiscovery()
    {
        var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, DefaultPort));
        foreach (var ip in LocalIPv4())
            try { udp.JoinMulticastGroup(Group, ip); } catch (SocketException) { /* інтерфейс без multicast */ }
        _ = Task.Run(async () =>
        {
            while (true)
            {
                UdpReceiveResult r;
                try { r = await udp.ReceiveAsync(); } catch (ObjectDisposedException) { return; }
                DeviceInfo? info;
                try { info = JsonSerializer.Deserialize<DeviceInfo>(r.Buffer, J); } catch (JsonException) { continue; }
                if (info?.Fingerprint == null || info.Fingerprint == _fingerprint) continue;
                var ip = r.RemoteEndPoint.Address.ToString();
                AddPeer(info, ip);
                if (info.Announce == true) _ = ReplyTo(info, ip);
            }
        });
    }

    static void AddPeer(DeviceInfo info, string ip)
    {
        if (Peers.TryAdd(info.Fingerprint!, new Peer(info, ip)))
            Console.WriteLine($"  + знайдено: {info.Alias} ({info.DeviceModel ?? info.DeviceType ?? "?"}) {ip}");
        else Peers[info.Fingerprint!] = new Peer(info, ip);
    }

    static async Task ReplyTo(DeviceInfo info, string ip)
    {
        var url = $"{info.Protocol ?? "https"}://{ip}:{info.Port ?? DefaultPort}{Api}/register";
        try
        {
            using var cts = new CancellationTokenSource(3000);
            (await _http.PostAsJsonAsync(url, Me(), J, cts.Token)).Dispose();
        }
        catch (Exception) { await SendMulticast(Me(announce: false)); } // запасний шлях за протоколом
    }

    static Task Announce() => SendMulticast(Me(announce: true));

    static async Task SendMulticast(DeviceInfo info)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(info, J);
        foreach (var ip in LocalIPv4())
        {
            try
            {
                using var s = new UdpClient(new IPEndPoint(ip, 0));
                s.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
                await s.SendAsync(bytes, new IPEndPoint(Group, DefaultPort));
            }
            catch (SocketException) { }
        }
    }

    static void PrintPeers()
    {
        var list = Peers.Values.ToList();
        if (list.Count == 0) { Console.WriteLine("Пристроїв не знайдено. На iPhone відкрийте LocalSend на вкладці «Отримати»."); return; }
        for (var i = 0; i < list.Count; i++)
            Console.WriteLine($"  {i + 1}. {list[i].Info.Alias} · {list[i].Info.DeviceModel ?? list[i].Info.DeviceType} · {list[i].Ip}:{list[i].Info.Port}");
    }

    // ---------- сервер (прийом) ----------

    static async Task<WebApplication> StartServer()
    {
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = null; // великі файли
            k.ListenAnyIP(_port, l => { l.Protocols = HttpProtocols.Http1AndHttp2; l.UseHttps(_cert); });
        });
        var app = b.Build();
        if (_trace) app.Use(async (ctx, next) =>
        {
            var q = Regex.Replace(ctx.Request.QueryString.Value ?? "", "token=[^&]*", "token=***");
            Console.WriteLine($"\n[вхід] {ctx.Request.Method} {ctx.Request.Path}{q} від {RemoteIp(ctx)}");
            await next();
            Console.WriteLine($"[вхід] → {ctx.Response.StatusCode}");
        });

        app.MapGet(Api + "/info", () => Results.Json(Me(), J));
        app.MapPost(Api + "/register", async (HttpContext ctx) =>
        {
            var info = await ReadJson<DeviceInfo>(ctx);
            if (info?.Fingerprint is { } fp && fp != _fingerprint) AddPeer(info, RemoteIp(ctx).ToString());
            return Results.Json(Me(), J);
        });
        app.MapPost(Api + "/prepare-upload", (Delegate)PrepareUpload);
        app.MapPost(Api + "/upload", (Delegate)Upload);
        app.MapPost(Api + "/cancel", (HttpContext ctx) =>
        {
            lock (SessionLock)
            {
                if (_outSession != null && _outSession == ctx.Request.Query["sessionId"] && RemoteIp(ctx).Equals(_outIp))
                {
                    _peerCancelled = true;
                    _outCancel?.Cancel();
                    return Results.Ok();
                }
                if (_session == null || _session.Id != ctx.Request.Query["sessionId"] || !_session.Ip.Equals(RemoteIp(ctx))) return Results.StatusCode(403);
                _session.Cts.Cancel();
                _session = null;
            }
            Console.WriteLine("\n✖ Відправник скасував передачу.");
            return Results.Ok();
        });
        await app.StartAsync();
        return app;
    }

    static IPAddress RemoteIp(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress ?? IPAddress.None;
        return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
    }

    static async Task<T?> ReadJson<T>(HttpContext ctx) where T : class
    {
        try { return await JsonSerializer.DeserializeAsync<T>(ctx.Request.Body, J); }
        catch (JsonException) { return null; }
    }

    static async Task<IResult> PrepareUpload(HttpContext ctx)
    {
        var req = await ReadJson<PrepareRequest>(ctx);
        if (req?.Info == null || req.Files == null || req.Files.Count == 0 || req.Files.Values.Any(f => f.Size < 0 || string.IsNullOrEmpty(f.FileName)))
            return Results.StatusCode(400);
        var ip = RemoteIp(ctx);
        lock (SessionLock)
        {
            if (_session != null && DateTime.UtcNow - _session.LastActivity < TimeSpan.FromMinutes(2)) return Results.StatusCode(409);
            _session = null; // попередня сесія завмерла — звільняємо
        }

        var total = req.Files.Values.Sum(f => f.Size);
        Console.WriteLine($"\n⇣ {req.Info.Alias} ({ip}) хоче надіслати {req.Files.Count} файл(ів), {Mb(total)}:");
        foreach (var f in req.Files.Values.Take(10)) Console.WriteLine($"    {f.FileName}  {Mb(f.Size)}");
        if (req.Files.Count > 10) Console.WriteLine($"    … і ще {req.Files.Count - 10}");

        bool accept;
        if (_serveOnly) accept = IPAddress.IsLoopback(ip); // без людини приймаємо лише власний самотест
        else
        {
            var tcs = new TaskCompletionSource<string>();
            _pendingAnswer = tcs;
            Console.Write("Прийняти? (т/н, 60 с): ");
            var done = await Task.WhenAny(tcs.Task, Task.Delay(60_000, ctx.RequestAborted).ContinueWith(_ => { }));
            _pendingAnswer = null;
            accept = done == tcs.Task && tcs.Task.Result.ToLowerInvariant() is "т" or "так" or "y" or "yes";
        }
        if (!accept) { Console.WriteLine("Відхилено."); return Results.StatusCode(403); }

        var s = new Session
        {
            Id = Guid.NewGuid().ToString("N"),
            Ip = ip,
            Files = req.Files.ToDictionary(kv => kv.Key, kv => (kv.Value, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)))),
        };
        lock (SessionLock)
        {
            if (_session != null) return Results.StatusCode(409);
            _session = s;
        }
        return Results.Json(new PrepareResponse(s.Id, s.Files.ToDictionary(kv => kv.Key, kv => kv.Value.Token)), J);
    }

    static async Task<IResult> Upload(HttpContext ctx)
    {
        string? sid = ctx.Request.Query["sessionId"], fid = ctx.Request.Query["fileId"], token = ctx.Request.Query["token"];
        if (sid == null || fid == null || token == null) return Results.StatusCode(400);
        Session? s;
        FileDto file;
        lock (SessionLock)
        {
            s = _session;
            if (s == null || s.Id != sid || !s.Ip.Equals(RemoteIp(ctx)) || !s.Files.TryGetValue(fid, out var entry) || entry.Token != token || s.Done.Contains(fid))
                return Results.StatusCode(403);
            file = entry.File;
            s.LastActivity = DateTime.UtcNow;
        }

        using var abort = CancellationTokenSource.CreateLinkedTokenSource(s.Cts.Token, ctx.RequestAborted);
        var part = Path.Combine(_dir, $".{Guid.NewGuid():N}.part");
        string? final = null;
        try
        {
            long got = 0;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var fs = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous))
            {
                var buf = new byte[1 << 20];
                var sw = Stopwatch.StartNew();
                long lastPrint = 0;
                int n;
                while ((n = await ctx.Request.Body.ReadAsync(buf, abort.Token)) > 0)
                {
                    got += n;
                    if (got > file.Size) return Fail(400, "файл більший за заявлений розмір");
                    sha.AppendData(buf, 0, n);
                    await fs.WriteAsync(buf.AsMemory(0, n), abort.Token);
                    if (sw.ElapsedMilliseconds - lastPrint > 500) { lastPrint = sw.ElapsedMilliseconds; Progress(file.FileName, got, file.Size, sw.Elapsed); s.LastActivity = DateTime.UtcNow; }
                }
                Progress(file.FileName, got, file.Size, sw.Elapsed);
                Console.WriteLine();
            }
            if (got != file.Size) return Fail(400, $"отримано {got} з {file.Size} байт");
            var hash = Convert.ToHexString(sha.GetHashAndReset());
            if (!string.IsNullOrEmpty(file.Sha256) && !hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) return Fail(422, "контрольна сума не збігається");

            final = MoveToUnique(part, _dir, SafeName(file.FileName));
            Console.WriteLine($"✔ Збережено: {final}{(file.Sha256 != null ? " (SHA-256 перевірено)" : "")}");
            lock (SessionLock)
            {
                s.Done.Add(fid);
                if (s.Done.Count == s.Files.Count && _session == s) { _session = null; Console.WriteLine("Передачу завершено."); }
            }
            return Results.Ok();
        }
        catch (OperationCanceledException) { return Fail(500, "передачу перервано"); }
        catch (IOException e) { return Fail(500, e.Message); }
        finally
        {
            if (final == null)
            {
                try { File.Delete(part); } catch (IOException) { }
                lock (SessionLock) if (_session == s) _session = null; // невдалий файл завершує сесію, щоб не блокувати наступну (409)
            }
        }

        static IResult Fail(int code, string why) { Console.WriteLine($"\n✖ {why}"); return Results.StatusCode(code); }
    }

    // ---------- безпечні імена ----------

    // Лише ім'я файла: ніяких «..\», дисків, зарезервованих імен Windows і заборонених символів.
    // shortcut: структура папок від відправника сплющується; зберігати підпапки — у v0.2
    internal static string SafeName(string name)
    {
        name = name.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.', ' ');
        if (name.Length == 0) name = "file";
        if (name.Length > 200) name = name[..(200 - Path.GetExtension(name).Length)] + Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        if (Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])$", RegexOptions.IgnoreCase)) name = "_" + name;
        return name;
    }

    // Ніколи не перезаписує: «фото.jpg» → «фото (1).jpg» → «фото (2).jpg»…
    static string MoveToUnique(string part, string dir, string name)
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

    static int SelfCheck()
    {
        var cases = new Dictionary<string, string>
        {
            ["фото.jpg"] = "фото.jpg",
            ["../../Windows/system32/evil.dll"] = "evil.dll",
            ["..\\..\\boot.ini"] = "boot.ini",
            ["C:\\x\\a.txt"] = "a.txt",
            ["CON.txt"] = "_CON.txt",
            ["lpt1"] = "_lpt1",
            ["a<b>c:d.txt"] = "a_b_c_d.txt",
            ["dots..."] = "dots",
            [".."] = "file",
            [""] = "file",
            ["Папка/Звіт 2026.pdf"] = "Звіт 2026.pdf",
        };
        var bad = 0;
        foreach (var (input, want) in cases)
        {
            var got = SafeName(input);
            if (got != want) { bad++; Console.WriteLine($"FAIL «{input}» → «{got}», очікував «{want}»"); }
        }
        var dir = Directory.CreateTempSubdirectory("airbridge-check").FullName;
        File.WriteAllText(Path.Combine(dir, "a.txt"), "old");
        var p = Path.Combine(dir, "x.part"); File.WriteAllText(p, "new");
        var moved = MoveToUnique(p, dir, "a.txt");
        if (Path.GetFileName(moved) != "a (1).txt" || File.ReadAllText(Path.Combine(dir, "a.txt")) != "old") { bad++; Console.WriteLine("FAIL конфлікт імен перезаписав файл"); }
        Directory.Delete(dir, true);
        Console.WriteLine(bad == 0 ? $"OK: {cases.Count + 1} перевірок" : $"{bad} помилок");
        return bad == 0 ? 0 : 1;
    }

    // ---------- відправка ----------

    static string NormalizeTarget(string t)
    {
        if (!t.Contains("://")) t = "https://" + t;
        var u = new Uri(t);
        return u.IsDefaultPort ? $"{u.Scheme}://{u.Host}:{DefaultPort}" : $"{u.Scheme}://{u.Authority}";
    }

    static async Task<bool> Send(string target, string[] paths, CancellationToken ct)
    {
        var files = new List<(string Path, FileDto Dto)>();
        foreach (var p in paths)
        {
            if (File.Exists(p)) files.Add((p, null!));
            else if (Directory.Exists(p))
            {
                files.AddRange(Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Select(f => (f, (FileDto)null!)));
            }
            else { Console.WriteLine($"Не знайдено: {p}"); return false; }
        }
        if (files.Count == 0) { Console.WriteLine("Немає файлів."); return false; }

        Console.WriteLine($"Рахую SHA-256 для {files.Count} файл(ів)…");
        for (var i = 0; i < files.Count; i++)
        {
            var fi = new FileInfo(files[i].Path);
            string hash;
            await using (var fs = fi.OpenRead()) hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            files[i] = (fi.FullName, new FileDto(Guid.NewGuid().ToString("N"), fi.Name, fi.Length, MimeOf(fi.Extension), hash, null,
                JsonSerializer.SerializeToElement(new { modified = fi.LastWriteTimeUtc.ToString("O"), accessed = fi.LastAccessTimeUtc.ToString("O") })));
        }

        var body = new PrepareRequest(Me(), files.ToDictionary(f => f.Dto.Id, f => f.Dto));
        string? pin = null;
        PrepareResponse? prep;
        while (true)
        {
            var url = $"{target}{Api}/prepare-upload" + (pin != null ? $"?pin={Uri.EscapeDataString(pin)}" : "");
            Console.WriteLine($"Запит до {target}… підтвердіть прийом на іншому пристрої.");
            HttpResponseMessage r;
            try { r = await _http.PostAsJsonAsync(url, body, J, ct); }
            catch (HttpRequestException e) when (e.InnerException is System.Security.Authentication.AuthenticationException && target.StartsWith("https://"))
            {
                // У LocalSend шифрування вимикається в налаштуваннях — тоді пристрій говорить звичайним HTTP
                target = "http://" + target["https://".Length..];
                Console.WriteLine("HTTPS не відповів, пробую HTTP (на пристрої вимкнено шифрування).");
                continue;
            }
            catch (HttpRequestException e) { Console.WriteLine($"✖ Не вдалося з'єднатися з {target}: {e.Message}"); return false; }
            using var _ = r;
            if (r.StatusCode == HttpStatusCode.NoContent) { Console.WriteLine("Отримувачу файли не потрібні (204)."); return true; }
            if (r.StatusCode == HttpStatusCode.Unauthorized)
            {
                Console.Write(pin == null ? "Потрібен PIN: " : "PIN невірний, ще раз: ");
                pin = Console.ReadLine();
                if (string.IsNullOrEmpty(pin)) return false;
                continue;
            }
            if (!r.IsSuccessStatusCode) { Console.WriteLine(StatusText((int)r.StatusCode)); return false; }
            prep = await r.Content.ReadFromJsonAsync<PrepareResponse>(J, ct);
            break;
        }
        if (prep == null) return false;

        using var peerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _outCancel = peerCts;
        _outSession = prep.SessionId;
        _outIp = (await Dns.GetHostAddressesAsync(new Uri(target).Host, ct)).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        _peerCancelled = false;
        ct = peerCts.Token;
        var ok = true;
        try
        {
            foreach (var (path, dto) in files)
            {
                if (!prep.Files.TryGetValue(dto.Id, out var token)) { Console.WriteLine($"Пропущено отримувачем: {dto.FileName}"); continue; }
                var url = $"{target}{Api}/upload?sessionId={Uri.EscapeDataString(prep.SessionId)}&fileId={Uri.EscapeDataString(dto.Id)}&token={Uri.EscapeDataString(token)}";
                await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var sw = Stopwatch.StartNew();
                var content = new StreamContent(new ProgressStream(fs, got => Progress(dto.FileName, got, dto.Size, sw.Elapsed)), 1 << 20);
                content.Headers.ContentLength = dto.Size;
                content.Headers.ContentType = new("application/octet-stream");
                using var r = await _http.PostAsync(url, content, ct);
                Console.WriteLine();
                if (_trace) Console.WriteLine($"[вихід] upload → {(int)r.StatusCode}, тіло: «{await r.Content.ReadAsStringAsync(CancellationToken.None)}», заголовки: {string.Join("; ", r.Headers.Select(h => h.Key + "=" + string.Join(",", h.Value)))}");
                if (_peerCancelled) throw new OperationCanceledException();
                if (!r.IsSuccessStatusCode) { Console.WriteLine($"✖ {dto.FileName}: {StatusText((int)r.StatusCode)}"); ok = false; break; }
                Console.WriteLine($"✔ {dto.FileName}");
            }
        }
        catch (OperationCanceledException) when (_peerCancelled)
        {
            Console.WriteLine("\n✖ Отримувач скасував передачу.");
            ok = false;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("\n✖ Скасовано. Повідомляю отримувача…");
            ok = false;
            try
            {
                using var c = new CancellationTokenSource(3000);
                (await _http.PostAsync($"{target}{Api}/cancel?sessionId={Uri.EscapeDataString(prep.SessionId)}", null, c.Token)).Dispose();
            }
            catch (Exception) { }
        }
        catch (HttpRequestException e) { Console.WriteLine($"\n✖ Зв'язок втрачено: {e.Message}"); ok = false; }
        finally { _outSession = null; _outCancel = null; }
        if (ok) Console.WriteLine("Готово.");
        return ok;
    }

    static string StatusText(int code) => code switch
    {
        400 => "400: некоректний запит",
        401 => "401: потрібен PIN",
        403 => "403: отримувач відхилив",
        409 => "409: отримувач зайнятий іншою передачею",
        422 => "422: контрольна сума не збіглася",
        429 => "429: забагато запитів",
        _ => $"{code}: помилка отримувача",
    };

    static string MimeOf(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".heic" => "image/heic", ".gif" => "image/gif", ".webp" => "image/webp",
        ".mp4" => "video/mp4", ".mov" => "video/quicktime", ".mp3" => "audio/mpeg", ".pdf" => "application/pdf",
        ".txt" => "text/plain", ".zip" => "application/zip", _ => "application/octet-stream",
    };

    // ---------- дрібниці ----------

    static string Mb(long b) => b >= 1 << 30 ? $"{b / (double)(1 << 30):0.00} ГБ" : $"{b / (double)(1 << 20):0.0} МБ";

    static void Progress(string name, long got, long total, TimeSpan t)
    {
        var pct = total > 0 ? got * 100 / total : 100;
        var speed = t.TotalSeconds > 0 ? got / t.TotalSeconds / (1 << 20) : 0;
        Console.Write($"\r  {name}: {pct,3}%  {Mb(got)} / {Mb(total)}  {speed:0.0} МБ/с   ");
    }

    static List<string> Tokenize(string line) =>
        Regex.Matches(line, "\"([^\"]*)\"|(\\S+)").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();
}

sealed class ProgressStream(Stream inner, Action<long> report) : Stream
{
    long _pos, _last = -1;
    readonly Stopwatch _sw = Stopwatch.StartNew();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => _pos; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => Tick(inner.Read(buffer, offset, count));
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Tick(await inner.ReadAsync(buffer, ct));
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    int Tick(int n)
    {
        _pos += n;
        if (n == 0 || _sw.ElapsedMilliseconds - _last > 500) { _last = _sw.ElapsedMilliseconds; report(_pos); }
        return n;
    }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
