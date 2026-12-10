using System.Runtime.InteropServices;
using NAudio.Dsp;
using NAudio.Wave;

namespace PcApp;

// shortcut: WasapiLoopbackCapture помечен устаревшим в NAudio 3, но работает; переходить на WasapiRecorderBuilder,
// если его удалят — или если захотим слушать только выбранный плеер (WithProcessLoopback).
#pragma warning disable CS0618

/// <summary>
/// Спектр системного звука для эквалайзера: WASAPI loopback (то, что слышно в колонках) → FFT → 4 полосы 0..1.
/// Звук никуда не сохраняется и не отправляется — только считаются уровни. Работает лишь пока виден эквалайзер.
/// </summary>
sealed class AudioSpectrum : IDisposable
{
    public const int Bands = 4;
    const int FftSize = 2048, FftPow = 11; // 2^11; при 48 кГц ≈ 23 Гц на ячейку
    // Басы · низкая середина · высокая середина · верха
    static readonly (double Lo, double Hi)[] BandHz = [(40, 250), (250, 1000), (1000, 4000), (4000, 12000)];

    readonly float[] _ring = new float[FftSize];
    readonly Complex[] _fft = new Complex[FftSize];
    readonly double[] _levels = new double[Bands];
    readonly double[] _peak = new double[Bands];
    int _pos;
    WasapiLoopbackCapture? _cap;

    /// <returns>false, если захват недоступен (нет устройства вывода, неизвестный формат).</returns>
    public bool Start()
    {
        if (_cap != null) return true;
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
            cap.DataAvailable += OnData;
            cap.StartRecording();
            _cap = cap;
            return true;
        }
        catch { return false; }
    }

    public void Stop()
    {
        var cap = _cap;
        _cap = null;
        if (cap == null) return;
        cap.DataAvailable -= OnData;
        try { cap.StopRecording(); } catch { /* устройство могло пропасть */ }
        cap.Dispose();
        lock (_levels) Array.Clear(_levels);
    }

    public void Read(double[] dst)
    {
        lock (_levels) Array.Copy(_levels, dst, Bands);
    }

    public void Dispose() => Stop();

    // Вызывается из потока захвата ~100 раз в секунду.
    void OnData(object? sender, WaveInEventArgs e)
    {
        if (sender is not WasapiLoopbackCapture cap) return;
        var ch = cap.WaveFormat.Channels;
        var samples = MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded - e.BytesRecorded % 4));
        for (var i = 0; i + ch <= samples.Length; i += ch)
        {
            float sum = 0;
            for (var c = 0; c < ch; c++) sum += samples[i + c];
            _ring[_pos] = sum / ch; // смешиваем каналы в моно
            _pos = (_pos + 1) % FftSize;
        }
        Analyze(cap.WaveFormat.SampleRate);
    }

    void Analyze(int sampleRate)
    {
        for (var i = 0; i < FftSize; i++)
        {
            _fft[i].X = (float)(_ring[(_pos + i) % FftSize] * FastFourierTransform.HannWindow(i, FftSize));
            _fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, FftPow, _fft);

        var binHz = (double)sampleRate / FftSize;
        lock (_levels)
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
        peak = Math.Max(mag, peak * 0.997);
        if (peak < 1e-6) return 0;
        return Math.Clamp(Math.Sqrt(mag / peak), 0, 1);
    }
}
