using System.Runtime.InteropServices;
using NAudio.Dsp;
using NAudio.Wave;

namespace Musisland;

// WasapiLoopbackCapture помечен устаревшим в NAudio 3, но для захвата всего звука системы он проще и работает.
#pragma warning disable CS0618

/// <summary>
/// Спектр звука для эквалайзера: WASAPI loopback (то, что слышно в колонках) → FFT → 4 полосы 0..1.
/// Можно слушать только процесс плеера (Windows 10 2004+), тогда звуки игр и Discord не мешают.
/// Звук никуда не сохраняется и не отправляется — только считаются уровни. Работает лишь пока нужен.
/// </summary>
sealed class AudioSpectrum : IDisposable
{
    public const int Bands = 4;
    const int FftSize = 2048, FftPow = 11; // 2^11; при 48 кГц ≈ 23 Гц на ячейку
    // Басы · низкая середина · высокая середина · верха
    static readonly (double Lo, double Hi)[] BandHz = [(40, 250), (250, 1000), (1000, 4000), (4000, 12000)];

    readonly float[] _ring = new float[FftSize];
    readonly object _sync = new(); // кольцевой буфер пишет поток захвата, читает UI-поток
    // Окно Ханна считаем один раз, а не 2048 косинусов на каждый анализ.
    static readonly float[] Window = Enumerable.Range(0, FftSize).Select(i => (float)FastFourierTransform.HannWindow(i, FftSize)).ToArray();
    readonly Complex[] _fft = new Complex[FftSize];
    readonly double[] _levels = new double[Bands];
    readonly double[] _peak = new double[Bands];
    int _pos;
    WasapiLoopbackCapture? _system;  // весь звук системы
    WasapiRecorder? _process;        // звук одного процесса (плеера)
    int _channels, _rate;
    uint? _target;                   // чей звук слушаем сейчас (null — всей системы)

    public bool Running => _system != null || _process != null;

    /// <param name="processId">Процесс плеера; null — весь звук системы.</param>
    /// <returns>false, если захват недоступен (нет устройства вывода, неизвестный формат).</returns>
    public bool Start(uint? processId = null)
    {
        if (Running && _target == processId) return true;
        Stop();
        if (processId is { } pid && StartProcess(pid)) return true;
        return StartSystem(); // слушать только плеер не вышло — слушаем всё
    }

    bool StartProcess(uint pid)
    {
        try
        {
            // У захвата процесса нет «своего» формата — задаём сами: 48 кГц, стерео, float.
            var builder = new WasapiRecorderBuilder()
                .WithProcessLoopback(pid, NAudio.CoreAudioApi.ProcessLoopbackMode.IncludeTargetProcessTree)
                .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
            // Захват процесса Windows включает только асинхронно (Build() бросает исключение).
            // Ждём в пуле потоков, чтобы не заблокировать UI-поток на его же продолжении.
            var task = Task.Run(builder.BuildAsync);
            if (!task.Wait(TimeSpan.FromSeconds(2))) return false;
            var rec = task.Result;
            _channels = 2;
            _rate = 48000;
            rec.DataAvailable += OnProcessData;
            rec.StartRecording();
            _process = rec;
            _target = pid;
            return true;
        }
        catch { return false; } // старая Windows или процесс уже закрылся
    }

    bool StartSystem()
    {
        try
        {
            var cap = new WasapiLoopbackCapture();
            var f = cap.WaveFormat;
            // Общий формат микшера Windows — 32-битный float; другой не разбираем.
            if (f.BitsPerSample != 32 || f.Encoding is not (WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible))
            {
                cap.Dispose();
                return false;
            }
            _channels = f.Channels;
            _rate = f.SampleRate;
            cap.DataAvailable += OnSystemData;
            cap.StartRecording();
            _system = cap;
            _target = null;
            return true;
        }
        catch { return false; }
    }

    public void Stop()
    {
        var sys = _system;
        var proc = _process;
        _system = null;
        _process = null;
        if (sys != null)
        {
            sys.DataAvailable -= OnSystemData;
            try { sys.StopRecording(); } catch { /* устройство могло пропасть */ }
            sys.Dispose();
        }
        if (proc != null)
        {
            proc.DataAvailable -= OnProcessData;
            try { proc.StopRecording(); } catch { }
            proc.Dispose();
        }
        lock (_sync) Array.Clear(_levels);
    }

    /// <summary>
    /// Уровни полос. Спектр считается здесь, при чтении (≤30 раз в секунду), а не на каждой порции звука
    /// (~100 раз в секунду) — столько анализов никто бы не увидел.
    /// </summary>
    public void Read(double[] dst)
    {
        lock (_sync)
        {
            if (Running) Analyze(_rate);
            Array.Copy(_levels, dst, Bands);
        }
    }

    public void Dispose() => Stop();

    // Вызываются из потока захвата ~100 раз в секунду.
    void OnSystemData(object? sender, WaveInEventArgs e) => Feed(e.Buffer.AsSpan(0, e.BytesRecorded));
    void OnProcessData(ReadOnlySpan<byte> buffer, NAudio.CoreAudioApi.AudioClientBufferFlags flags, long devicePosition, long qpcPosition) => Feed(buffer);

    void Feed(ReadOnlySpan<byte> bytes)
    {
        var ch = _channels;
        var samples = MemoryMarshal.Cast<byte, float>(bytes[..(bytes.Length - bytes.Length % 4)]);
        lock (_sync)
            for (var i = 0; i + ch <= samples.Length; i += ch)
            {
                float sum = 0;
                for (var c = 0; c < ch; c++) sum += samples[i + c];
                _ring[_pos] = sum / ch; // смешиваем каналы в моно
                _pos = (_pos + 1) % FftSize;
            }
    }

    void Analyze(int sampleRate)
    {
        for (var i = 0; i < FftSize; i++)
        {
            _fft[i].X = _ring[(_pos + i) % FftSize] * Window[i];
            _fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, FftPow, _fft);

        var binHz = (double)sampleRate / FftSize;
        lock (_sync)
        {
            for (var b = 0; b < Bands; b++)
            {
                var lo = Math.Max(1, (int)(BandHz[b].Lo / binHz));
                var hi = Math.Min(FftSize / 2, (int)(BandHz[b].Hi / binHz));
                double sum = 0;
                for (var k = lo; k < hi; k++) sum += Math.Sqrt(_fft[k].X * _fft[k].X + _fft[k].Y * _fft[k].Y);
                _levels[b] = Normalize(sum / Math.Max(1, hi - lo), ref _peak[b]);
            }
        }
    }

    /// <summary>
    /// Автоусиление: делим на недавний максимум полосы (он медленно «остывает»),
    /// чтобы столбики жили и на тихой, и на громкой музыке. Тишина → 0.
    /// </summary>
    internal static double Normalize(double mag, ref double peak)
    {
        peak = Math.Max(mag, peak * 0.99); // ~30 чтений в секунду → «остывает» за пару секунд
        if (peak < 1e-6) return 0;
        return Math.Clamp(Math.Sqrt(mag / peak), 0, 1);
    }
}
