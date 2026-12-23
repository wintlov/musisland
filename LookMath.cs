namespace Musisland;

/// <summary>Розрахунки для стилів острівця, окремо від вікна, щоб перевіряти тестами.</summary>
public static class LookMath
{
    /// <summary>Наскільки затемнити тло, щоб білий текст мав контраст щонайменше 4,5:1 навіть на найсвітлішій плямі.</summary>
    public static byte InkAlpha(byte[] bgr, double least, double max = 0.45)
    {
        var brightest = 0;
        for (var i = 0; i + 2 < bgr.Length; i += 4) brightest = Math.Max(brightest, Math.Max(bgr[i], Math.Max(bgr[i + 1], bgr[i + 2])));
        return (byte)Math.Ceiling(255 * Math.Clamp(1 - max * 255 / Math.Max(1, brightest), least, 1));
    }

    /// <summary>Скло: кольори соковитіші, а чорне тло трохи світлішає — інакше над темним вікном скло не відрізнити від чорного острівця.</summary>
    public static byte[] Glassy(byte[] bgr)
    {
        var res = new byte[bgr.Length];
        for (var i = 0; i + 3 < bgr.Length; i += 4)
        {
            var gray = 0.114 * bgr[i] + 0.587 * bgr[i + 1] + 0.299 * bgr[i + 2];
            for (var c = 0; c < 3; c++) res[i + c] = (byte)Math.Clamp(46 + (gray + (bgr[i + c] - gray) * 1.6) * 209 / 255, 0, 255);
        }
        return res;
    }

    /// <summary>Розмиття 5×5 середнім.</summary>
    public static byte[] Blur(byte[] src, int w, int h)
    {
        var dst = new byte[src.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                for (var c = 0; c < 3; c++)
                {
                    var sum = 0;
                    for (var dy = -2; dy <= 2; dy++)
                        for (var dx = -2; dx <= 2; dx++)
                            sum += src[(Math.Clamp(y + dy, 0, h - 1) * w + Math.Clamp(x + dx, 0, w - 1)) * 4 + c];
                    dst[(y * w + x) * 4 + c] = (byte)(sum / 25);
                }
        return dst;
    }
}
