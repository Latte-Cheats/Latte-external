// EasyKnifeModule: Rivals front-stab macro.
//
// The folk glitch: equip the knife, flick the camera ~92 degrees to one side, flick back, then swing. The server
// accepts the hit as coming from in front because the first flick lets the knife reach the player's hitbox from the
// side while they are still rendered facing you. The exact angle, pause and swing timing are user-tunable because
// per-user sensitivity changes the pixel delta that produces a 92 deg yaw.
//
// This is a pure client-side mouse macro - no memory writes, no camera-matrix pokes. It composes one right-flick +
// an opposite flick + a LMB click using the existing TriggerInput SendInput wrapper so it shares the same input
// serialization as every other Latte input.
//
// Honest limits:
// - We never read "the knife is currently active in-hand" from memory (no verified offset for Rivals); the gate is
//   the OCR-detected weapon name WeaponOcr.LastWeapon containing "Knife". If OCR has not yet seen the HUD this
//   returns silently.
// - "Server accepts it as a front stab" is uncalibrated folk-wisdom timing; the macro replicates what players
//   describe, with knobs for the user to tune. We do not claim guaranteed registration.
// - The macro fires on the rising edge of the user's key (default Mouse 2). We debounce a 400 ms cooldown so one
//   long press cannot chain multiple flicks.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Latte.Modules;

internal static class EasyKnifeModule
{
    static bool _prevDown;
    static DateTime _lastFire = DateTime.MinValue;
    static int _busy;

    // Call every tick from Wire.cs. Returns true if it fired this tick (for diagnostic logging).
    internal static bool Tick(ControlSettings settings, bool keyDown, Action<string>? diag)
    {
        if (!settings.Toggle("easyknife.enabled")) { _prevDown = keyDown; return false; }
        // Weapon-gate: only when OCR has identified a knife (case-insensitive substring handles "Knife", "Ninja Knife"
        // and similar variants). Without OCR we never know what's equipped; refuse rather than flick the camera on
        // a sniper and spoil the user's aim.
        var weapon = (WeaponOcr.LastWeapon ?? "").Trim();
        if (string.IsNullOrEmpty(weapon) || weapon.IndexOf("Knife", StringComparison.OrdinalIgnoreCase) < 0)
            { _prevDown = keyDown; return false; }
        bool pressed = keyDown && !_prevDown;
        _prevDown = keyDown;
        if (!pressed) return false;
        if ((DateTime.UtcNow - _lastFire).TotalMilliseconds < 400) { diag?.Invoke("EasyKnife: cooldown"); return false; }
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;
        _lastFire = DateTime.UtcNow;
        double deg = Math.Clamp(settings.Number("easyknife.flick"), 10, 180);
        int pauseMs = Math.Clamp((int)settings.Number("easyknife.pause"), 0, 100);
        // Pixel delta for one degree of yaw depends on the user's sensitivity + Roblox's internal yawRate. We can't
        // read the user's sensitivity, so we expose the angle knob as degrees and use a sensible default pixel-per-
        // degree constant that matches Rivals' default sensitivity on a 1920-wide client. The user retunes "flick"
        // until the front-stab lands reliably on their rig.
        const double PxPerDeg = 11.5;
        int dx = (int)Math.Round(deg * PxPerDeg);
        var t = new Thread(() =>
        {
            try
            {
                TriggerInput.Move(+dx, 0);
                Thread.Sleep(pauseMs);
                TriggerInput.Move(-dx, 0);
                Thread.Sleep(Math.Max(pauseMs, 8));
                TriggerInput.Click();
                diag?.Invoke($"EasyKnife fired: {deg:0}° px={dx} pause={pauseMs}ms");
            }
            catch (Win32Exception e) { diag?.Invoke("EasyKnife input blocked: " + e.Message); }
            catch (Exception e) { diag?.Invoke("EasyKnife failed: " + e.Message); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }) { IsBackground = true, Name = "EasyKnife" };
        t.Start();
        return true;
    }
}
