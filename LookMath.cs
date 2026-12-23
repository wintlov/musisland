namespace Musisland;

/// <summary>Розрахунки для стилів острівця, окремо від вікна, щоб перевіряти тестами.</summary>
public static class LookMath
{
    /// <summary>Наскільки затемнити тло, щоб білий текст мав контраст щонайменше 4,5:1 навіть на найсвітлішій плямі.</summary>
    public static byte InkAlpha(byte[] bgr, double least)
    {
        var brightest = 0;
        for (var i = 0; i + 2 < bgr.Length; i += 4) brightest = Math.Max(brightest, Math.Max(bgr[i], Math.Max(bgr[i + 1], bgr[i + 2])));
        return (byte)Math.Ceiling(255 * Math.Clamp(1 - 0.45 * 255 / Math.Max(1, brightest), least, 1));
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
