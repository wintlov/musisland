using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Musisland;

// Обводка передачі: замикається навколо острівця разом із прогресом, наприкінці — галочка.
public partial class MainWindow
{
    static readonly DependencyProperty GlowProperty = DependencyProperty.Register("Glow", typeof(double), typeof(MainWindow),
        new PropertyMetadata(0.0, (d, _) => ((MainWindow)d).DrawGlow()));
    readonly DispatcherTimer _doneTimer = new() { Interval = TimeSpan.FromSeconds(2.8) };
    bool _glowOn;           // обводку видно
    bool _doneShown;        // капсула показує підсумок передачі
    bool _previewRunning;
    IslandTab _tabBeforeDone;

    /// <summary>Передача, що триває зараз (чекає згоди або вже йде).</summary>
    Transfer? ActiveTransfer => _shownTransfer is { State: TransferState.Asking or TransferState.Running } t ? t : null;

    void InitGlow()
    {
        _mask.Changed += (_, _) => DrawGlow(); // острівець розкривають чи згортають — обводка йде за формою
        _doneTimer.Tick += (_, _) => EndDone();
    }

    static Color StateColor(TransferState s) => (Color)ColorConverter.ConvertFromString(
        s switch { TransferState.Failed => "#FF453A", TransferState.Cancelled or TransferState.Rejected => "#FF9F0A", _ => "#30D158" });

    void DrawGlow()
    {
        if (!_glowOn) return;
        GlowLine.Data = GlowSoft.Data = _flowing ? null : LiquidEdge.Trace(_mask.Rect, _mask.RadiusX, (double)GetValue(GlowProperty));
    }

    void GlowTo(double value, int ms) =>
        BeginAnimation(GlowProperty, new DoubleAnimation(value, Ms(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

    /// <summary>Прогрес: зелена лінія від середини верху за годинниковою стрілкою.</summary>
    void ShowTransferGlow(Transfer t)
    {
        if (!_glowOn || _doneShown)
        {
            EndDone();
            _glowOn = true;
            GlowLine.BeginAnimation(OpacityProperty, null);
            GlowSoft.BeginAnimation(OpacityProperty, null);
            GlowLine.Opacity = 1;
            GlowSoft.Opacity = 0.28;
            GlowLine.Stroke = GlowSoft.Stroke = new SolidColorBrush(StateColor(TransferState.Running));
            BeginAnimation(GlowProperty, null);
            SetValue(GlowProperty, 0.0);
        }
        GlowTo(Math.Max(0.03, t.Fraction), 300);
    }

    /// <summary>Кінець передачі: обводка замикається й спалахує, у капсулі з'являється значок і підсумок.</summary>
    void ShowTransferDone(Transfer t)
    {
        ShowTransferGlow(t);
        var ok = t.State == TransferState.Done;
        var color = StateColor(t.State);
        GlowLine.Stroke = GlowSoft.Stroke = new SolidColorBrush(color);
        GlowTo(1, 350);
        GlowSoft.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new EasingDoubleKeyFrame(0.28, TimeSpan.FromMilliseconds(250)), new EasingDoubleKeyFrame(0.75, TimeSpan.FromMilliseconds(480)), new EasingDoubleKeyFrame(0.25, TimeSpan.FromMilliseconds(1100)) },
        });
        _doneShown = true;
        _tabBeforeDone = _tab;
        if (!_expanded) _tab = IslandTab.Devices; // наведуть мишу — побачать подробиці
        DoneCircle.Fill = new SolidColorBrush(color);
        DoneMark.Data = Geometry.Parse(ok ? "M 0,5 L 4,9 L 11,0" : t.State == TransferState.Failed ? "M 0,0 L 9,9 M 9,0 L 0,9" : "M 0,0 L 9,0");
        DoneText.Text = t.State switch
        {
            TransferState.Done => (t.Incoming ? "Отримано · " : "Надіслано · ") + WidgetMath.Files(t.Files),
            TransferState.Rejected => "Відхилено",
            TransferState.Cancelled => "Скасовано",
            _ => "Не вдалося передати",
        };
        if (_island && !_expanded)
        {
            PillContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(150)));
            DonePill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(220)) { BeginTime = TimeSpan.FromMilliseconds(200) });
            DoneScale.BeginAnimation(ScaleTransform.ScaleXProperty, Jelly(1, (0, 0.2), (190, 0.2), (380, 1.25), (560, 0.94), (720, 1)));
            DoneScale.BeginAnimation(ScaleTransform.ScaleYProperty, Jelly(1, (0, 0.2), (190, 0.2), (380, 1.25), (560, 0.94), (720, 1)));
        }
        _doneTimer.Stop();
        _doneTimer.Start();
    }

    static DoubleAnimationUsingKeyFrames Jelly(double force, params (int At, double To)[] keys)
    {
        var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        foreach (var (at, to) in keys) a.KeyFrames.Add(new EasingDoubleKeyFrame(1 + (to - 1) * force, TimeSpan.FromMilliseconds(at), new SineEase { EasingMode = EasingMode.EaseInOut }));
        Timeline.SetDesiredFrameRate(a, 144);
        return a;
    }

    /// <summary>«Отрималось»: острівець стискається, пружно вистрілює вшир і заспокоюється. Відкрита картка робить те саме ледь помітно.</summary>
    void PopIsland()
    {
        if (!Settings.Current.TransferPop || !Rich || !_shown) return;
        var force = _expanded ? 0.18 : 1;
        PopScale.BeginAnimation(ScaleTransform.ScaleXProperty, Jelly(force, (0, 1), (170, 0.74), (360, 1.17), (540, 0.95), (700, 1.03), (860, 1)));
        PopScale.BeginAnimation(ScaleTransform.ScaleYProperty, Jelly(force, (0, 1), (170, 0.86), (360, 1.12), (540, 0.95), (700, 1.02), (860, 1)));
    }

    void HideDonePill() => DonePill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(150)));

    void EndDone()
    {
        _doneTimer.Stop();
        if (!_doneShown) return;
        _doneShown = false;
        if (!_expanded) _tab = _tabBeforeDone; // подробиць не відкривали — вкладку лишаємо ту, що була
        var fade = new DoubleAnimation(0, Ms(300));
        fade.Completed += (_, _) => { if (!_doneShown && ActiveTransfer == null) { _glowOn = false; GlowLine.Data = GlowSoft.Data = null; } };
        GlowSoft.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(300)));
        GlowLine.BeginAnimation(OpacityProperty, fade);
        HideDonePill();
        if (_island && !_expanded) PillContent.BeginAnimation(OpacityProperty, new DoubleAnimation(_notch ? 0 : 1, Ms(250)));
        ApplyLayout(); // капсула знову може стати смужкою
    }

    /// <summary>Приклад із налаштувань: та сама анімація без мережі, історії й полиці.</summary>
    public async void PreviewTransfer(TransferState end = TransferState.Done, bool open = false)
    {
        if (_previewRunning || ActiveTransfer != null) return;
        _previewRunning = true;
        var before = _shownTransfer;
        var t = new Transfer { Incoming = true, Peer = "iPhone", Files = 3, Total = 100, State = TransferState.Running, Current = "Приклад" };
        _logged.Add(t); // не записувати в історію
        SetExpanded(open);
        for (t.Done = 0; t.Done < 100; t.Done += 4) { OnTransfer(t); await Task.Delay(80); }
        t.State = end;
        OnTransfer(t);
        await Task.Delay(3300);
        if (ReferenceEquals(_shownTransfer, t)) { _shownTransfer = before; RefreshDevices(); }
        _previewRunning = false;
    }
}
