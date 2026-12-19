// External Roblox-Fish feature module. Pure external architecture: SendInput for every macro click, direct
// ProcessMemory writes for teleport, zero injection, zero DLL. Offset-dependent features (insta, lockbar, bar-size)
// are gated behind fish-offsets.json; when the file is absent or an offset is 0, the feature logs a one-line recipe
// and stays dark. Teleport waypoints load from fish-waypoints.json next to the exe; without that file the TP target
// dropdown reads "(none)" and the TP key is inert. Nothing in this module depends on a particular fishing title's
// class names - names are opaque, the module only reads what the user hands it.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Windows.Threading;

namespace Latte.Modules;

public sealed class FishModule : IExternalModule
{
    public string Name => "Fish";

    // --- Settings shim read on every Tick
    ModuleContext? context;
    ControlSettings? settings;
    DispatcherTimer? timer;
    readonly KeyActivation autoKey = new(), legitKey = new(), tpKey = new();
    readonly Random rng = new();

    // --- Macro state machine. One phase at a time; the next phase arms a deadline and the Tick checks the clock.
    enum Phase { Idle, Casting, WaitingForBite, HookingDown, HookingUp, Reeling }
    Phase phase = Phase.Idle;
    DateTime phaseDeadline = DateTime.MinValue;
    bool mouseDown;           // physical "we hold the left button" flag so Dispose always releases it
    bool macroActive;         // combined "either auto or legit is armed and should drive the loop"
    bool legitMode;           // the current cycle's mode - affects timing jitter

    // --- Offsets. Loaded from fish-offsets.json on init and after every settings change. 0 = unset -> feature gated.
    sealed record FishOffsets(
        ulong MinigameState = 0,     // path head for the mini-game instance; reads Roblox Pointer -> MinigameOffset
        ulong MinigameOffset = 0,    // byte offset inside the mini-game struct for the "timer" / "catch state" field
        ulong BarInstance = 0,       // path head for the bar widget
        ulong BarPositionOffset = 0, // offset to the bar's X position (float)
        ulong HookPositionOffset = 0,// offset to the hook's X position (float)
        ulong BarSizeOffset = 0);    // offset to the bar's width (float)
    FishOffsets offsets = new();
    readonly HashSet<string> gatedLogged = new();

    // --- Waypoints. Keys are user-facing names, values are world Vec3.
    readonly Dictionary<string, Vector3> waypoints = new(StringComparer.Ordinal);
    DateTime nextWaypointsCheck = DateTime.MinValue;

    static string OffsetsPath => Path.Combine(AppContext.BaseDirectory, "fish-offsets.json");
    static string WaypointsPath => Path.Combine(AppContext.BaseDirectory, "fish-waypoints.json");

    public void Initialize(ModuleContext ctx)
    {
        context = ctx;
        settings = ctx.InitialSettings;
        LoadOffsets(); LoadWaypoints();

        // Fast enough to catch keybind edges (25 ms is the shared menu-key cadence) yet cheap: one GetAsyncKeyState
        // per bound key plus the phase check. Everything heavy (ProcessMemory writes) is edge-triggered inside Tick.
        timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
        timer.Tick += Tick;
        timer.Start();
    }

    public void ApplySettings(SettingsChange change)
    {
        settings = change.Settings;
        // Refresh config files on any settings change so the user can drop a new fish-offsets.json next to the exe
        // and hit any feature toggle to pick it up - no restart.
        LoadOffsets(); LoadWaypoints();
    }

    public void Dispose()
    {
        timer?.Stop(); if (timer != null) timer.Tick -= Tick;
        if (mouseDown) { SendMouseUp(); mouseDown = false; }
        context = null;
    }

    // ============================================================ tick
    void Tick(object? sender, EventArgs e)
    {
        if (settings == null || context?.Lifetime.IsCancellationRequested == true) return;
        if (!settings.Toggle("fish.enabled")) { StopMacro(); return; }

        // ---- keybind edges
        bool autoKeyDown = KeyDown(settings.Text("fish.auto.key"));
        bool autoKeyEdge = KeyEdge(settings.Text("fish.auto.key"), autoKey);
        bool autoArmed = settings.Toggle("fish.auto.enabled") &&
            autoKey.Update(settings.Text("fish.auto.key.mode"), autoKeyDown, autoKeyEdge);

        bool legitKeyDown = KeyDown(settings.Text("fish.legit.key"));
        bool legitKeyEdge = KeyEdge(settings.Text("fish.legit.key"), legitKey);
        bool legitArmed = settings.Toggle("fish.legit.enabled") &&
            legitKey.Update(settings.Text("fish.legit.key.mode"), legitKeyDown, legitKeyEdge);

        // Legit takes precedence if both are armed (more human-like).
        bool wantMacro = legitArmed || autoArmed;
        bool wantLegit = legitArmed;

        if (wantMacro && !macroActive) { StartMacro(wantLegit); context?.Log(wantLegit ? "Legit catch armed" : "Auto catch armed"); }
        else if (!wantMacro && macroActive) { StopMacro(); context?.Log("Catch loop stopped"); }
        else if (wantMacro && wantLegit != legitMode) { legitMode = wantLegit; context?.Log(wantLegit ? "Switched to legit" : "Switched to auto"); }

        if (macroActive) AdvancePhase();

        // ---- teleport: keybind-driven, one-shot per press
        bool tpKeyDown = KeyDown(settings.Text("fish.tp.key"));
        bool tpKeyEdge = KeyEdge(settings.Text("fish.tp.key"), tpKey);
        bool tpArmed = settings.Toggle("fish.tp.enabled") &&
            tpKey.Update(settings.Text("fish.tp.key.mode"), tpKeyDown, tpKeyEdge);
        // Hold-mode or Always-mode = TP every tick (so holding the key slides you through the destination); Toggle
        // = one teleport on the edge only. latched flips on the edge.
        if (tpArmed)
        {
            string mode = settings.Text("fish.tp.key.mode");
            if (mode == "Toggle") { if (tpKey.Latched) { TeleportToTarget(); tpKey.Reset(); } }
            else TeleportToTarget();
        }

        // ---- memory-write features
        if (settings.Toggle("fish.insta.enabled")) ApplyInsta();
        if (settings.Toggle("fish.lockbar.enabled")) ApplyLockBar();
        if (settings.Toggle("fish.barsize.enabled")) ApplyBarSize(settings.Number("fish.barsize.mult"));
    }

