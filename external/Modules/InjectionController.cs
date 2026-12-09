using System;
using System.IO;
using System.Threading;

namespace Latte.Modules;

// Top-level orchestrator for the DLL-injection path. GameplayModule calls `Ensure(pid)` each tick while
// silent aim is enabled. Full sequence on first-detect of a fresh Roblox pid:
//
//   1. If `patterns.json` is missing or its Roblox build hash doesn't match the running one, run
//      `PatternTuner.Run(pid)` to extract fresh signatures. Write them to `patterns.json` and publish into
//      the shared memory section the DLL reads.
//   2. Start the IPC pipe server.
//   3. Manual-map `LatteCore.dll` into Roblox (relocations, imports, thread-hijack DllMain invocation).
//   4. Wait briefly for IPC handshake — DLL confirms it's alive + reports hook state.
//   5. Per subsequent tick, push current target/camera via `PushTarget()`.
//
// On ANY failure, falls back silently — v6 camera-lock silent aim remains the shipping behavior. The user
// always has a working silent aim; injection is an upgrade, not a dependency.
internal sealed class InjectionController : IDisposable
{
    readonly CoreBridge bridge = new();
    int lastInjectedPid;
    bool injectionAttempted;
    bool injectionLive;
    string? injectionError;
    long nextAttemptMs;
    long lastAttemptMs;
    IntPtr remoteBase;
    string? tuningError;
    bool tuned;
    // Session-wide circuit breaker. If a map attempt is followed within 5 seconds by Roblox dying, we
    // assume our attempt caused it (Hyperion kill, bad trampoline, resource corruption) and stop trying
    // for this Latte session. Operator closes Latte to try again after addressing the root cause.
    bool crashLockout;
    int crashLockoutPid;

    public string Status { get; private set; } = "Injection: not attempted";

    public bool BridgeConnected => bridge.Connected;
    public uint HookState => bridge.LastTelemetry.HookState;
    public ulong RaycastCount => bridge.LastTelemetry.RaycastCount;
    public ulong RedirectCount => bridge.LastTelemetry.RedirectCount;

    public void Dispose() => bridge.Dispose();

    // Rivals' root/hub place. Match maps teleport to their own PlaceIds and we have no reliable way to
    // enumerate every one of them (Roblox's /v1/universes/{id}/places is auth-gated). The check is now
    // soft: silent aim + magic bullet run anywhere, and `IsKnownRivalsPlace` is used only to tag the
    // Live Log line so the operator sees whether the current place has been validated.
    internal const ulong RivalsPlaceId = 17625359962UL;
    internal const ulong RivalsUniverseId = 6035872082UL;
    internal static readonly ulong[] KnownRivalsPlaces =
    {
        17625359962UL,  // Hub (discover page landing)
    };

    public bool IsKnownRivalsPlace(ulong placeId)
    {
        for (int i = 0; i < KnownRivalsPlaces.Length; i++) if (KnownRivalsPlaces[i] == placeId) return true;
        return false;
    }

    // Retained as an alias so older call sites compile; now always returns true (gate removed).
    public bool AllowedForPlace(ulong placeId) => true;

