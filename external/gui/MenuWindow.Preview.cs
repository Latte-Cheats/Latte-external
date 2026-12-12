using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Latte;

/// <summary>Character preview: the R6 avatar in 3D, slowly turning, with the ESP drawn on top.</summary>
public partial class MenuWindow
{
    private const string Head = "BetterBLOX_Head", Torso = "BetterBLOX_Torso",
        LArm = "BetterBLOX_Left_Arm", RArm = "BetterBLOX_Right_Arm",
        LLeg = "BetterBLOX_Left_Leg", RLeg = "BetterBLOX_Right_Leg";

    private const double FovDeg = 30, MinZoom = 0.65, MaxZoom = 2.4;
    private const double Fade = 0.35, HopPeriod = 1.3, HopUp = 0.15, HopAir = 0.75, HopHeight = 0.8;
    private static readonly int[] CycleClips = [0, 1, 3];          // idle, walk, jump (indices in the .glb)
    private static readonly string[] CycleNames = ["IDLE", "WALK", "JUMP"];
    private const int Health = 80;

    private R6Avatar? _avatar;
    private Rect3D _bind;                       // bind-pose bounds: the turntable pivots on their centre
    private Matrix3D _view = Matrix3D.Identity;
    private double _camDist = 14, _w, _h;

    private double _yaw = -30, _pitch = 6, _pitchTarget = 6, _zoom = 1, _zoomTarget = 1, _yawVelocity;
    private bool _dragging;
    private Point _dragLast;
    private DateTime _dragLastTime, _lastInteraction = DateTime.MinValue;
    private TimeSpan _lastFrame;
    private double _animTime;
    private double _cycleTime;                  // drives the idle → walk → jump rotation
    private int _frozenPhase, _shownPhase = -1;
    private double _hop;                        // current jump height (world units)
    private bool _frozen;                       // screenshot mode: hold one exact frame
    private double _frozenAnimTime = 0.3;
    private DateTime _readoutAt;

    private Color _espColor = Color.FromRgb(0xE2, 0xA8, 0x6C);
    private Color? _chamsApplied;
    private Typeface? _espFace;