    // ============================================================ macro state machine
    void StartMacro(bool legit) { macroActive = true; legitMode = legit; phase = Phase.Idle; phaseDeadline = DateTime.UtcNow; }
    void StopMacro()
    {
        if (!macroActive) return;
        macroActive = false; phase = Phase.Idle;
        if (mouseDown) { SendMouseUp(); mouseDown = false; }
    }

    void AdvancePhase()
    {
        var now = DateTime.UtcNow;
        if (now < phaseDeadline) return;

        switch (phase)
        {
            case Phase.Idle:
                // Begin a new cast. Press and hold mouse1 for cast_hold_ms.
                SendMouseDown(); mouseDown = true;
                phase = Phase.Casting;
                phaseDeadline = now.AddMilliseconds(Jitter(settings!.Number("fish.auto.cast_hold_ms")));
                break;

            case Phase.Casting:
                // Release the cast, then wait bite_wait_ms for the fish to bite.
                if (mouseDown) { SendMouseUp(); mouseDown = false; }
                phase = Phase.WaitingForBite;
                phaseDeadline = now.AddMilliseconds(Jitter(settings!.Number("fish.auto.bite_wait_ms")));
                if (legitMode) NudgeCursor();
                break;

            case Phase.WaitingForBite:
                // Hook: a down + a 50 ms wait + an up, split across two phases so we never block the UI thread.
                SendMouseDown(); mouseDown = true;
                phase = Phase.HookingDown;
                phaseDeadline = now.AddMilliseconds(50);
                break;

            case Phase.HookingDown:
                if (mouseDown) { SendMouseUp(); mouseDown = false; }
                phase = Phase.Reeling;
                phaseDeadline = now.AddMilliseconds(Jitter(settings!.Number("fish.auto.reel_ms")));
                break;

            case Phase.HookingUp:   // unused, kept for enum order stability
            case Phase.Reeling:
                // Done; next tick starts a new cast.
                phase = Phase.Idle;
                phaseDeadline = now;
                break;
        }
    }

    double Jitter(double ms)
    {
        if (!legitMode) return ms;
        double pct = settings!.Number("fish.legit.jitter_pct") / 100.0;
        double j = (rng.NextDouble() * 2 - 1) * pct;
        return Math.Max(50, ms * (1 + j));
    }

    void NudgeCursor()
    {
        if (settings == null) return;
        int px = (int)settings.Number("fish.legit.cursor_px");
        if (px <= 0) return;
        int dx = rng.Next(-px, px + 1), dy = rng.Next(-px, px + 1);
        SendMouseMove(dx, dy);
    }

