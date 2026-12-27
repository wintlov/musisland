using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Musisland;

/// <summary>
/// Текст із картинки: PaddleOCR (PP-OCRv5, Apache 2.0) прямо на ПК, без інтернету. Перша модель знаходить рядки, друга їх читає.
/// Файли людина завантажує сама (TextPack); моделі займають пам'ять лише на час читання, по черзі: удвох вони займали б сотні мегабайтів.
/// </summary>
static class Ocr
{
    /// <summary>Пікселі BGR32 підряд.</summary>
    readonly record struct Pixels(byte[] Data, int W, int H)
    {
        public static Pixels From(BitmapSource s)
        {
            if (s.Format != PixelFormats.Bgr32) s = new FormatConvertedBitmap(s, PixelFormats.Bgr32, null, 0);
            var d = new byte[s.PixelWidth * s.PixelHeight * 4];
            s.CopyPixels(d, s.PixelWidth * 4, 0);
            return new(d, s.PixelWidth, s.PixelHeight);
        }

        /// <summary>Середнє з ділянки (зменшення) або плавний перехід (збільшення) — у тензор, канали B, G, R.</summary>
        public void Into(Span<float> to, int stride, int plane, Rect from, int w, int h, float[] mean, float[] std)
        {
            double kx = from.Width / w, ky = from.Height / h;
            int nx = Math.Max(1, (int)Math.Round(kx)), ny = Math.Max(1, (int)Math.Round(ky));
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    float b = 0, g = 0, r = 0;
                    for (var j = 0; j < ny; j++)
                        for (var i = 0; i < nx; i++)
                        {
                            double sx = Math.Clamp(from.X + (x + (i + 0.5) / nx) * kx - 0.5, 0, W - 1), sy = Math.Clamp(from.Y + (y + (j + 0.5) / ny) * ky - 0.5, 0, H - 1);
                            int x0 = (int)sx, y0 = (int)sy, x1 = Math.Min(x0 + 1, W - 1), y1 = Math.Min(y0 + 1, H - 1);
                            float fx = (float)(sx - x0), fy = (float)(sy - y0), a = (1 - fx) * (1 - fy), c = fx * (1 - fy), d = (1 - fx) * fy, e = fx * fy;
                            int p = (y0 * W + x0) * 4, q = (y0 * W + x1) * 4, s = (y1 * W + x0) * 4, t = (y1 * W + x1) * 4;
                            b += Data[p] * a + Data[q] * c + Data[s] * d + Data[t] * e;
                            g += Data[p + 1] * a + Data[q + 1] * c + Data[s + 1] * d + Data[t + 1] * e;
                            r += Data[p + 2] * a + Data[q + 2] * c + Data[s + 2] * d + Data[t + 2] * e;
                        }
                    var n = 255f * nx * ny;
                    var at = y * stride + x;
                    to[at] = (b / n - mean[0]) / std[0];
                    to[at + plane] = (g / n - mean[1]) / std[1];
                    to[at + 2 * plane] = (r / n - mean[2]) / std[2];
                }
        }
    }

    static readonly float[] FindMean = [0.485f, 0.456f, 0.406f], FindStd = [0.229f, 0.224f, 0.225f], Half = [0.5f, 0.5f, 0.5f];

    static byte[] Part(string name)
    {
        using var from = typeof(Ocr).Assembly.GetManifestResourceStream(name)!;
        var all = new byte[from.Length];
        from.ReadExactly(all);
        return all;
    }

    static InferenceSession Model(string name)
    {
        using var o = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        o.AddSessionConfigEntry("session.intra_op.allow_spinning", "0"); // потоки чекають, а не крутяться: той самий час, на чверть менше процесора
        o.AddSessionConfigEntry("session.set_denormal_as_zero", "1");
        return new(TextPack.At(name), o);
    }

    /// <summary>Довго: кликати не з потоку вікна.</summary>
    public static string Read(BitmapSource image, CancellationToken stop)
    {
        TextPack.Start();
        var px = Pixels.From(image);
        List<Rect> boxes;
        using (var model = Model(TextPack.Find)) boxes = Lines(model, px);
        if (boxes.Count == 0) return "";
        // Саме Rune: у наборі моделі є символи з двох char
        Rune[] chars = [.. Encoding.UTF8.GetString(Part("ocr.chars.txt")).EnumerateRunes()];
        var found = new List<(Rect Box, string Text)>();
        using (var model = Model(TextPack.Read))
            foreach (var box in boxes)
            {
                stop.ThrowIfCancellationRequested();
                if (Line(model, chars, px, box) is { Length: > 0 } t) found.Add((box, ShotMath.OneScript(t)));
            }
        return ShotMath.Rows(found);
    }

    /// <summary>Великий знімок шукаємо смугами: так на чверть гігабайта менше пам'яті. Рядок належить смузі, у якій його середина.</summary>
    static List<Rect> Lines(InferenceSession model, Pixels px)
    {
        const int Band = 360, Edge = 64;
        if (px.H <= Band * 3 / 2) return Find(model, px);
        var all = new List<Rect>();
        for (var top = 0; top < px.H; top += Band)
        {
            int from = Math.Max(0, top - Edge), to = Math.Min(px.H, top + Band + Edge);
            foreach (var b in Find(model, new(px.Data[(from * px.W * 4)..(to * px.W * 4)], px.W, to - from)))
            {
                // Величезний напис розрізало краєм смуги — тоді вже весь знімок одразу
                if (b.Height > Edge && (from > 0 && b.Top <= 1 || to < px.H && b.Bottom >= to - from - 1)) return Find(model, px);
                var mid = from + b.Top + b.Height / 2;
                if (mid >= top && mid < top + Band) all.Add(new(b.X, b.Y + from, b.Width, b.Height));
            }
        }
        return all;
    }

    /// <summary>Де на картинці рядки тексту.</summary>
    static List<Rect> Find(InferenceSession model, Pixels px)
    {
        // Дрібний текст інтерфейсу краще видно збільшеним; великі знімки лишаємо як є, щоб не чекати
        var k = Math.Min(Math.Max(px.W, px.H) <= 1000 ? 1.5 : 1.0, 2560.0 / Math.Max(px.W, px.H));
        int iw = Math.Max(1, (int)(px.W * k)), ih = Math.Max(1, (int)(px.H * k)), w = Math.Max(64, (iw + 31) / 32 * 32), h = Math.Max(64, (ih + 31) / 32 * 32);
        var input = new DenseTensor<float>([1, 3, h, w]);
        px.Into(input.Buffer.Span, w, w * h, new Rect(0, 0, px.W, px.H), iw, ih, FindMean, FindStd);
        using var run = model.Run([NamedOnnxValue.CreateFromTensor(model.InputMetadata.Keys.First(), input)]);
        var map = ((DenseTensor<float>)run[0].AsTensor<float>()).Buffer.Span;
        var (seen, todo, boxes) = (new bool[w * h], new Stack<int>(), new List<Rect>());
        for (var start = 0; start < seen.Length; start++)
        {
            if (seen[start] || map[start] <= 0.3f) continue;
            int left = w, top = h, right = 0, bottom = 0, count = 0;
            double sum = 0;
            seen[start] = true;
            todo.Push(start);
            while (todo.TryPop(out var at))
            {
                int x = at % w, y = at / w;
                (left, top, right, bottom, sum) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y), sum + map[at]);
                count++;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                        if (x + dx >= 0 && x + dx < w && y + dy >= 0 && y + dy < h && !seen[at + dy * w + dx] && map[at + dy * w + dx] > 0.3f) { seen[at + dy * w + dx] = true; todo.Push(at + dy * w + dx); }
            }
            if (count < 12 || sum / count < 0.6) continue;
            double bw = right - left + 1, bh = bottom - top + 1, grow = bw * bh * 1.5 / (2 * (bw + bh)); // модель повертає звужені рядки, розширюємо, як її автори
            var box = Rect.Intersect(new Rect((left - grow) / k, (top - grow) / k, (bw + 2 * grow) / k, (bh + 2 * grow) / k), new Rect(0, 0, px.W, px.H));
            if (!box.IsEmpty && box is { Width: >= 3, Height: >= 5 }) boxes.Add(box);
        }
        return boxes;
    }

    static string Line(InferenceSession model, Rune[] chars, Pixels px, Rect box)
    {
        const int H = 48;
        var w = Math.Clamp((int)Math.Ceiling(H * box.Width / box.Height), 16, 3200);
        var input = new DenseTensor<float>([1, 3, H, w]);
        px.Into(input.Buffer.Span, w, w * H, box, w, H, Half, Half);
        using var run = model.Run([NamedOnnxValue.CreateFromTensor(model.InputMetadata.Keys.First(), input)]);
        var tensor = (DenseTensor<float>)run[0].AsTensor<float>();
        var (steps, classes) = (tensor.Dimensions[1], tensor.Dimensions[2]);
        var p = tensor.Buffer.Span;
        var (text, last, sure, n) = (new StringBuilder(), 0, 0f, 0);
        for (var t = 0; t < steps; t++)
        {
            var row = p.Slice(t * classes, classes);
            var best = 0;
            for (var c = 1; c < classes; c++) if (row[c] > row[best]) best = c;
            if (best != 0 && best != last) { text.Append(best <= chars.Length ? chars[best - 1].ToString() : " "); sure += row[best]; n++; }
            last = best;
        }
        return n > 0 && sure / n >= (n < 3 ? 0.8 : 0.6) ? text.ToString().Trim() : ""; // значки модель «читає» як одну-дві непевні літери
    }
}
