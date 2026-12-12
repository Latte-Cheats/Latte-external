using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Latte;

/// <summary>Settings › Image &amp; video background: your own picture or video behind the menu and the sidebar, with effects.</summary>
public partial class MenuWindow
{
    private sealed record FxPreset(string Name, double Darken, double Blur, bool Mono, bool Tint, bool Vignette, Color From, Color To);

    private static readonly FxPreset[] FxPresets =
    [
        new("None",   0,  0,  false, false, false, Color.FromRgb(0xE8, 0xB0, 0x7A), Color.FromRgb(0x7A, 0x4F, 0xA0)),
        new("Dark",   45, 0,  false, false, true,  Color.FromRgb(0x3A, 0x2A, 0x22), Color.FromRgb(0x0E, 0x0A, 0x08)),
        new("Mono",   15, 0,  true,  false, false, Color.FromRgb(0xD6, 0xD6, 0xD6), Color.FromRgb(0x3A, 0x3A, 0x3A)),
        new("Noir",   40, 0,  true,  false, true,  Color.FromRgb(0x6A, 0x6A, 0x6A), Color.FromRgb(0x05, 0x05, 0x05)),
        new("Dreamy", 0,  14, false, false, false, Color.FromRgb(0xF3, 0xC6, 0xD8), Color.FromRgb(0xB9, 0xC7, 0xF0)),
        new("Soft",   20, 6,  false, false, false, Color.FromRgb(0xC9, 0xA9, 0x8C), Color.FromRgb(0x6E, 0x5A, 0x4E)),
        new("Warm",   10, 0,  false, true,  false, default, default),   // swatch = the theme colour
    ];

    private const double MainBlendDefault = 45, SideBlendDefault = 72;
    private const long CopyLimit = 500L * 1024 * 1024;   // bigger videos play from where they are

    private MediaBg _mediaMain = new() { Blend = MainBlendDefault }, _mediaSide = new() { Blend = SideBlendDefault };
    private bool _mediaSideTab, _fxSync;
    private int _videosLoading;
    private bool _mediaDropped;   // a saved file went missing: save once loading is done so it isn't reported again
    private readonly bool[] _announceVideo = new bool[2];   // log "video set" once the first frame shows, not before
    private double _shotVideoAt = 2;

    private MediaBg CurMedia => _mediaSideTab ? _mediaSide : _mediaMain;
    private MediaLayer CurLayer => _mediaSideTab ? SideMedia : MainMedia;
    private static string MediaDir => Path.Combine(SettingsDir, "media");