    private void InitPreview()
    {
        try
        {
            var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/r6-avatar.glb"))
                      ?? throw new InvalidOperationException("model resource missing");
            using (var s = res.Stream) _avatar = R6Avatar.Load(s);
            _bind = _avatar.WorldBounds();
            AvatarVisual.Content = _avatar.Model;
        }
        catch (Exception ex)
        {
            PreviewError.Text = "Couldn't load the character model.\n" + ex.Message;
            PreviewError.Visibility = Visibility.Visible;
            return;
        }

        _espFace = new Typeface((FontFamily)FindResource("UiFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        FloorLayer.Painter = PaintFloor;
        EspLayer.Painter = PaintEsp;
        StepPreview(0);
        CompositionTarget.Rendering += OnPreviewFrame;
        Closed += (_, _) => CompositionTarget.Rendering -= OnPreviewFrame;
    }

    private void OnPreviewFrame(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs re || re.RenderingTime == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 0 : Math.Clamp((re.RenderingTime - _lastFrame).TotalSeconds, 0, 0.1);
        _lastFrame = re.RenderingTime;
        if (WindowState == WindowState.Minimized || !PreviewStage.IsVisible) return;
        StepPreview(dt);
    }

    private void StepPreview(double dt)
    {
        if (_avatar == null) return;

        if (!_frozen)
        {
            // auto-spin, paused while dragging and for a moment after
            bool idle = (DateTime.Now - _lastInteraction).TotalSeconds > 1.4;
            if (AutoSpin.IsChecked == true && !_dragging && idle) _yaw += SpinSpeed.Value * dt;
            if (!_dragging)
            {
                _yaw += _yawVelocity * dt;                       // flick inertia
                _yawVelocity *= Math.Exp(-5 * dt);
            }
            _animTime += dt;
            if (CycleAnims.IsChecked == true) _cycleTime += dt;
            else _cycleTime = 0;
        }
        double ease = 1 - Math.Exp(-12 * dt);
        _zoom += (_zoomTarget - _zoom) * (_frozen ? 1 : ease);
        _pitch += (_pitchTarget - _pitch) * (_frozen ? 1 : ease);
        _yaw %= 360;

        PoseCycle();

        var c = new Point3D(_bind.X + _bind.SizeX / 2, _bind.Y + _bind.SizeY / 2, _bind.Z + _bind.SizeZ / 2);
        var m = Matrix3D.Identity;
        m.Translate(new Vector3D(-c.X, -c.Y, -c.Z));
        m.Rotate(new Quaternion(new Vector3D(0, 1, 0), _yaw));
        m.Rotate(new Quaternion(new Vector3D(1, 0, 0), _pitch));
        _view = m;
        _avatar.Apply(_view);

        // fit the figure to ~56% of the stage height, then zoom
        _w = Math.Max(1, PreviewStage.ActualWidth);
        _h = Math.Max(1, PreviewStage.ActualHeight);
        double tanH = Math.Tan(FovDeg * Math.PI / 360);
        double fit = _bind.SizeY * (_w / 2) / (0.56 * _h * tanH);
        _camDist = fit / _zoom;
        PreviewCam.Position = new Point3D(0, 0, _camDist);

        UpdateChams();
        FloorLayer.InvalidateVisual();
        EspLayer.InvalidateVisual();

        if (DateTime.Now - _readoutAt > TimeSpan.FromMilliseconds(120) || _frozen)
        {
            _readoutAt = DateTime.Now;
            double shown = (_yaw % 360 + 360) % 360;
            PreviewReadout.Text = $"{shown:000}°  ·  {_zoom:0.00}×";
        }
    }

    // ------------------------------------------------- idle / walk / jump cycle
    private void PoseCycle()
    {
        double len = Math.Max(1, CycleSecs.Value);
        int phase;
        double local, clipTime;
        if (_frozen) { phase = _frozenPhase; local = _frozenAnimTime; clipTime = _frozenAnimTime; }
        else
        {
            phase = (int)(_cycleTime / len) % 3;
            local = _cycleTime % len;
            clipTime = _animTime;
        }

        int clip = CycleClips[phase];
        int prev = phase == 2 ? CycleClips[1] : CycleClips[0];   // the jump phase ends standing, so idle follows from idle
        double fade = _frozen || _cycleTime < len ? 1 : Smooth(local / Fade);
        _hop = 0;

        if (phase == 2)
        {
            if (local < Fade && fade < 1)
                _avatar!.PoseBlend(prev, clipTime, CycleClips[0], clipTime, fade, new Vector3D());
            else
            {
                // hops: a short wind-up, time in the air, then land and settle; never start one that can't finish
                double u = local - Fade;
                int hop = (int)Math.Floor(u / HopPeriod);
                double t = u - hop * HopPeriod;
                double w = 0;
                if (u >= 0 && (_frozen || Fade + (hop + 1) * HopPeriod <= len))
                {
                    if (t < HopUp) w = Smooth(t / HopUp);
                    else if (t < HopUp + HopAir)
                    {
                        w = 1;
                        double x = (t - HopUp) / HopAir;
                        _hop = HopHeight * 4 * x * (1 - x);
                    }
                    else w = 1 - Smooth((t - HopUp - HopAir) / 0.2);
                }
                _avatar!.PoseBlend(CycleClips[0], clipTime, clip, clipTime, w, new Vector3D(0, _hop, 0));
            }
        }
        else
        {
            _avatar!.PoseBlend(prev, clipTime, clip, clipTime, fade, new Vector3D());
        }

        if (phase != _shownPhase)
        {
            _shownPhase = phase;
            PoseLabel.Text = CycleNames[phase];
            var steps = new[] { PoseStep0, PoseStep1, PoseStep2 };
            for (int i = 0; i < 3; i++)
            {
                steps[i].SetResourceReference(Border.BackgroundProperty, i == phase ? "Accent" : "Text.Muted");
                steps[i].Opacity = i == phase ? 1 : 0.4;
            }
        }
    }

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    // ------------------------------------------------------------ projection
    private (Point P, double Scale)? Project(Point3D world)
    {
        var v = _view.Transform(world);
        double depth = _camDist - v.Z;
        if (depth < 0.1) return null;
        double s = (_w / 2) / (depth * Math.Tan(FovDeg * Math.PI / 360));   // px per world unit at that depth
        return (new Point(_w / 2 + v.X * s, _h / 2 - v.Y * s), s);
    }

    private Point P(Point3D world) => Project(world)?.P ?? new Point(double.NaN, double.NaN);

    private Vector3D Forward()
    {
        // the face decal sits on the head's local -Z side
        var f = _avatar!.PointOn(Head, new Point3D(0, 0, -1)) - _avatar.PointOn(Head, new Point3D(0, 0, 0));
        f.Y = 0;
        if (f.LengthSquared < 1e-9) return new Vector3D(0, 0, 1);
        f.Normalize();
        return f;
    }

    // ------------------------------------------------------------ floor
    private void PaintFloor(DrawingContext dc, Size size)
    {
        if (_avatar == null) return;
        var accent = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? _espColor;
        var shadowCol = _isDark ? Colors.Black : Color.FromRgb(0x6B, 0x45, 0x26);
        double feet = _bind.Y, cx = _bind.X + _bind.SizeX / 2, cz = _bind.Z + _bind.SizeZ / 2;
        Point3D OnFloor(double r, double a) => new(cx + r * Math.Cos(a), feet, cz + r * Math.Sin(a));

        StreamGeometry Ring(double r, int n = 96)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                for (int i = 0; i <= n; i++)
                {
                    var p = P(OnFloor(r, i * 2 * Math.PI / n));
                    if (i == 0) ctx.BeginFigure(p, true, true); else ctx.LineTo(p, true, true);
                }
            }
            g.Freeze();
            return g;
        }

        // contact shadow
        var shadow = new RadialGradientBrush(Color.FromArgb((byte)(_isDark ? 120 : 70), shadowCol.R, shadowCol.G, shadowCol.B),
                                             Color.FromArgb(0, shadowCol.R, shadowCol.G, shadowCol.B));
        shadow.Freeze();
        double lift = Math.Clamp(_hop / HopHeight, 0, 1);
        var shadowRing = Ring(1.7 * (1 - 0.35 * lift), 48);
        dc.PushOpacity(1 - 0.5 * lift);
        dc.DrawGeometry(shadow, null, shadowRing);
        dc.Pop();
        if (FloorRing.IsChecked != true) return;

        // turntable: faint outer ring, dashed inner ring, ticks that turn with the character
        var faint = new Pen(new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B)), 1); faint.Freeze();
        var dashed = new Pen(new SolidColorBrush(Color.FromArgb(115, accent.R, accent.G, accent.B)), 1) { DashStyle = new DashStyle([3, 4], 0) };
        dashed.Freeze();
        dc.DrawGeometry(null, faint, Ring(2.75));
        dc.DrawGeometry(null, dashed, Ring(2.2));

        var tick = new Pen(new SolidColorBrush(Color.FromArgb(90, accent.R, accent.G, accent.B)), 1); tick.Freeze();
        var front = new Pen(new SolidColorBrush(accent), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; front.Freeze();
        var fwd = Forward();
        double frontAngle = Math.Atan2(fwd.Z, fwd.X);
        for (int i = 0; i < 24; i++)
        {
            double a = frontAngle + i * Math.PI / 12;
            bool isFront = i == 0;
            dc.DrawLine(isFront ? front : tick, P(OnFloor(2.2, a)), P(OnFloor(isFront ? 2.75 : 2.42, a)));
        }
        // little arrowhead showing which way the character faces
        var tip = P(OnFloor(2.95, frontAngle));
        var l = P(OnFloor(2.72, frontAngle - 0.07));
        var r = P(OnFloor(2.72, frontAngle + 0.07));
        var arrow = new StreamGeometry();
        using (var ctx = arrow.Open()) { ctx.BeginFigure(tip, true, true); ctx.LineTo(l, true, true); ctx.LineTo(r, true, true); }
        arrow.Freeze();
        dc.DrawGeometry(new SolidColorBrush(accent), null, arrow);
    }

    // ------------------------------------------------------------ ESP
    private void PaintEsp(DrawingContext dc, Size size)
    {
        if (_avatar == null || EspMaster.IsChecked != true) return;

        double lw = VsLine.Value;
        var col = new SolidColorBrush(_espColor); col.Freeze();
        var pen = new Pen(col, lw) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; pen.Freeze();
        var outline = new Pen(new SolidColorBrush(_isDark ? Color.FromArgb(150, 0, 0, 0) : Color.FromArgb(105, 70, 45, 28)), lw + 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        outline.Freeze();
        void Line(Point a, Point b, Pen? p = null) { dc.DrawLine(outline, a, b); dc.DrawLine(p ?? pen, a, b); }

        // tight screen box from every part's corners
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var part in _avatar.Parts)
        {
            var world = _avatar.PartWorld(part);
            foreach (var corner in R6Avatar.Corners(part.Bounds))
            {
                var p = P(world.Transform(corner));
                if (double.IsNaN(p.X)) continue;
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
        }
        if (minX > maxX) return;
        minX -= 3; minY -= 3; maxX += 3; maxY += 3;
        double bw = maxX - minX, bh = maxY - minY, mid = (minX + maxX) / 2;

        if (EspTracers.IsChecked == true)
        {
            var tracer = new Pen(new SolidColorBrush(Color.FromArgb(190, _espColor.R, _espColor.G, _espColor.B)), Math.Max(1, lw - 0.5)); tracer.Freeze();
            Line(new Point(size.Width / 2, size.Height - 1), new Point(mid, maxY), tracer);
        }

        if (EspBoxes.IsChecked == true)
        {
            switch (EspBoxType.SelectedIndex)
            {
                case 1: // full
                    dc.DrawRectangle(null, outline, new Rect(minX, minY, bw, bh));
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(22, _espColor.R, _espColor.G, _espColor.B)), pen, new Rect(minX, minY, bw, bh));
                    break;
                case 2: // 3D, follows the body as it turns
                    var b = _avatar.WorldBounds();
                    var pts = R6Avatar.Corners(b).Select(P).ToArray();
                    for (int i = 0; i < 8; i++)
                        for (int bit = 1; bit < 8; bit <<= 1)
                            if ((i & bit) == 0) Line(pts[i], pts[i | bit]);
                    break;
                default: // corners
                    double L = Math.Min(bw, bh) * 0.24;
                    foreach (var (x, y, dx, dy) in new[] { (minX, minY, 1, 1), (maxX, minY, -1, 1), (maxX, maxY, -1, -1), (minX, maxY, 1, -1) })
                    {
                        Line(new Point(x, y), new Point(x + dx * L, y));
                        Line(new Point(x, y), new Point(x, y + dy * L));
                    }
                    break;
            }
        }

        if (EspSkeleton.IsChecked == true)
        {
            var bone = new Pen(new SolidColorBrush(Color.FromRgb(0xF6, 0xEE, 0xE4)), Math.Max(1.2, lw - 0.3))
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; bone.Freeze();
            Point J(string node, double x, double y) => P(_avatar.PointOn(node, new Point3D(x, y, 0)));
            var head = J(Head, 0, 0); var neck = J(Torso, 0, 1); var pelvis = J(Torso, 0, -1);
            var ls = J(LArm, 0, 0.72); var lh = J(LArm, 0, -0.9); var rs = J(RArm, 0, 0.72); var rh = J(RArm, 0, -0.9);
            var lhip = J(LLeg, 0, 0.85); var lf = J(LLeg, 0, -0.92); var rhip = J(RLeg, 0, 0.85); var rf = J(RLeg, 0, -0.92);
            foreach (var (a, b) in new[] { (head, neck), (neck, pelvis), (neck, ls), (ls, lh), (neck, rs), (rs, rh),
                                           (pelvis, lhip), (lhip, lf), (pelvis, rhip), (rhip, rf) })
                Line(a, b, bone);
            foreach (var j in new[] { head, neck, pelvis, ls, rs, lhip, rhip })
                dc.DrawEllipse(Brushes.White, null, j, 1.6, 1.6);
        }

        var headCenter = _avatar.PointOn(Head, new Point3D(0, 0, 0));
        if (EspHeadDot.IsChecked == true && Project(headCenter) is { } hp)
        {
            double r = 0.36 * hp.Scale;
            dc.DrawEllipse(null, outline, hp.P, r, r);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(50, _espColor.R, _espColor.G, _espColor.B)), pen, hp.P, r, r);
        }

        if (EspLook.IsChecked == true)
        {
            var from = P(headCenter);
            var to = P(headCenter + Forward() * 2.4);
            Line(from, to);
            dc.DrawEllipse(col, null, to, lw + 1.2, lw + 1.2);
        }

        if (EspHealth.IsChecked == true)
        {
            double x = minX - 7, w = 3.5;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, new Rect(x - 1, minY - 1, w + 2, bh + 2), 2, 2);
            double fill = bh * Health / 100.0;
            var hpBrush = new LinearGradientBrush(Color.FromRgb(0xA9, 0xE0, 0x8F), Color.FromRgb(0x6F, 0xB8, 0x5F), 90); hpBrush.Freeze();
            dc.DrawRoundedRectangle(hpBrush, null, new Rect(x, maxY - fill, w, fill), 1.5, 1.5);
        }

        // text
        double fs = VsFont.Value;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool textOutline = EspOutline.IsChecked == true;
        void Text(string s, double size, Color c, double cx, double y, bool above = false)
        {
            var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _espFace!, size, Brushes.White, dpi);
            var origin = new Point(cx - ft.Width / 2, above ? y - ft.Height : y);
            var geo = ft.BuildGeometry(origin);
            if (textOutline)
            {
                // dark halo on the dark preview, a soft light halo on the light one
                var halo = _isDark ? Color.FromArgb(200, 0, 0, 0) : Color.FromArgb(230, 255, 250, 244);
                var o = new Pen(new SolidColorBrush(halo), _isDark ? 2.6 : 3.2) { LineJoin = PenLineJoin.Round }; o.Freeze();
                dc.DrawGeometry(null, o, geo);
            }
            var fill = new SolidColorBrush(c); fill.Freeze();
            dc.DrawGeometry(fill, null, geo);
        }

        if (EspNames.IsChecked == true)
            Text("Barista_42", fs, _isDark ? Color.FromRgb(0xF8, 0xF1, 0xE8) : Color.FromRgb(0x3A, 0x28, 0x1D), mid, minY - 3, above: true);

        double below = maxY + 3;
        if (EspDistance.IsChecked == true)
        {
            int metres = (int)Math.Round(42 / _zoom);
            Text($"{metres} m", fs * 0.88, _isDark ? Color.FromRgb(0xE4, 0xD7, 0xC9) : Color.FromRgb(0x5E, 0x48, 0x38), mid, below);
            below += fs * 0.88 * 1.3;
        }
        if (EspWeapon.IsChecked == true)
            Text("Knife", fs * 0.88, _isDark ? _espColor : Color.FromRgb((byte)(_espColor.R * 0.62), (byte)(_espColor.G * 0.62), (byte)(_espColor.B * 0.62)), mid, below);
    }

    private void UpdateChams()
    {
        if (_avatar == null) return;
        Color? want = EspMaster.IsChecked == true && EspChams.IsChecked == true ? _espColor : null;
        if (want == _chamsApplied) return;
        _chamsApplied = want;

        Material? chams = null;
        if (want is { } c)
        {
            var g = new MaterialGroup();
            var dark = Color.FromRgb((byte)(c.R * 0.55), (byte)(c.G * 0.55), (byte)(c.B * 0.55));
            g.Children.Add(new DiffuseMaterial(new SolidColorBrush(dark)));
            g.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(150, c.R, c.G, c.B))));
            g.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 40));
            g.Freeze();
            chams = g;
        }
        foreach (var p in _avatar.Parts) p.Model.Material = chams ?? p.Material;
    }

    // ------------------------------------------------------------ input
    private void Preview_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { ResetView(); return; }
        _dragging = true;
        _dragLast = e.GetPosition(PreviewStage);
        _dragLastTime = DateTime.Now;
        _yawVelocity = 0;
        PreviewStage.CaptureMouse();
        e.Handled = true;
    }

    private void Preview_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var p = e.GetPosition(PreviewStage);
        var now = DateTime.Now;
        double dx = p.X - _dragLast.X, dy = p.Y - _dragLast.Y;
        double dt = Math.Max(0.001, (now - _dragLastTime).TotalSeconds);
        _yaw += dx * 0.6;
        _pitchTarget = _pitch = Math.Clamp(_pitch + dy * 0.3, -20, 40);
        _yawVelocity = _yawVelocity * 0.6 + dx * 0.6 / dt * 0.4;
        _dragLast = p;
        _dragLastTime = now;
        _lastInteraction = now;
    }

    private void Preview_MouseUp(object sender, MouseButtonEventArgs e) => PreviewStage.ReleaseMouseCapture();

    private void Preview_LostCapture(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        if ((DateTime.Now - _dragLastTime).TotalMilliseconds > 80) _yawVelocity = 0;   // let go without a flick
        _yawVelocity = Math.Clamp(_yawVelocity, -720, 720);
        _lastInteraction = DateTime.Now;
    }

    private void Preview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        Zoom(e.Delta > 0 ? 1.12 : 1 / 1.12);
        e.Handled = true;
    }

    private void Zoom(double factor)
    {
        _zoomTarget = Math.Clamp(_zoomTarget * factor, MinZoom, MaxZoom);
        _lastInteraction = DateTime.Now;
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Zoom(1.2);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Zoom(1 / 1.2);
    private void Fit_Click(object sender, RoutedEventArgs e) => ResetView();

    private void ResetView()
    {
        _zoomTarget = 1;
        _pitchTarget = 6;
        _yawVelocity = 0;
    }

    private void EspColor_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Background: SolidColorBrush b }) _espColor = b.Color;
    }
}
