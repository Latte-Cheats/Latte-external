using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Latte;

/// <summary>Effects for a custom background picture or video. Saved in settings.json.</summary>
public sealed class MediaBg
{
    public string Path { get; set; } = "";
    public string OriginalName { get; set; } = "";
    public bool IsVideo { get; set; }
    public double Blend { get; set; } = 35;      // % wash with the theme's own colour (keeps text readable)
    public double Darken { get; set; }           // % black over the top
    public double Blur { get; set; }             // px
    public bool Mono { get; set; }               // black & white
    public bool Tint { get; set; }               // theme-colour tint
    public bool Vignette { get; set; }
    public bool Paused { get; set; }
    /// <summary>One of the built-in Latte backgrounds ("amber-cafe"…): its file is found next to the app, not stored.</summary>
    public string Preset { get; set; } = "";
    /// <summary>Sidebar only: show a frosted copy of the main background behind it instead of a file of its own.</summary>
    public bool Mirror { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public bool HasMedia => Path.Length > 0 || Mirror;

    public static readonly string[] ImageExts = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"];
    public static readonly string[] VideoExts = [".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm"];

    public static bool IsImageFile(string p) => ImageExts.Contains(System.IO.Path.GetExtension(p).ToLowerInvariant());
    public static bool IsVideoFile(string p) => VideoExts.Contains(System.IO.Path.GetExtension(p).ToLowerInvariant());
}

/// <summary>Black &amp; white, theme-colour tint and brightness, as one pixel shader (ps_2_0, so it also runs in software).</summary>
public sealed class MediaFxEffect : ShaderEffect
{
    private static readonly PixelShader Shader = new() { UriSource = new Uri("pack://application:,,,/Shaders/MediaFx.ps") };

    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(MediaFxEffect), 0);
    public static readonly DependencyProperty MonoProperty = DependencyProperty.Register(nameof(Mono), typeof(double), typeof(MediaFxEffect),
        new UIPropertyMetadata(0.0, PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty TintColorProperty = DependencyProperty.Register(nameof(TintColor), typeof(Color), typeof(MediaFxEffect),
        new UIPropertyMetadata(Colors.White, PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(nameof(Tint), typeof(double), typeof(MediaFxEffect),
        new UIPropertyMetadata(0.0, PixelShaderConstantCallback(2)));
    public static readonly DependencyProperty BrightProperty = DependencyProperty.Register(nameof(Bright), typeof(double), typeof(MediaFxEffect),
        new UIPropertyMetadata(1.0, PixelShaderConstantCallback(3)));

    public MediaFxEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(MonoProperty);
        UpdateShaderValue(TintColorProperty);
        UpdateShaderValue(TintProperty);
        UpdateShaderValue(BrightProperty);
    }

    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public double Mono { get => (double)GetValue(MonoProperty); set => SetValue(MonoProperty, value); }
    public Color TintColor { get => (Color)GetValue(TintColorProperty); set => SetValue(TintColorProperty, value); }
    public double Tint { get => (double)GetValue(TintProperty); set => SetValue(TintProperty, value); }
    public double Bright { get => (double)GetValue(BrightProperty); set => SetValue(BrightProperty, value); }
}

/// <summary>
/// A full-size layer that shows a picture or a looping, muted video with effects on top:
/// blur, black &amp; white, tint, a wash of the theme colour, darken and a vignette.
/// </summary>
public sealed class MediaLayer : Grid
{
    private readonly Grid _blurHost = new();
    private readonly BlurEffect _blur = new() { Radius = 0, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
    private readonly MediaFxEffect _fx = new();
    private readonly Rectangle _wash = new(), _dark = new() { Fill = Brushes.Black }, _vignette = new();
    private Image? _image;
    private MediaElement? _video;
    private Rectangle? _mirror;
    private FrameworkElement? _mirrorSource;
    private bool _wantPlay;

    /// <summary>Resource key of the theme colour the picture is blended with (Bg.Window or Bg.Sidebar).</summary>
    public string WashKey { get => _washKey; set { _washKey = value; _wash.SetResourceReference(Shape.FillProperty, value); } }
    private string _washKey = "Bg.Window";

    public bool HasMedia => _image != null || _video != null || _mirror != null;
    public bool IsMirror => _mirror != null;
    public bool IsVideo => _video != null;

    /// <summary>Raised when a video can't be played (missing codec, broken file).</summary>
    public event Action<string>? VideoFailed;
    /// <summary>Raised once a video has its first frame.</summary>
    public event Action? VideoReady;

    public MediaLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Visibility = Visibility.Collapsed;
        _blurHost.Effect = _blur;
        var v = new RadialGradientBrush { RadiusX = 0.75, RadiusY = 0.75 };
        v.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.45));
        v.GradientStops.Add(new GradientStop(Color.FromArgb(200, 0, 0, 0), 1));
        v.Freeze();
        _vignette.Fill = v;
        _vignette.Visibility = Visibility.Collapsed;
        Children.Add(_blurHost);
        Children.Add(_wash);
        Children.Add(_dark);
        Children.Add(_vignette);
        WashKey = _washKey;
        SizeChanged += (_, _) => UpdateMirror();
    }

    /// <summary>
    /// Shows exactly the part of another layer that sits behind this one (blurred like frosted glass by <see cref="ApplyFx"/>).
    /// A video keeps playing in sync, since it's the same picture.
    /// </summary>
    public void ShowMirror(FrameworkElement source)
    {
        Clear();
        _mirrorSource = source;
        _mirror = new Rectangle { Effect = _fx };
        _blurHost.Children.Add(_mirror);
        Visibility = Visibility.Visible;
        UpdateMirror();
    }

    private void UpdateMirror()
    {
        if (_mirror == null || _mirrorSource == null || ActualWidth < 1 || ActualHeight < 1) return;
        double over = -_blurHost.Margin.Left;
        var origin = TranslatePoint(new Point(-over, -over), _mirrorSource);
        _mirror.Fill = new VisualBrush(_mirrorSource)
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(origin, new Size(ActualWidth + 2 * over, ActualHeight + 2 * over)),
        };
    }