    // ================================================================ setup
    private void InitMedia()
    {
        foreach (var p in FxPresets)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("ThemeTile"),
                GroupName = "FxPreset",
                Content = p.Name,
                Tag = p.Name,
                Width = 66,
                Margin = new Thickness(0, 0, 8, 10),
            };
            if (p.Name == "Warm") rb.SetResourceReference(Control.BackgroundProperty, "Accent.Gradient");
            else rb.Background = Frozen(new LinearGradientBrush(p.From, p.To, 45));
            System.Windows.Automation.AutomationProperties.SetName(rb, "Effect " + p.Name);
            rb.Checked += (_, _) => { if (!_fxSync) ApplyFxPreset(p); };   // Checked, not Click: works for keyboard and screen readers too
            FxPresetPanel.Children.Add(rb);
        }

        foreach (var s in new RangeBase[] { FxBlend, FxDarken, FxBlur })
            s.ValueChanged += (_, _) => FxControlsChanged();
        foreach (var c in new ToggleButton[] { FxMono, FxTint, FxVignette })
        {
            c.Checked += (_, _) => FxControlsChanged();
            c.Unchecked += (_, _) => FxControlsChanged();
        }
        MediaPlay.Checked += (_, _) => MediaPlayChanged();
        MediaPlay.Unchecked += (_, _) => MediaPlayChanged();

        foreach (var (layer, side) in new[] { (MainMedia, false), (SideMedia, true) })
        {
            layer.VideoReady += () =>
            {
                _videosLoading = Math.Max(0, _videosLoading - 1);
                var bg = side ? _mediaSide : _mediaMain;
                if (_announceVideo[side ? 1 : 0]) Log("OK", $"{(side ? "Sidebar" : "Background")} video set: {bg.OriginalName}");
                _announceVideo[side ? 1 : 0] = false;
                UpdateMediaPreview();
            };
            layer.VideoFailed += _ =>
            {
                _videosLoading = Math.Max(0, _videosLoading - 1);
                var bg = side ? _mediaSide : _mediaMain;
                var name = bg.OriginalName;
                bg.Path = "";
                ApplyMediaLook();
                UpdateMediaUi();
                _announceVideo[side ? 1 : 0] = false;
                ShowMediaHint($"\"{name}\" can't be played on this PC. Try an MP4 (H.264) video.", true);
                Log("WARN", $"Couldn't play \"{name}\" as a background video");
                SaveSoon();
            };
            layer.SizeChanged += (_, _) => { if (layer == CurLayer) UpdateMediaPreview(); };
        }

        // a minimized menu doesn't need to keep decoding video
        StateChanged += (_, _) =>
        {
            bool min = WindowState == WindowState.Minimized;
            MainMedia.Suspend(min);
            SideMedia.Suspend(min);
        };

        SyncFxControls();
        UpdateMediaUi();
    }

    // ================================================================ choosing a file
    private void MediaChoose_Click(object sender, RoutedEventArgs e)
    {
        string all = string.Join(";", MediaBg.ImageExts.Concat(MediaBg.VideoExts).Select(x => "*" + x));
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = _mediaSideTab ? "Choose a sidebar picture or video" : "Choose a background picture or video",
            Filter = $"Pictures and videos|{all}|Pictures|{string.Join(";", MediaBg.ImageExts.Select(x => "*" + x))}" +
                     $"|Videos|{string.Join(";", MediaBg.VideoExts.Select(x => "*" + x))}",
        };
        if (dlg.ShowDialog(this) != true) return;
        UseMediaFile(_mediaSideTab, dlg.FileName, copy: !NoSave);
    }

    private void MediaDrop_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedMedia(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void MediaDrop_Drop(object sender, DragEventArgs e)
    {
        if (DroppedMedia(e) is { } file) UseMediaFile(_mediaSideTab, file, copy: !NoSave);
        e.Handled = true;
    }

    private static string? DroppedMedia(DragEventArgs e) =>
        (e.Data.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault(f => MediaBg.IsImageFile(f) || MediaBg.IsVideoFile(f));

    /// <summary>Shows a picture or video on the main background or the sidebar, then keeps a copy of it in the settings folder.</summary>
    private void UseMediaFile(bool side, string file, bool copy, LatteBg? preset = null)
    {
        var layer = side ? SideMedia : MainMedia;
        var bg = side ? _mediaSide : _mediaMain;
        string where = side ? "Sidebar" : "Background";
        bool video = MediaBg.IsVideoFile(file);
        HideMediaHint();

        if (!File.Exists(file)) { ShowMediaHint("That file doesn't exist any more.", true); return; }
        if (!video && !MediaBg.IsImageFile(file)) { ShowMediaHint("Pick a picture (PNG, JPG, WebP, GIF…) or a video (MP4, MOV, WMV…).", true); return; }

        if (video)
        {
            _videosLoading++;
            layer.ShowVideo(file, play: !bg.Paused, still: _frozen ? TimeSpan.FromSeconds(_shotVideoAt) : null);
        }
        else
        {
            try { layer.ShowImage(file); }
            catch
            {
                ShowMediaHint("That picture can't be opened. Try a PNG or JPG.", true);
                return;   // the old background stays as it was
            }
        }

        string oldPath = bg.Path;
        bg.Path = file;
        bg.OriginalName = Path.GetFileName(file);
        bg.IsVideo = video;
        bg.Preset = preset?.Id ?? "";
        bg.Mirror = false;
        if (preset != null) bg.OriginalName = preset.Name;
        ApplyMediaLook();
        SyncFxControls();
        UpdateMediaUi();
        if (video) _announceVideo[side ? 1 : 0] = !_loading;
        else if (!_loading) Log("OK", $"{where} picture set: {bg.OriginalName}");
        if (copy) _ = StoreMediaCopy(side, file, oldPath);
        SaveSoon();
    }

    /// <summary>Copies the file into the settings folder so it survives the original being moved or deleted.</summary>
    private async Task StoreMediaCopy(bool side, string file, string oldPath)
    {
        var bg = side ? _mediaSide : _mediaMain;
        string prefix = side ? "sidebar-" : "main-";
        long size;
        try { size = new FileInfo(file).Length; } catch { return; }

        if (size > CopyLimit)
        {
            ShowMediaHint("Big file, so it plays from where it's saved. Don't move or delete it.", false);
            DeleteStoredMedia(prefix, keep: null, alsoIf: oldPath);
            return;
        }

        string dst = Path.Combine(MediaDir, prefix + DateTime.Now.Ticks + Path.GetExtension(file).ToLowerInvariant());
        try
        {
            if (size > 20 * 1024 * 1024) ShowMediaHint("Saving a copy…", false);
            await Task.Run(() => { Directory.CreateDirectory(MediaDir); File.Copy(file, dst, true); });
        }
        catch
        {
            ShowMediaHint("Couldn't save a copy, so it plays from where it's saved. Don't move or delete it.", false);
            return;
        }

        if (bg.Path != file)
        {
            // something else was picked while copying: this copy isn't needed
            try { File.Delete(dst); } catch { }
            return;
        }
        bg.Path = dst;   // the layer keeps showing the original until next launch, which is the same picture
        HideMediaHint();
        DeleteStoredMedia(prefix, keep: dst, alsoIf: null);
        SaveSoon();
    }

    /// <summary>Removes our stored copies for one slot (in-use files are left for the next launch to tidy up).</summary>
    private static void DeleteStoredMedia(string prefix, string? keep, string? alsoIf)
    {
        try
        {
            if (!Directory.Exists(MediaDir)) return;
            foreach (var f in Directory.GetFiles(MediaDir, prefix + "*"))
                if (!string.Equals(f, keep, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(f); } catch { }
        }
        catch { }
        _ = alsoIf;   // the original file outside our folder is never touched
    }

    private void MediaRemove_Click(object sender, RoutedEventArgs e)
    {
        var bg = CurMedia;
        if (!bg.HasMedia) return;
        string where = _mediaSideTab ? "Sidebar" : "Background";
        CurLayer.Clear();
        bg.Path = "";
        bg.OriginalName = "";
        bg.IsVideo = false;
        bg.Preset = "";
        bg.Mirror = false;
        if (!_mediaSideTab) MarkLatteTile(null);
        if (!NoSave) DeleteStoredMedia(_mediaSideTab ? "sidebar-" : "main-", keep: null, alsoIf: null);
        HideMediaHint();
        ApplyMediaLook();
        UpdateMediaUi();
        Log("INFO", $"{where} picture removed");
        SaveSoon();
    }

    private void MediaPlayChanged()
    {
        if (_fxSync) return;
        CurMedia.Paused = MediaPlay.IsChecked != true;
        CurLayer.SetPlaying(!CurMedia.Paused);
        SaveSoon();
    }

    // ================================================================ effects
    private void MediaTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _mediaSideTab = MediaTabSide.IsChecked == true;
        HideMediaHint();
        SyncFxControls();
        UpdateMediaUi();
    }

    private void ApplyFxPreset(FxPreset p)
    {
        var bg = CurMedia;
        bg.Darken = p.Darken;
        bg.Blur = p.Blur;
        bg.Mono = p.Mono;
        bg.Tint = p.Tint;
        bg.Vignette = p.Vignette;
        SyncFxControls();
        ApplyMediaLook();
        if (_lookReady && !_loading) Log("INFO", $"{(_mediaSideTab ? "Sidebar" : "Background")} effect: {p.Name}");
        SaveSoon();
    }

    private void FxControlsChanged()
    {
        if (_fxSync) return;
        var bg = CurMedia;
        bg.Blend = FxBlend.Value;
        bg.Darken = FxDarken.Value;
        bg.Blur = FxBlur.Value;
        bg.Mono = FxMono.IsChecked == true;
        bg.Tint = FxTint.IsChecked == true;
        bg.Vignette = FxVignette.IsChecked == true;
        MarkFxPreset();
        ApplyMediaLook();
        SaveSoon();
    }

    /// <summary>Puts the selected slot's effects into the controls without counting it as a change.</summary>
    private void SyncFxControls()
    {
        _fxSync = true;
        try
        {
            var bg = CurMedia;
            FxBlend.Value = bg.Blend;
            FxDarken.Value = bg.Darken;
            FxBlur.Value = bg.Blur;
            FxMono.IsChecked = bg.Mono;
            FxTint.IsChecked = bg.Tint;
            FxVignette.IsChecked = bg.Vignette;
            MediaPlay.IsChecked = !bg.Paused;
            MarkFxPreset();
        }
        finally { _fxSync = false; }
    }

    /// <summary>Ticks the effect tile that matches the current values (none if they've been tweaked).</summary>
    private void MarkFxPreset()
    {
        bool was = _fxSync;
        _fxSync = true;   // ticking a tile here must not apply it again
        var bg = CurMedia;
        var match = FxPresets.FirstOrDefault(p => Math.Abs(p.Darken - bg.Darken) < 0.5 && Math.Abs(p.Blur - bg.Blur) < 0.5
                                                  && p.Mono == bg.Mono && p.Tint == bg.Tint && p.Vignette == bg.Vignette);
        foreach (RadioButton rb in FxPresetPanel.Children)
            rb.IsChecked = match != null && (string)rb.Tag == match.Name;
        _fxSync = was;
    }

    /// <summary>Called from ApplyLook too: effects follow the colour theme and the menu opacity.</summary>
    private void ApplyMediaLook()
    {
        if (FxPresetPanel == null) return;
        var tint = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.Orange;
        double op = Math.Clamp(MsOp.Value / 100.0, 0.4, 1.0);
        MainMedia.ApplyFx(_mediaMain, tint, !_isDark);
        SideMedia.ApplyFx(_mediaSide, tint, !_isDark);
        MainMedia.Opacity = SideMedia.Opacity = op;

        // a sidebar that mirrors the background has nothing to show while there's no background
        bool sideShows = SideMedia.HasMedia && (!SideMedia.IsMirror || MainMedia.HasMedia);
        SideMedia.Visibility = sideShows ? Visibility.Visible : Visibility.Collapsed;
        // the sidebar's own colour moves into the blend layer so the picture shows through
        if (sideShows) SidebarBox.Background = Brushes.Transparent;
        else SidebarBox.SetResourceReference(Border.BackgroundProperty, "Bg.Sidebar");
    }

    private void UpdateMediaUi()
    {
        var bg = CurMedia;
        bool has = bg.HasMedia && CurLayer.HasMedia;
        var preset = LatteBackgrounds.FirstOrDefault(l => l.Id == bg.Preset);
        MediaName.Text = !has ? "No picture or video"
            : bg.Mirror ? "Matches the background"
            : preset != null ? preset.Name : bg.OriginalName;
        MediaInfo.Text = !has ? "PNG, JPG, WebP, GIF · MP4, MOV, WMV, AVI, MKV, WebM"
            : bg.Mirror ? "A frosted copy of the main background, so the sidebar always fits it"
            : (preset != null ? "Latte background · " : "") + (bg.IsVideo ? "Video · muted and looping" : "Picture")
              + (_mediaSideTab ? " · behind the sidebar" : " · behind the whole menu");
        MediaRemoveBtn.IsEnabled = has;
        LatteGallery.Visibility = _mediaSideTab ? Visibility.Collapsed : Visibility.Visible;
        MediaMatchBtn.Visibility = _mediaSideTab && !_mediaSide.Mirror ? Visibility.Visible : Visibility.Collapsed;
        MediaPlayRow.Visibility = has && bg.IsVideo && !bg.Mirror ? Visibility.Visible : Visibility.Collapsed;
        MediaEmpty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        MediaFxPanel.IsEnabled = has;
        MediaFxPanel.Opacity = has ? 1 : 0.45;
        UpdateMediaPreview();
    }

    private void UpdateMediaPreview()
    {
        var layer = CurLayer;
        MediaPreview.Width = 248;
        if (!CurMedia.HasMedia || !layer.HasMedia || layer.ActualWidth < 1 || layer.ActualHeight < 1)
        {
            MediaPreview.Background = null;
            return;
        }
        // the sidebar preview is a little sidebar: the whole strip, same shape
        if (_mediaSideTab) MediaPreview.Width = Math.Clamp(139 * layer.ActualWidth / layer.ActualHeight, 30, 248);
        // the live layer itself, so the preview shows every effect (and the video playing)
        MediaPreview.Background = new VisualBrush(layer)
        {
            Stretch = Stretch.UniformToFill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, layer.ActualWidth, layer.ActualHeight),
        };
    }

    private void ShowMediaHint(string text, bool error)
    {
        MediaHint.Text = text;
        MediaHint.SetResourceReference(TextBlock.ForegroundProperty, error ? "Danger" : "Text.Secondary");
        MediaHint.Visibility = Visibility.Visible;
    }

    private void HideMediaHint() => MediaHint.Visibility = Visibility.Collapsed;

    /// <summary>Screenshot option: "--fx-main Noir" or "--fx-side blend=70,blur=6,mono,tint,vignette,dark=30".</summary>
    private void FxFor(bool side, string spec)
    {
        var bg = side ? _mediaSide : _mediaMain;
        if (FxPresets.FirstOrDefault(p => p.Name.Equals(spec, StringComparison.OrdinalIgnoreCase)) is { } preset)
        {
            bg.Darken = preset.Darken; bg.Blur = preset.Blur; bg.Mono = preset.Mono; bg.Tint = preset.Tint; bg.Vignette = preset.Vignette;
        }
        else
        {
            foreach (var part in spec.Split(','))
            {
                var kv = part.Split('=');
                double n = kv.Length > 1 ? Num(kv[1]) : 0;
                switch (kv[0])
                {
                    case "blend": bg.Blend = n; break;
                    case "dark": bg.Darken = n; break;
                    case "blur": bg.Blur = n; break;
                    case "mono": bg.Mono = true; break;
                    case "tint": bg.Tint = true; break;
                    case "vignette": bg.Vignette = true; break;
                }
            }
        }
        SyncFxControls();
        ApplyMediaLook();
        UpdateMediaUi();
    }

    // ================================================================ saving
    private static MediaBg CleanMedia(MediaBg? m, double blend)
    {
        m ??= new MediaBg { Blend = blend };
        m.Path ??= "";
        m.OriginalName ??= "";
        m.Preset ??= "";
        m.Blend = Math.Clamp(m.Blend, 0, 90);
        m.Darken = Math.Clamp(m.Darken, 0, 80);
        m.Blur = Math.Clamp(m.Blur, 0, 30);
        return m;
    }

    /// <summary>Restores saved backgrounds. A file that has gone missing is dropped with a note in the log.</summary>
    private void RestoreMedia(MediaBg? main, MediaBg? side)
    {
        _mediaMain = CleanMedia(main, MainBlendDefault);
        _mediaSide = CleanMedia(side, SideBlendDefault);
        foreach (var (bg, isSide) in new[] { (_mediaMain, false), (_mediaSide, true) })
        {
            if (isSide && bg.Mirror) { UseMirror(log: false); continue; }
            if (!bg.HasMedia) continue;
            // a Latte background is looked up next to the app, so moving the app folder doesn't lose it
            if (LatteBackgrounds.FirstOrDefault(l => l.Id == bg.Preset) is { } lb)
            {
                string p = LattePath(lb, bg.IsVideo);
                bg.Path = "";
                if (File.Exists(p)) { UseMediaFile(isSide, p, copy: false, preset: lb); continue; }
                _mediaDropped = true; bg.Preset = ""; bg.OriginalName = "";
                Log("WARN", $"The Latte background \"{lb.Name}\" is missing from the app folder, so it was removed");
                continue;
            }
            string path = bg.Path, name = bg.OriginalName;
            bg.Path = "";
            if (File.Exists(path)) UseMediaFile(isSide, path, copy: false);
            if (bg.Path.Length == 0) { _mediaDropped = true; bg.OriginalName = ""; Log("WARN", $"Couldn't find the {(isSide ? "sidebar" : "background")} file \"{name}\", so it was removed"); continue; }
            bg.OriginalName = name;
        }
        // tidy copies nothing points at any more
        try
        {
            if (Directory.Exists(MediaDir))
                foreach (var f in Directory.GetFiles(MediaDir))
                    if (!string.Equals(f, _mediaMain.Path, StringComparison.OrdinalIgnoreCase) && !string.Equals(f, _mediaSide.Path, StringComparison.OrdinalIgnoreCase))
                        try { File.Delete(f); } catch { }
        }
        catch { }
        SyncFxControls();
        MarkLatteTile(_mediaMain.Preset.Length > 0 ? _mediaMain.Preset : null);
        UpdateMediaUi();
    }

    /// <summary>The sidebar shows a frosted copy of the main background behind it.</summary>
    private void UseMirror(bool log)
    {
        SideMedia.ShowMirror(MainMedia);
        _mediaSide.Path = "";
        _mediaSide.IsVideo = false;
        _mediaSide.Preset = "";
        _mediaSide.Mirror = true;
        _mediaSide.OriginalName = "Matches the background";
        if (!NoSave) DeleteStoredMedia("sidebar-", keep: null, alsoIf: null);
        ApplyMediaLook();
        SyncFxControls();
        UpdateMediaUi();
        if (log) Log("OK", "Sidebar now matches the background");
        SaveSoon();
    }

    private void MediaMatch_Click(object sender, RoutedEventArgs e)
    {
        _mediaSide.Blur = Math.Max(_mediaSide.Blur, MirrorBlur);
        _mediaSide.Blend = MirrorBlend;
        UseMirror(log: true);
    }

    private void ResetMedia()
    {
        MainMedia.Clear();
        SideMedia.Clear();
        _mediaMain = new MediaBg { Blend = MainBlendDefault };
        _mediaSide = new MediaBg { Blend = SideBlendDefault };
        MarkLatteTile(null);
        if (!NoSave) { DeleteStoredMedia("main-", null, null); DeleteStoredMedia("sidebar-", null, null); }
        HideMediaHint();
        SyncFxControls();
        UpdateMediaUi();
        ApplyMediaLook();
    }

    /// <summary>Screenshot mode: waits until background videos show a frame (or give up after a few seconds).</summary>
    private async Task WaitForVideos()
    {
        for (int i = 0; i < 80 && _videosLoading > 0; i++) await Task.Delay(100);
        if (MainMedia.IsVideo || SideMedia.IsVideo) await Task.Delay(700);
    }
}
