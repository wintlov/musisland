using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Musisland;

// Короткі підказки на смужці (гучність, новий трек) і обводка таймера.
public partial class MainWindow
{
    readonly DispatcherTimer _noteTimer = new();
    Rect? _note; // смужка тимчасово більша й щось показує

    void InitNotes()
    {
        _noteTimer.Tick += (_, _) => EndNote();
        _mask.Changed += (_, _) => DrawTimerLine();
        _tabHeightTimer.Tick += (_, _) => { _tabHeightTimer.Stop(); Card.MinHeight = 0; };
    }

    bool OnStrip => _island && _notch && !_expanded && _shown;

    void ShowStripVolume(double vol)
    {
        _dwellTimer.Stop(); // крутять гучність — не розкриватися
        if (!Settings.Current.StripVolume) return;
        NoteVolume.Visibility = Visibility.Visible;
        NoteTrack.Visibility = Visibility.Collapsed;
        NoteIcon.Text = VolumeIcon.Text;
        NoteBar.BeginAnimation(WidthProperty, new DoubleAnimation(NoteBarHost.Width * vol, Ms(120)));
        NotePercent.Text = VolumeText.Text;
        ShowNote(196, 24, 1.3);
    }

    void ShowStripTrack()
    {
        if (!Settings.Current.StripTrack || TitleText.Text.Length == 0) return;
        NoteVolume.Visibility = Visibility.Collapsed;
        NoteTrack.Visibility = Visibility.Visible;
        NoteTrack.Text = ArtistText.Text.Length > 0 ? $"{TitleText.Text} · {ArtistText.Text}" : TitleText.Text;
        NoteTrack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        ShowNote(Math.Clamp(NoteTrack.DesiredSize.Width + 36, 130, 320), 30, 2.4);
    }

    void ShowNote(double width, double height, double seconds)
    {
        const double above = 16; // верх за краєм екрана: заокруглені лише нижні кути
        var rect = new Rect((CardWidth - width) / 2, -above, width, height + above);
        StripNote.Width = width;
        StripNote.Height = height;
        if (_note != rect)
        {
            var first = _note == null;
            _note = rect;
            ShowCollapsed(300);
            UpdateEq();
            if (first) StripNote.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(180)) { BeginTime = TimeSpan.FromMilliseconds(70) });
        }
        _noteTimer.Interval = TimeSpan.FromSeconds(seconds);
        _noteTimer.Stop();
        _noteTimer.Start();
    }

    /// <summary>Підказка зникла: форму міняє той, хто її перервав, а якщо ніхто — вертаємося в смужку.</summary>
    void EndNote(bool reshape = true)
    {
        _noteTimer.Stop();
        if (_note == null) return;
        _note = null;
        StripNote.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(110)));
        if (!reshape || !OnStrip) return;
        ShowCollapsed(280);
        UpdateEq();
    }

    // ---------- Обводка таймера ----------

    bool TimerLineOn => Settings.Current is { TimerOutline: true, Widgets: true, WidgetTimer: true, TimerEnd: not null, TimerStart: not null };

    /// <summary>Лінія навколо острівця: повна на старті, тане разом із часом. Передача файлів важливіша за неї.</summary>
    void DrawTimerLine()
    {
        if (!TimerLineOn || _glowOn || _flowing || _island && _notch && !_expanded) { TimerLine.Data = null; return; }
        var s = Settings.Current;
        TimerLine.Data = LiquidEdge.Trace(_mask.Rect, _mask.RadiusX, WidgetMath.TimerLeft(s.TimerStart!.Value, s.TimerEnd!.Value, DateTime.Now));
    }
}