    // ============================================================ memory writes
    void ApplyInsta()
    {
        if (!TryGetMemory(out var mem)) return;
        if (offsets.MinigameState == 0 || offsets.MinigameOffset == 0) { GateLog("insta",
            "Insta catch needs fish-offsets.json with MinigameState + MinigameOffset. Recipe: in ReClass, " +
            "find the fishing mini-game instance under game.ReplicatedStorage (or the title's state container); " +
            "read its numeric 'timer' field offset; drop both as hex in fish-offsets.json."); return; }
        try { mem.Write<float>(offsets.MinigameState + offsets.MinigameOffset, 0f); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
    }

    void ApplyLockBar()
    {
        if (!TryGetMemory(out var mem)) return;
        if (offsets.BarInstance == 0 || offsets.BarPositionOffset == 0 || offsets.HookPositionOffset == 0)
        {
            GateLog("lockbar", "Lock bar needs BarInstance + BarPositionOffset + HookPositionOffset. Recipe: " +
                "find the mini-game's bar + hook UI frames in ReClass, copy their X-position field offsets."); return;
        }
        try
        {
            float hookX = mem.Read<float>(offsets.BarInstance + offsets.HookPositionOffset);
            mem.Write(offsets.BarInstance + offsets.BarPositionOffset, hookX);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
    }

    void ApplyBarSize(double mult)
    {
        if (!TryGetMemory(out var mem)) return;
        if (offsets.BarInstance == 0 || offsets.BarSizeOffset == 0) { GateLog("barsize",
            "Custom bar size needs BarInstance + BarSizeOffset. Recipe: inspect the bar UI frame's Size.X.Scale " +
            "or AbsoluteSize.X float in ReClass, drop its offset in fish-offsets.json."); return; }
        try
        {
            float current = mem.Read<float>(offsets.BarInstance + offsets.BarSizeOffset);
            if (!float.IsFinite(current) || current <= 0) return;
            mem.Write(offsets.BarInstance + offsets.BarSizeOffset, (float)(current * mult));
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
    }

    void TeleportToTarget()
    {
        if (!TryGetMemory(out var mem)) return;
        var frame = GameState.Frame;
        if (frame == null) return;
        string target = settings!.Text("fish.tp.target");
        if (!waypoints.TryGetValue(target, out var dest))
        {
            GateLog("tp.missing-" + target,
                "No waypoint named \"" + target + "\". Add one to fish-waypoints.json: " +
                "{\"Island: Main Dock\":[0.0,10.0,0.0]}. Positions are world Vec3 (X,Y,Z) in studs.");
            return;
        }
        try { mem.Write(frame.Local.Primitive + GameLayout.Position, new PrimitiveMotion { Position = dest, Velocity = Vector3.Zero }); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
    }

    // ============================================================ helpers
    static bool TryGetMemory(out ProcessMemory mem)
    {
        var m = GameState.Memory;
        if (m == null || !GameState.Attached) { mem = null!; return false; }
        mem = m; return true;
    }

    void GateLog(string tag, string line)
    {
        if (!gatedLogged.Add(tag)) return;
        context?.Log(line);
    }

    // ============================================================ offsets + waypoints loading
    void LoadOffsets()
    {
        try
        {
            if (!File.Exists(OffsetsPath)) { offsets = new(); return; }
            var json = File.ReadAllText(OffsetsPath);
            offsets = JsonSerializer.Deserialize<FishOffsets>(json) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        { context?.Log("fish-offsets.json unreadable: " + e.Message); offsets = new(); }
    }

    void LoadWaypoints()
    {
        try
        {
            if (!File.Exists(WaypointsPath)) { waypoints.Clear(); return; }
            var json = File.ReadAllText(WaypointsPath);
            var raw = JsonSerializer.Deserialize<Dictionary<string, float[]>>(json) ?? new();
            waypoints.Clear();
            foreach (var kv in raw)
                if (kv.Value?.Length == 3) waypoints[kv.Key] = new Vector3(kv.Value[0], kv.Value[1], kv.Value[2]);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        { context?.Log("fish-waypoints.json unreadable: " + e.Message); waypoints.Clear(); }
    }

    /// <summary>Named destinations for the TP dropdown, in insertion order.</summary>
    public IReadOnlyList<string> WaypointNames()
    {
        LoadWaypoints();
        return new List<string>(waypoints.Keys);
    }

    // ============================================================ input synthesis
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint Type; public INPUTUNION U; }
    [StructLayout(LayoutKind.Explicit)]
    struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT Mouse; }
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int Dx, Dy; public uint MouseData, Flags, Time; public IntPtr Extra; }

    const uint MOUSEEVENTF_MOVE = 0x0001, MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004;

    static void SendMouseDown() => SendMouseFlags(MOUSEEVENTF_LEFTDOWN, 0, 0);
    static void SendMouseUp() => SendMouseFlags(MOUSEEVENTF_LEFTUP, 0, 0);
    static void SendMouseMove(int dx, int dy) => SendMouseFlags(MOUSEEVENTF_MOVE, dx, dy);
    static void SendMouseFlags(uint flags, int dx, int dy)
    {
        var input = new INPUT { Type = 0, U = new INPUTUNION { Mouse = new MOUSEINPUT { Dx = dx, Dy = dy, Flags = flags } } };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    static int KeyCode(string binding)
    {
        if (binding.StartsWith("Mouse ", StringComparison.Ordinal) && int.TryParse(binding.AsSpan(6), out var mouse))
            return mouse switch { 1 => 1, 2 => 2, 3 => 4, 4 => 5, 5 => 6, _ => 0 };
        return Enum.TryParse<System.Windows.Input.Key>(binding, out var k) && Enum.IsDefined(k)
            ? System.Windows.Input.KeyInterop.VirtualKeyFromKey(k) : 0;
    }
    bool KeyDown(string binding) { int k = KeyCode(binding); return k != 0 && (GetAsyncKeyState(k) & 0x8000) != 0; }
    // Edge detection via a per-key latch; last state remembered per binding so a toggle-mode press flips once.
    readonly Dictionary<string, bool> heldLast = new();
    bool KeyEdge(string binding, KeyActivation _)
    {
        bool now = KeyDown(binding);
        bool prev = heldLast.TryGetValue(binding, out var p) && p;
        heldLast[binding] = now;
        return now && !prev;
    }
}
