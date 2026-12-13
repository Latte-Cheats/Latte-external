using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Latte.Modules;

// Screen-text weapon detection: Rivals does not expose the equipped weapon under Character or Backpack, and the HUD
// tree path is unstable - but the game paints the weapon name as big readable text on the HUD card ("Sniper",
// "Crossbow", etc.). This module captures the screen, runs Windows.Media.Ocr over it, and matches recognised words
// against the known Rivals weapon list. Once a weapon is found it remembers the on-screen rectangle; next scan only
// touches that rectangle for speed. If the game gets rid of the HUD or the text moves, the cached rect misses and we
// fall back to a full-screen scan.
//
// Threading: the Scan() method is fully async and does not touch WPF. Call it from a background Task; the result
// lives in the static LastWeapon / LastWhen / Status fields which Wire.cs reads on the UI thread.
internal static class WeaponOcr
{
    public static string LastWeapon { get; private set; } = "";
    public static DateTime LastWhen { get; private set; } = DateTime.MinValue;
    public static string Status { get; private set; } = "Not scanned yet";
    public static Rectangle? CachedRect { get; private set; } = null;
    public static bool Available => _engine != null;

    static readonly OcrEngine? _engine = OcrEngine.TryCreateFromUserProfileLanguages();
    static int _busy;
    static DateTime _lastFullScan = DateTime.MinValue;   // throttle expensive full-screen fallback; cached-rect scans are cheap
    static int _cachedMissStreak;                        // tolerate transient cached-rect misses before invalidating

    // Case-insensitive, preserve the canonical casing we return.
    static readonly Dictionary<string, string> _weaponLookup = BuildLookup();
    static Dictionary<string, string> BuildLookup()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in RivalsWeapons.All)
        {
            // Full name match.
            d[w.Name] = w.Name;
            // First token when multi-word (e.g. "Dragon Lunger" -> "Dragon").
            var parts = w.Name.Split(' ', 2);
            if (parts.Length > 1 && parts[0].Length >= 4 && !d.ContainsKey(parts[0]))
                d[parts[0]] = w.Name;
        }
        return d;
    }

    // Lock so the caller can safely "poll" from multiple threads; only one scan runs at once.
    // Runs on a dedicated BelowNormal-priority thread so it never steals time from the scene scanner or the ESP
    // renderer - the ThreadPool worker previously ran at Normal and was the direct cause of ESP jitter during moves.
    public static bool TryScan(Action<string>? diag = null, CancellationToken ct = default)
    {
        if (_engine == null) { Status = "OCR engine unavailable"; return false; }
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;
        var t = new Thread(() =>
        {
            try { ScanAsync(diag, ct).GetAwaiter().GetResult(); }
            catch (Exception e) { Status = "scan error: " + e.Message; diag?.Invoke("WeaponOcr error: " + e); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "WeaponOcr" };
        t.Start();
        return true;
    }

    static async Task ScanAsync(Action<string>? diag, CancellationToken ct)
    {
        var rect = CachedRect ?? PrimaryScreen();
        var weapon = await TryRect(rect, diag);
        if (!string.IsNullOrEmpty(weapon)) _cachedMissStreak = 0;
        if (string.IsNullOrEmpty(weapon) && CachedRect.HasValue)
        {
            // A Rivals weapon switch keeps the HUD card in the same screen spot but changes the text. The padded
            // cached rect usually still covers the new word, but a single OCR miss can slip through (motion blur,
            // frame of animation, dark-aim overlay). Tolerate 2 cached-rect misses before invalidating the cache -
            // the 3rd miss expands to a full-screen scan, throttled to every 750 ms. That gives weapon-switch
            // reaction well under half a second in the common case without cooking the CPU when the HUD is hidden.
            _cachedMissStreak++;
            if (_cachedMissStreak >= 3 && (DateTime.UtcNow - _lastFullScan).TotalMilliseconds >= 750)
            {
                _lastFullScan = DateTime.UtcNow;
                CachedRect = null;
                _cachedMissStreak = 0;
                weapon = await TryRect(PrimaryScreen(), diag);
            }
        }
        ct.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(weapon))
        {
            LastWeapon = weapon;
            LastWhen = DateTime.UtcNow;
            Status = "OCR: " + weapon;
        }
        else
        {
            Status = "Unable to detect weapon - enable the Rivals HUD (bottom-right card or left sidebar)";
            // Keep LastWeapon; the caller decides whether to clear or hold.
        }
    }

    static Rectangle PrimaryScreen()
    {
        // Primary monitor bounds via WinForms (already a project reference). SystemParameters.PrimaryScreenWidth is the
        // DIP width; we want pixel dimensions for screen capture, which SystemInformation.VirtualScreen provides.
        var screen = System.Windows.Forms.Screen.PrimaryScreen;
        if (screen == null) return new Rectangle(0, 0, 1920, 1080);
        return new Rectangle(screen.Bounds.X, screen.Bounds.Y, screen.Bounds.Width, screen.Bounds.Height);
    }

    static async Task<string> TryRect(Rectangle rect, Action<string>? diag)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return "";
        using var bmp = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.CopyFromScreen(rect.Left, rect.Top, 0, 0, bmp.Size, CopyPixelOperation.SourceCopy);

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        // SoftwareBitmap from PNG via BitmapDecoder.
        using var ras = ms.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(ras);
        using var sb = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var ocr = await _engine!.RecognizeAsync(sb);

        // Walk every recognised word; match whole-word against our weapon lookup.
        foreach (var line in ocr.Lines)
        {
            foreach (var word in line.Words)
            {
                // Strip punctuation - Rivals HUD occasionally includes tails like "Sniper!".
                string text = new string(word.Text.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == ' ').ToArray()).Trim();
                if (text.Length < 3) continue;
                if (_weaponLookup.TryGetValue(text, out var canon))
                {
                    // Cache a generous rectangle around the found word so next scan touches just this region.
                    var bounds = word.BoundingRect;
                    int pad = 60;
                    int x = Math.Max(rect.Left, rect.Left + (int)bounds.X - pad);
                    int y = Math.Max(rect.Top, rect.Top + (int)bounds.Y - pad);
                    int w = Math.Min(rect.Right - x, (int)bounds.Width + 2 * pad);
                    int h = Math.Min(rect.Bottom - y, (int)bounds.Height + 2 * pad);
                    CachedRect = new Rectangle(x, y, Math.Max(80, w), Math.Max(60, h));
                    diag?.Invoke($"WeaponOcr matched \"{text}\" -> \"{canon}\" at {CachedRect}");
                    return canon;
                }
            }
        }
        return "";
    }
}