    /// <summary>Shows a picture. Throws if the file isn't an image WPF can read.</summary>
    public void ShowImage(string path)
    {
        var bmp = new BitmapImage();
        using (var fs = File.OpenRead(path))   // OnLoad + our own stream: the file is never kept locked
        {
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.StreamSource = fs;
            bmp.EndInit();
        }
        // very large photos are scaled down so they don't eat memory
        BitmapSource src = bmp;
        if (bmp.PixelWidth > 2560)
        {
            double k = 2560.0 / bmp.PixelWidth;
            src = new TransformedBitmap(bmp, new ScaleTransform(k, k));
        }
        src.Freeze();
        Clear();
        _image = new Image { Source = src, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Effect = _fx };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _blurHost.Children.Add(_image);
        Visibility = Visibility.Visible;
    }

    /// <summary>Plays a muted, looping video. Failures arrive later through <see cref="VideoFailed"/>.</summary>
    public void ShowVideo(string path, bool play, TimeSpan? still = null)
    {
        Clear();
        var me = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            IsMuted = true,
            Volume = 0,
            Stretch = Stretch.UniformToFill,
            ScrubbingEnabled = true,
            Effect = _fx,
        };
        me.MediaEnded += (_, _) => { me.Position = TimeSpan.Zero; if (_wantPlay) me.Play(); };
        me.MediaFailed += (_, e) =>
        {
            if (_video != me) return;
            Clear();
            VideoFailed?.Invoke(e.ErrorException?.Message ?? "unknown error");
        };
        me.MediaOpened += (_, _) =>
        {
            if (_video != me) return;
            if (still is { } t)
            {
                // screenshot mode: show one frame instead of playing
                me.Pause();
                me.Position = me.NaturalDuration.HasTimeSpan && me.NaturalDuration.TimeSpan > t ? t : TimeSpan.Zero;
            }
            VideoReady?.Invoke();
        };
        _video = me;
        _wantPlay = play && still == null;
        _blurHost.Children.Add(me);
        Visibility = Visibility.Visible;
        me.Source = new Uri(path, UriKind.Absolute);
        if (still != null) { me.Play(); me.Pause(); }   // opens the file and shows a frame without playing
        else if (_wantPlay) me.Play();
        else { me.Play(); me.Pause(); }
    }

    public void SetPlaying(bool play)
    {
        if (_video == null) return;
        _wantPlay = play;
        if (play) _video.Play(); else _video.Pause();
    }

    /// <summary>Pauses without changing what the user chose (used while the window is minimized).</summary>
    public void Suspend(bool suspended)
    {
        if (_video == null || !_wantPlay) return;
        if (suspended) _video.Pause(); else _video.Play();
    }

    public void Clear()
    {
        if (_video != null)
        {
            var old = _video;
            _video = null;
            old.Stop();
            old.Close();      // releases the file
            old.Source = null;
        }
        _image = null;
        _mirror = null;
        _mirrorSource = null;
        _blurHost.Children.Clear();
        Visibility = Visibility.Collapsed;
    }

    public void ApplyFx(MediaBg fx, Color tint, bool lightTheme = false)
    {
        _blur.Radius = Math.Clamp(fx.Blur, 0, 40);
        // blur softens the edges into transparency: overscan the picture so the edges stay solid
        double over = fx.Blur > 0 ? fx.Blur * 2 + 4 : 0;
        _blurHost.Margin = new Thickness(-over);
        UpdateMirror();
        _fx.Mono = fx.Mono ? 1 : 0;
        _fx.Tint = fx.Tint ? 0.55 : 0;
        _fx.TintColor = tint;
        _fx.Bright = 1;
        // light text colours are softer, so the light theme blends a little more for the same setting
        double blend = fx.Blend / 100.0;
        if (lightTheme) blend += (0.95 - blend) * 0.3;
        _wash.Opacity = Math.Clamp(blend, 0, 0.95);
        _dark.Opacity = Math.Clamp(fx.Darken / 100.0, 0, 0.9);
        _vignette.Visibility = fx.Vignette ? Visibility.Visible : Visibility.Collapsed;
    }
}