    public void Ensure(int robloxPid, ulong placeId)
    {
        if (!AllowedForPlace(placeId))
        {
            if (bridge.Connected || injectionLive) bridge.Dispose();
            injectionAttempted = false; injectionLive = false; lastInjectedPid = 0;
            Status = "Injection: disabled (silent aim + magic bullet are Rivals-only)";
            return;
        }

        // Crash-watchdog: if we attempted a map and Roblox died within 5s, assume our map caused it. Latch
        // off for this session on THIS pid, then persist the lockout even if a new pid shows up (Roblox
        // auto-restart after crash) since whatever killed the first pid will almost certainly kill the next.
        if (crashLockout && crashLockoutPid != 0)
        {
            Status = $"Injection: locked out this session — Roblox {crashLockoutPid} died within 5s of last map. Restart Latte to retry.";
            return;
        }
        if (lastAttemptMs > 0 && Environment.TickCount64 - lastAttemptMs < 5000)
        {
            try { System.Diagnostics.Process.GetProcessById(lastInjectedPid); }
            catch (ArgumentException)
            {
                crashLockout = true;
                crashLockoutPid = lastInjectedPid;
                Status = $"Injection: Roblox {lastInjectedPid} died within 5s of map attempt — session lockout engaged. Restart Latte to retry.";
                return;
            }
        }

        if (robloxPid <= 0) { Status = "Injection: no roblox process"; return; }

        if (lastInjectedPid != robloxPid)
        {
            lastInjectedPid = robloxPid;
            injectionAttempted = false;
            injectionLive = false;
            injectionError = null;
            tuningError = null;
            tuned = false;
            remoteBase = IntPtr.Zero;
            bridge.Dispose();
            Status = "Injection: new process detected, will attempt";
        }

        long now = Environment.TickCount64;

        if (injectionAttempted)
        {
            if (bridge.Connected)
            {
                Status = $"Injection: live @ 0x{(long)remoteBase:X} | hook={HookStateName(HookState)} rays={RaycastCount} redirect={RedirectCount}";
                injectionLive = true;
                return;
            }

            if (injectionError != null)
            {
                // Retry a failed attempt every 10s — process mitigations that rejected the first write can
                // clear (initial Hyperion scan window, transient security descriptor state). Hard cap so we
                // do not burn cycles forever on a truly blocked process.
                Status = "Injection: failed (" + injectionError + ") — retrying";
                if (now >= nextAttemptMs)
                {
                    injectionAttempted = false;
                    injectionError = null;
                }
                else return;
            }
            else if (injectionLive)
            {
                Status = "Injection: IPC dropped — DLL may have detached, will remap";
                if (now >= nextAttemptMs)
                {
                    injectionAttempted = false;
                    injectionLive = false;
                }
                else return;
            }
            else
            {
                // Mapped but IPC never handshook. After 10s, assume DllMain didn't run and remap.
                Status = $"Injection: mapped @ 0x{(long)remoteBase:X}, awaiting IPC handshake";
                if (now >= nextAttemptMs)
                {
                    injectionAttempted = false;
                    injectionError = "DllMain never opened IPC pipe within handshake window";
                }
                else return;
            }
        }

        if (now < nextAttemptMs) return;
        nextAttemptMs = now + 10000;

        try
        {
            string dllPath = Path.Combine(AppContext.BaseDirectory, "LatteCore.dll");
            string blobPath = Path.Combine(AppContext.BaseDirectory, "LatteCore.lbin");
            EnsureCoreOnDisk(dllPath);
            string patternsPath = Path.Combine(AppContext.BaseDirectory, "patterns.json");

            // Prefer the encrypted blob if present; fall through to raw DLL.
            string mapSource = File.Exists(blobPath) ? blobPath : dllPath;
            if (!File.Exists(mapSource))
            {
                injectionError = "LatteCore.dll missing — build core/ project first";
                injectionAttempted = true;
                return;
            }

            // Phase 9 trigger: run PatternTuner if needed. Publish results to shared memory so the DLL picks
            // them up during hook_install. If the tuner fails, DLL falls back to its seed sigs.
            EnsurePatternsPublished(robloxPid, patternsPath);

            bridge.Start();

            lastAttemptMs = Environment.TickCount64;
            var result = ManualMapper.Map(robloxPid, mapSource);
            if (!result.Success)
            {
                injectionError = result.Error ?? "unknown mapping error";
                injectionAttempted = true;
                return;
            }

            remoteBase = result.RemoteBase;
            injectionAttempted = true;

            for (int i = 0; i < 40; i++)
            {
                if (bridge.Connected) break;
                Thread.Sleep(50);
            }

            Status = bridge.Connected
                ? $"Injection: live @ 0x{(long)remoteBase:X} (IPC connected, tuned={tuned})"
                : $"Injection: mapped @ 0x{(long)remoteBase:X}, IPC not yet connected";
        }
        catch (Exception e)
        {
            injectionError = e.Message;
            injectionAttempted = true;
        }
    }

    void EnsurePatternsPublished(int robloxPid, string patternsPath)
    {
        try
        {
            PatternFeed? feed = PatternFeed.Load(patternsPath);

            // Determine whether we need a fresh tune.
            bool needTune = feed == null;
            if (feed != null)
            {
                // Validate build hash matches the running Roblox.
                try
                {
                    string? runningPath = GetRobloxImagePath(robloxPid);
                    if (!string.IsNullOrEmpty(runningPath))
                    {
                        string currentHash = PatternFeed.HashFile(runningPath);
                        if (!string.Equals(feed.RobloxBuildHash, currentHash, StringComparison.OrdinalIgnoreCase))
                            needTune = true;
                    }
                }
                catch { /* non-fatal; use whatever feed we have */ }
            }

            if (needTune)
            {
                var result = PatternTuner.Run(robloxPid);
                if (result.Success)
                {
                    PatternTuner.WriteToFeed(result, patternsPath);
                    feed = PatternFeed.Load(patternsPath);
                    tuned = true;
                }
                else
                {
                    tuningError = result.Error;
                }
            }

            if (feed != null) PatternBridge.Publish(feed);
        }
        catch (Exception e)
        {
            tuningError = e.Message;
        }
    }

    static void EnsureCoreOnDisk(string dllPath)
    {
        if (File.Exists(dllPath)) return;
        try
        {
            using var stream = typeof(InjectionController).Assembly.GetManifestResourceStream("LatteCore.dll");
            if (stream == null) return;
            using var file = File.Create(dllPath);
            stream.CopyTo(file);
        }
        catch { }
    }

    static string? GetRobloxImagePath(int pid)
    {
        try
        {
            var p = System.Diagnostics.Process.GetProcessById(pid);
            return p.MainModule?.FileName;
        }
        catch { return null; }
    }

    static string HookStateName(uint s) => s switch
    {
        0 => "uninit",
        1 => "scanning",
        2 => "hooked",
        3 => "failed",
        4 => "armed",
        _ => s.ToString(),
    };

    public void PushTarget(bool silentAim, bool magicBullet, System.Numerics.Vector3 targetWorld, System.Numerics.Vector3 cameraWorld)
    {
        if (bridge.Connected) bridge.Send(silentAim, magicBullet, targetWorld, cameraWorld);
    }
}
