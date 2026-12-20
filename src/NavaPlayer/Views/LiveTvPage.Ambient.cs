using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Controls;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>The light of the playing channel spilling around the stage.</summary>
public partial class LiveTvPage
{
    // ------------------------------------------------------------ ambient light around the stage

    // edge bands (left, right, top, bottom), corners (top-left, top-right, bottom-left, bottom-right) and the stage wash
    private readonly GradientStop[][] _bandStops = new GradientStop[4][];
    private readonly GradientStop[] _washStops = new GradientStop[3];
    private bool _ambientIdle = true;
    private Color _lastAvg = Colors.Transparent;

    /// <summary>
    /// The light around the picture, like a TV with ambient LEDs: a band along each edge in that edge's
    /// colour, fading outwards (and at its ends, so two bands blend in a corner); and a wide wash of the
    /// whole picture's colour behind the stage. Every gradient fades to its own colour at zero alpha (fading to
    /// "Transparent", a transparent white, would turn it grey) and ends inside its box (no hard edges).
    /// </summary>
    private void BuildAmbient()
    {
        GradientStop[] Stops(params double[] offsets) => offsets.Select(o => new GradientStop(Color.FromArgb(0, 0, 0, 0), o)).ToArray();
        // each light is an ellipse from the picture's edge outwards that fades at its ends too (no opacity
        // masks: they cost an off-screen render on every frame)
        var cells = new (bool Vertical, int Index, Point Center, double Rx, double Ry)[]
        {
            (true, 0, new Point(1, 0.5), 1, 0.5),  // left
            (true, 2, new Point(0, 0.5), 1, 0.5),  // right
            (false, 0, new Point(0.5, 1), 0.5, 1), // top
            (false, 2, new Point(0.5, 0), 0.5, 1), // bottom
        };
        for (int i = 0; i < 4; i++)
        {
            var stops = Stops(0, 0.5, 1);
            _bandStops[i] = stops;
            var brush = new RadialGradientBrush { Center = cells[i].Center, GradientOrigin = cells[i].Center, RadiusX = cells[i].Rx, RadiusY = cells[i].Ry };
            foreach (var st in stops) brush.GradientStops.Add(st);
            var r = new Rectangle { Fill = brush };
            if (cells[i].Vertical) { Grid.SetColumn(r, cells[i].Index); Grid.SetRowSpan(r, 3); }
            else { Grid.SetRow(r, cells[i].Index); Grid.SetColumnSpan(r, 3); }
            AmbientLayer.Children.Add(r);
        }
        var wash = new RadialGradientBrush { Center = new Point(0.5, 0.3), GradientOrigin = new Point(0.5, 0.3), RadiusX = 0.5, RadiusY = 0.5 };
        for (int i = 0; i < 3; i++) { _washStops[i] = new GradientStop(Color.FromArgb(0, 0, 0, 0), i * 0.5); wash.GradientStops.Add(_washStops[i]); }
        StageWash.Background = wash;
    }

    /// <summary>Sampling runs only while the stage shows a playing channel (it costs a few ms twice a second).</summary>
    private void UpdateAmbientSampling()
    {
        var vm = _window?.Vm;
        if (vm == null) return;
        bool on = IsVisible && PreviewVisible && vm.HasMedia && !vm.IsAudioOnly && vm.Current?.Channel != null;
        vm.Ambient.Enabled = on;
        if (on) vm.Ambient.Start();
        if (!on && !_ambientIdle)
        {
            _ambientIdle = true;
            _shownAmbient = null;
            if (_selected != null) TintAmbientFromLogo(_selected); else FadeAmbient(0);
        }
    }

    private AmbientColors? _shownAmbient;

    /// <summary>A small change (most of a scene) is not worth an animation: it redraws the stage.</summary>
    private static bool Differs(AmbientColors a, AmbientColors b)
    {
        static int D(Color x, Color y) => Math.Max(Math.Abs(x.R - y.R), Math.Max(Math.Abs(x.G - y.G), Math.Abs(x.B - y.B)));
        return D(a.Average, b.Average) > 22 || D(a.Left, b.Left) > 28 || D(a.Right, b.Right) > 28 || D(a.Top, b.Top) > 28 || D(a.Bottom, b.Bottom) > 28
               || Math.Abs(a.Brightness - b.Brightness) > 0.12;
    }

    private void ApplyAmbient(AmbientColors c)
    {
        if (!_window.Vm.Ambient.Enabled) return;
        if (!_ambientIdle && _shownAmbient is { } shown && !Differs(shown, c)) return;
        _shownAmbient = c;
        _ambientIdle = false;
        Color[] bands = { c.Left, c.Right, c.Top, c.Bottom };
        for (int i = 0; i < 4; i++) AnimateGlow(_bandStops[i], bands[i], 900, 0xE0, 0x70);
        AnimateGlow(_washStops, c.Average, 1400, 0x55, 0x22);
        _lastAvg = c.Average;
        FadeAmbient(0.45 + 0.55 * c.Brightness);
    }

    /// <summary>No picture to read: a calm glow in the logo's colour.</summary>
    private void TintAmbientFromLogo(ChannelRow r)
    {
        if (r.TileStroke is not SolidColorBrush b || b.Color.A == 0) { FadeAmbient(0); return; }
        var col = Color.FromRgb(b.Color.R, b.Color.G, b.Color.B);
        for (int i = 0; i < 4; i++) AnimateGlow(_bandStops[i], col, 1200, 0xB0, 0x50);
        AnimateGlow(_washStops, col, 1400, 0x40, 0x18);
        FadeAmbient(0.55);
    }

    /// <summary>The gradient's three stops (inner, middle, outer) to a colour: strong, softer, and none.</summary>
    private static void AnimateGlow(GradientStop[] stops, Color to, int ms, byte inner, byte middle)
    {
        byte[] alpha = { inner, middle, 0 };
        for (int i = 0; i < stops.Length; i++)
        {
            var target = Color.FromArgb(alpha[i], to.R, to.G, to.B);
            if (stops[i].Color == target) continue;
            var a = new ColorAnimation(target, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(a, 20);
            stops[i].BeginAnimation(GradientStop.ColorProperty, a);
        }
    }

    private void FadeAmbient(double to)
    {
        if (Math.Abs(AmbientLayer.Opacity - to) < 0.03) return;
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(700)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(a, 20);
        AmbientLayer.BeginAnimation(OpacityProperty, a);
        StageWash.BeginAnimation(OpacityProperty, a);
    }
}
