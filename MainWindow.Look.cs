using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Musisland;

// Стиль острівця: Black — чорний, Tint — темний з відтінком обкладинки, Glass — скло, Cover — кольори обкладинки на всю картку. Смужка чорна завжди.
public partial class MainWindow
{
    static string Look => Settings.Current.IslandLook;
    /// <summary>Кольори обкладинки видно на тлі.</summary>
    static bool TintOn => Look is "Cover" or "Tint";

    /// <summary>Тло стилю «Обкладинка», поки нічого не грає: інакше він був би просто чорним.</summary>
    static readonly BitmapSource NoCover = MakeNoCover();
    static BitmapSource MakeNoCover()
    {
        const int n = 16;
        var px = new byte[n * n * 4];
        for (var i = 0; i < n * n; i++)
        {
            double x = i % n / 15.0, y = i / n / 15.0;
            (px[i * 4], px[i * 4 + 1], px[i * 4 + 2]) = ((byte)(200 - 140 * x), (byte)(60 + 40 * y), (byte)(90 + 150 * x));
        }
        var b = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgr32, null, px, n * 4);
        b.Freeze();
        return b;
    }

    /// <summary>Вибрали стиль — показати його на справжньому острівці: згорнутий завжди чорний, і різниці не видно.</summary>
    internal void ShowOffLook()
    {
        if (!_island || !_shown) return;
        SetExpanded(true);
        _peekTimer.Stop();
        _peekTimer.Start();
    }

    byte _inkAlpha = 0xC8; // затемнення тла: на яскравому густіше, щоб білий текст читався

    void ApplyLook()
    {
        if (_coverBytes == null) BgBrush.ImageSource = Look == "Cover" ? NoCover : null;
        GlassSheen.Visibility = Look == "Glass" ? Visibility.Visible : Visibility.Collapsed;
        BgRect.Visibility = TintOn ? Visibility.Visible : Visibility.Collapsed;
        OutlinePath.Stroke = Frozen(Look switch { "Glass" => "#73FFFFFF", "Cover" => "#4DFFFFFF", _ => "#26FFFFFF" });
        if (Look != "Cover") BgPulse.Opacity = 0;
        BgPulse.Visibility = Look == "Cover" ? Visibility.Visible : Visibility.Collapsed;
        if (Look != "Glass") { GlassRect.Visibility = Visibility.Collapsed; GlassBrush.ImageSource = null; _glassPixels = null; _glassTimer.Stop(); }
        else { _glassTimer.Start(); _ = GrabGlassAsync(); }
        if (!_flowing) Gloss(_island && !_expanded && _notch ? 1 : 0);
        FitInk();
    }

    void FitInk()
    {
        var src = Look == "Cover" ? BgBrush.ImageSource : Look == "Glass" ? GlassBrush.ImageSource : null;
        var alpha = Look == "Black" ? (byte)0xFF : src is not BitmapSource b ? (byte)0xC8
            : Look == "Glass" ? LookMath.InkAlpha(Pixels(b), 0, 0.4) : LookMath.InkAlpha(Pixels(b), 0.15);
        if (alpha == _inkAlpha) return;
        _inkAlpha = alpha;
        if (!_flowing && !(_island && !_expanded && _notch)) FadeInk(false, 300);
    }

    static byte[] Pixels(BitmapSource b)
    {
        if (b.Format != PixelFormats.Bgr32) b = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
        var px = new byte[b.PixelWidth * b.PixelHeight * 4];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px;
    }

    // ---------- Скло ----------

    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    const uint ExcludeFromCapture = 0x11;

    readonly DispatcherTimer _glassTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    byte[]? _glassPixels;
    bool _glassBusy;
    long _glassAt;

    /// <summary>
    /// Розмитий знімок того, що під острівцем: лише в пам'яті, крихітний, нікуди не зберігається.
    /// Себе на мить прибираємо зі знімка. shortcut: тло оновлюється раз на секунду, а не щокадру — якщо замало, потрібен справжній акрил DWM.
    /// </summary>
    async Task GrabGlassAsync()
    {
        if (_glassBusy || !_shown || Look != "Glass" || _flowing || _island && !_expanded && _notch && GlassBrush.ImageSource != null || PresentationSource.FromVisual(Card) == null) return;
        if (_eco && GlassBrush.ImageSource != null && Environment.TickCount64 - _glassAt < 10_000) return;
        _glassBusy = true;
        _glassAt = Environment.TickCount64;
        const int w = 54;
        var tall = Math.Max(GlassRect.Height, Math.Ceiling(Card.ActualHeight)); // віджети бувають вищі за 400 px
        var h = (int)(tall * 0.15);
        try
        {
            var at = Card.PointToScreen(new Point(0, 0));
            var k = VisualTreeHelper.GetDpi(this).DpiScaleX * SizeScale.ScaleX;
            var size = new System.Drawing.Size((int)(CardWidth * k), (int)(tall * k));
            var me = Handle;
            var px = await Task.Run(() =>
            {
                if (!SetWindowDisplayAffinity(me, ExcludeFromCapture)) return null;
                try
                {
                    DwmFlush();
                    DwmFlush();
                    using var full = new System.Drawing.Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    using (var g = System.Drawing.Graphics.FromImage(full)) g.CopyFromScreen((int)at.X, (int)at.Y, 0, 0, size);
                    using var small = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    using (var g = System.Drawing.Graphics.FromImage(small))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                        g.DrawImage(full, 0, 0, w, h);
                    }
                    var data = small.LockBits(new(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, small.PixelFormat);
                    var bytes = new byte[w * h * 4];
                    Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                    small.UnlockBits(data);
                    return LookMath.Glassy(LookMath.Blur(LookMath.Blur(bytes, w, h), w, h));
                }
                finally { SetWindowDisplayAffinity(me, 0); }
            });
            if (px == null || Look != "Glass" || _glassPixels != null && px.AsSpan().SequenceEqual(_glassPixels)) return; // під склом нічого не змінилося — не перемальовуємо
            _glassPixels = px;
            var img = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            img.Freeze();
            GlassRect.Height = tall;
            GlassRect.Margin = new Thickness(0, 0, 0, -tall);
            GlassBrush.ImageSource = img;
            GlassRect.Visibility = Visibility.Visible;
            FitInk();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ExternalException or InvalidOperationException) { } // екран заблоковано або вікно саме зникає
        finally { _glassBusy = false; }
    }
}
