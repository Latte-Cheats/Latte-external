using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Latte.Modules;

namespace Latte;

// Phase 2 wiring: the latte-gy GUI is visual-only by design. This file is where every mapped control in the shell
// drives the real Latte modules. The GUI script stays untouched; we hook its own controls by their x:Name through
// FindName, push the new value into shimValues, then fire SettingsChanged -> ModuleHost -> GameplayModule.
public partial class MenuWindow
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);

    // Map a Latte key name (e.g. "Mouse 2", "F", "Right") to a virtual-key code for GetAsyncKeyState. Only a few
    // keys are allowed as the Easy-Knife bind so a full virtual-key table is overkill.
    int EasyKnifeKeyVk()
    {
        var k = shimValues.TryGetValue("easyknife.key", out var v) ? v : "Mouse 2";
        return k switch
        {
            "Mouse 1" => 0x01,
            "Mouse 2" => 0x02,
            "Mouse 3" => 0x04,
            "Mouse 4" => 0x05,
            "Mouse 5" => 0x06,
            _ when k.Length == 1 && char.IsLetter(k[0]) => char.ToUpper(k[0]),
            _ => 0x02,   // Default: Mouse 2
        };
    }

    ModuleHost? moduleHost;
    DispatcherTimer? statusTimer;
    bool wired;
    static readonly string[] rivalsOnlyBanner = new[] { "Rivals" };

    // Cross-page sync registries. Multiple controls can map into one shim key - e.g. Dashboard CharNoclipKey and
    // PageCharacter PcNoclipKey both point at "move.noclip.key". When the user rebinds via one, the other needs to
    // follow. The mode radios work the same way: Dashboard CharNoclipAlways/Hold/Toggle and PageCharacter PcNoclipAlways/
    // Hold/Toggle both drive "move.noclip.key.mode". A re-entry flag avoids infinite loops when we programmatically
    // check a RadioButton.
    readonly Dictionary<string, List<Button>> keyButtons = new();
    readonly Dictionary<string, List<(RadioButton rb, string value)>> modeRadios = new();
    // Toggles / sliders / combo boxes get their own registries so ApplyConfigShim can push a loaded shim value
    // back onto them without re-firing the Change event (syncingShim guards). The first element in the switch tuple
    // is the switch itself; each key may map to several (Dashboard mirror + page mirror).
    readonly Dictionary<string, List<ToggleButton>> hookedToggles = new();
    readonly Dictionary<string, List<(Slider sl, double min, double max, double scale)>> hookedSliders = new();
    readonly Dictionary<string, List<ComboBox>> hookedCombos = new();
    bool syncingMode;
    bool syncingShim;

    // Early-attach: create the ModuleHost BEFORE anything else - the old MenuWindow did this in its ctor, which is
    // why "it worked last time". The daemon-driven attach race runs on GameplayModule's worker thread; if we wait
    // for Loaded priority to construct the host, every tick of the race before that is lost and SetViewport calls
    // from OverlayHost get routed into a null host. Called from OnSourceInitialized synchronously so moduleHost is
    // non-null as soon as the HWND exists.
    // Hard diag file so I can see whether EarlyAttach ran and what went wrong, independent of the GUI's Live Log
    // panel (which isn't in the visual tree until Loaded and would NRE from an OnSourceInitialized log call).
    static readonly string DiagFile = System.IO.Path.Combine(AppContext.BaseDirectory, "data", "attach.log");
    static void Diag(string line)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(DiagFile)!);
            System.IO.File.AppendAllText(DiagFile, DateTime.UtcNow.ToString("HH:mm:ss.fff") + " " + line + Environment.NewLine);
        }
        catch { }
    }

    void EarlyAttach()
    {
        // Wire GameMemory's diag channel so it can log character-tree dumps into the same attach.log we use.
        GameState.DiagLog ??= Diag;
        if (moduleHost != null) { Diag("EarlyAttach skipped: moduleHost already exists"); return; }
        Diag("EarlyAttach entering");
        foreach (var kv in ControlCatalog.Normalize(new Dictionary<string, string>()))
            shimValues[kv.Key] = kv.Value;
        shimValues["aim.team"] = "True"; shimValues["aim.visible"] = "True"; shimValues["aim.health"] = "True";
        shimValues["trigger.team"] = "True"; shimValues["trigger.visible"] = "True"; shimValues["trigger.health"] = "True";
        // ESP gate: EspDrawing.Draw returns early when esp.players is False (the catalog default), which hid every
        // player box, name and health bar even with EspMaster on. The new GUI's "Players" checkbox is now x:Name'd
        // and hooked, but this seed makes the gate open from the very first tick so the Dashboard's EspMaster works
        // on its own if the user never visits the ESP page.
        shimValues["esp.players"] = "True";
        // Character (move.*): master gate + reasonable key modes so Dashboard toggles come up armed. The individual
        // features still require their own toggle before anything writes to Humanoid.
        shimValues["move.enabled"] = "True";
        shimValues["move.fly.mode"] = "Toggle";
        shimValues["move.noclip.key.mode"] = "Always";
        shimValues["move.speed.key.mode"] = "Always";
        shimValues["misc.active"] = "Off";
        try
        {
            // Route the module's own log through Diag too, so GameplayModule's "Pinned client connected" / "Waiting
            // for Roblox" lines land in attach.log even before the GUI's LiveLog panel exists.
            //
            // LiveLog panel filter: the user complained the live log fills with
            //   "Live data ready · 11 remote avatars · actions ready"
            // every tick. That is per-frame internal status, not a user-facing event - it belongs in attach.log, not
            // in the GUI's log tape where the user tries to read warnings and actions. attach.log still keeps
            // everything; AddLog only skips lines that start with this prefix (or the "Scene incomplete" variant).
            Action<string> log = msg =>
            {
                Diag("MH: " + msg);
                bool noisy =
                    msg.StartsWith("Live data ready", StringComparison.Ordinal) ||
                    msg.StartsWith("Waiting for a supported live experience", StringComparison.Ordinal) ||
                    msg.StartsWith("Waiting for Roblox", StringComparison.Ordinal) ||
                    msg.StartsWith("Waiting for an initialized DataModel", StringComparison.Ordinal) ||
                    msg.StartsWith("Waiting for Players and Workspace services", StringComparison.Ordinal) ||
                    msg.StartsWith("Waiting for local player", StringComparison.Ordinal) ||
                    msg.StartsWith("Waiting for spawned character", StringComparison.Ordinal) ||
                    msg.StartsWith("Waiting for Humanoid and root part", StringComparison.Ordinal) ||
                    msg.StartsWith("Home/app context", StringComparison.Ordinal) ||
                    msg.StartsWith("Live place ", StringComparison.Ordinal) ||
                    msg.StartsWith("Scene incomplete", StringComparison.Ordinal) ||
                    msg.StartsWith("Scene ready", StringComparison.Ordinal) ||
                    msg.StartsWith("Scene scan pending", StringComparison.Ordinal);
                if (noisy) return;
                try { AddLog(msg); } catch { }
            };
            moduleHost = new ModuleHost(ModuleRegistration.Create(), CurrentSettings, "Latte", log);
            Diag("EarlyAttach OK: ModuleHost constructed");
        }
        catch (Exception e)
        {
            Diag("EarlyAttach FAILED: " + e.GetType().Name + ": " + e.Message);
            Diag(e.ToString());
        }
    }

    // Entry: called from the GUI's own ctor completion via Loaded. Hooks UI controls once the visual tree is up.
    void EnsureWired()
    {
        if (wired) return;
        wired = true;

        EarlyAttach();              // no-op if OnSourceInitialized already built the host

        PullInitialValues();        // reads the GUI's live control state over the seeded defaults
        LockGamesToRivals();

        // 3. Hook every mapped control's event to drive ControlSettings in real time.
        HookDashboard();
        HookAimbot();
        HookTrigger();
        HookEsp();
        HookCharacter();
        HookKeybinds();
        HookSettings();
        HookFish();
        HookOverlayLifecycle();

        // 4. Status pill ticker: already started in OnSourceInitialized so it fires before this runs. No-op here.

        // 5. Stream-proof: if the user already had it on from the GUI's saved settings, apply the affinity now.
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        if (shimValues.TryGetValue("ui.streamproof", out var v) && bool.TryParse(v, out var sp) && sp)
            ApplyStreamProof(true, hwnd);

        // 6. Clear the GUI's baked-in "Rivals" default so the card doesn't claim we're attached to Rivals until the
        //    runtime attach actually sees the Rivals place id. The pill ticker will light it up when that happens.
        ApplyGame(null);

        // 7. Real FPS counter for the watermark - CompositionTarget.Rendering ticks once per paint. The handler is
        //    cheap (an integer increment) so wiring it here is safe.
        System.Windows.Media.CompositionTarget.Rendering += (_, _) => OnCompositionFrame();
    }

    // ---- initial pull: read the GUI's current control state into shimValues before the module host starts.
    void PullInitialValues()
    {
        // Rivals-friendly defaults for the gates the GUI does not expose as separate controls. The user can still
        // override these from a config file, but with the GUI only exposing master toggles + sliders these let the
        // aim / trigger modules behave sensibly against other players on the Rivals preset.
        PushBool("aim.team",     (FindName("AbTeam")    as ToggleButton)?.IsChecked == true);
        PushBool("aim.visible",  (FindName("AbVisible") as ToggleButton)?.IsChecked == true);
        PushBool("aim.health",   (FindName("AbHealth")  as ToggleButton)?.IsChecked == true);
        PushBool("aim.sticky",   (FindName("AbSticky")  as ToggleButton)?.IsChecked == true);
        PushBool("trigger.team",    true);
        PushBool("trigger.visible", true);
        PushBool("trigger.health",  true);
        // Suppress the top-left Active Features list - the new GUI's own watermark + status pill cover that ground.
        shimValues["misc.active"] = "Off";

        PushBool("aim.enabled",   (FindName("ModAim")    as ToggleButton)?.IsChecked == true);
        PushBool("rage.enabled",  (FindName("ModRage") as ToggleButton)?.IsChecked == true);
        PushBool("rage.predict",  (FindName("RagePredict") as ToggleButton)?.IsChecked == true);
        PushBool("rage.wall",     (FindName("RageWall")    as ToggleButton)?.IsChecked == true);
        PushBool("rage.safe",     (FindName("RageSafe")    as ToggleButton)?.IsChecked == true);
        PushBool("rage.team",     (FindName("RageTeamCb")  as ToggleButton)?.IsChecked == true);
        PushBool("trigger.enabled", (FindName("ModTrigger") as ToggleButton)?.IsChecked == true);
        PushBool("esp.enabled",   (FindName("EspMaster") as ToggleButton)?.IsChecked == true);
        PushBool("esp.players",   (FindName("EspPlayers") as ToggleButton)?.IsChecked == true);
        // Character card on the Dashboard: master toggle + per-feature toggles + the two speed sliders.
        PushBool("move.enabled",       (FindName("ModChar") as ToggleButton)?.IsChecked == true);
        PushBool("move.flight",        (FindName("CharFlight") as ToggleButton)?.IsChecked == true);
        PushBool("move.noclip",        (FindName("CharNoclip") as ToggleButton)?.IsChecked == true);
        PushBool("move.infinitejump",  (FindName("CharInfJump") as ToggleButton)?.IsChecked == true);
        PushBool("move.speed.enabled", (FindName("CharSpeed") as ToggleButton)?.IsChecked == true);
        PushNum("move.flight.speed",   FindName("CharFlySpeed") as Slider, 1, 150);
        PushNum("move.speed",          FindName("CharWalkMult") as Slider, 1, 3);
        PushNum("aim.fov",        FindName("AaFov") as Slider, 10, 360);
        // Slider UI is 0..100 %. Internal smoothing uses 0..100 directly now (was 0..45 with a .45 scale) so the top
        // of the dial reaches the "basically no assist" region of the exponential rate law instead of stopping at the
        // most-useful damping point.
        PushNum("aim.smooth",     FindName("AaSmooth") as Slider, 0, 100);
        PushNum("trigger.delay",  FindName("TrDelay") as Slider, 0, 100);
        PushNum("trigger.burst",  FindName("TrBurst") as Slider, 1, 10);
        PushNum("esp.range",      FindName("EspDist") as Slider, 50, 2000);
        PushBool("esp.box",       (FindName("EspBoxes")    as ToggleButton)?.IsChecked == true);
        PushBool("esp.names",     (FindName("EspNames")    as ToggleButton)?.IsChecked == true);
        PushBool("esp.health",    (FindName("EspHealth")   as ToggleButton)?.IsChecked == true);
        PushBool("esp.distance",  (FindName("EspDistance") as ToggleButton)?.IsChecked == true);
        PushBool("esp.skeleton",  (FindName("EspSkeleton") as ToggleButton)?.IsChecked == true);
        PushBool("esp.chams",     (FindName("EspChams")    as ToggleButton)?.IsChecked == true);
        PushBool("esp.tracers",   (FindName("EspTracers")  as ToggleButton)?.IsChecked == true);
        PushBool("esp.head",      (FindName("EspHeadDot")  as ToggleButton)?.IsChecked == true);
        PushBool("esp.look",      (FindName("EspLook")     as ToggleButton)?.IsChecked == true);
        PushBool("esp.outline",   (FindName("EspOutline")  as ToggleButton)?.IsChecked == true);
        PushBool("esp.team.on",   (FindName("EspTeamOn")   as ToggleButton)?.IsChecked == true);
        PushBool("esp.verified",  (FindName("EspVerified") as ToggleButton)?.IsChecked == true);
        PushBool("esp.spectator", (FindName("EspSpectator")as ToggleButton)?.IsChecked == true);
        PushNum ("aim.random",    FindName("AbRand")   as Slider, 0, 100);
        PushNum ("aim.reaction",  FindName("AbReact")  as Slider, 0, 400);
        PushNum ("aim.jitter",    FindName("AbJit")    as Slider, 0, 10);
        PushBool("easyknife.enabled", (FindName("EkEnable")   as ToggleButton)?.IsChecked == true);
        PushNum ("easyknife.flick",   FindName("EkFlick")  as Slider, 10, 180);
        PushNum ("easyknife.pause",   FindName("EkPause")  as Slider, 0, 100);
        PushBool("misc.active.card",  (FindName("MiActiveCard") as ToggleButton)?.IsChecked == true);
        PushChoice("misc.active.corner", FindName("MiActiveCorner") as ComboBox, new()
        {
            ["Top-Right"] = "Top-Right", ["Top-Left"] = "Top-Left",
            ["Bottom-Right"] = "Bottom-Right", ["Bottom-Left"] = "Bottom-Left",
        });
        PushChoice("esp.style",   FindName("EspBoxType") as ComboBox, new()
        {
            ["Corner"] = "Corner", ["Full"] = "Full", ["3D"] = "Filled",
        });
        PushBool("ui.streamproof", (FindName("StreamProof") as ToggleButton)?.IsChecked == true);
    }

    // ---- Dashboard: four module master switches + the five summary sliders.
    void HookDashboard()
    {
        HookToggle("ModAim",     "aim.enabled");
        HookToggle("ModRage",     "rage.enabled");
        HookToggle("RagePredict", "rage.predict");
        HookToggle("RageWall",    "rage.wall");
        HookToggle("RageSafe",    "rage.safe");
        HookToggle("RageTeamCb",  "rage.team");
        HookChoice("RageOrder",  "rage.order");
        HookChoice("RageBone",   "rage.bone");
        HookChoice("RageMethod", "rage.method");
        HookToggle("ModTrigger", "trigger.enabled");
        HookToggle("EspMaster",  "esp.enabled");
        HookSlider("AaFov",    "aim.fov",       10, 360);
        HookSlider("AaSmooth", "aim.smooth",     0, 100);
        HookSlider("TrDelay",  "trigger.delay",  0, 100);
        HookSlider("TrBurst",  "trigger.burst",  1,  10);
        HookSlider("EspDist",  "esp.range",     50, 2000);
    }

    // ---- Aimbot page: already hit by AaFov/AaSmooth on the Dashboard; no extra controls on the Aimbot page map
    // one-to-one into ControlSettings keys yet. The GUI's AbSmooth/AbReact/AbJit/AbRand/AbDist/AbThick live purely
    // as cosmetic knobs until matching module hooks exist.
    void HookAimbot()
    {
        HookSlider("AbRand",   "aim.random",   0, 100);
        HookSlider("AbReact",  "aim.reaction", 0, 400);
        HookSlider("AbJit",    "aim.jitter",   0, 10);
        // Aim CHECKS are the four tiles ("Team check / Sticky target / Visible check / Health check"). They were
        // unnamed in XAML so Wire.cs had nothing to hook - the user found that all four did nothing. Hooked now.
        HookToggle("AbTeam",    "aim.team");
        HookToggle("AbSticky",  "aim.sticky");
        HookToggle("AbVisible", "aim.visible");
        HookToggle("AbHealth",  "aim.health");
        if (FindName("AbCurve") is ComboBox curve)
            curve.SelectionChanged += (_, _) => PushChoice("aim.curve", curve, new()
            { ["Bezier"] = "Bezier", ["Ease-out"] = "Ease-out", ["Linear"] = "Linear" }, fire: true);
        // The curve preview redraws whenever any of its three inputs changes.
        void redraw(object? _, EventArgs __) => UpdateCurvePreview();
        if (FindName("AbRand")  is Slider rr) rr.ValueChanged += (_, _) => UpdateCurvePreview();
        if (FindName("AbReact") is Slider rx) rx.ValueChanged += (_, _) => UpdateCurvePreview();
        if (FindName("AbJit")   is Slider rj) rj.ValueChanged += (_, _) => UpdateCurvePreview();
        if (FindName("AbCurve") is ComboBox ac) ac.SelectionChanged += redraw;
        UpdateCurvePreview();
    }

    // ---- Trigger page: covered by TrDelay / TrBurst on the Dashboard; no extra toggles needed.
    void HookTrigger() { /* covered by HookDashboard */ }

    // ---- ESP page: the ten toggles, the box-type combo, the distance slider.
    void HookEsp()
    {
        HookToggle("MiActiveCard", "misc.active.card");
        if (FindName("MiActiveCorner") is ComboBox corner)
            corner.SelectionChanged += (_, _) => PushChoice("misc.active.corner", corner, new()
            {
                ["Top-Right"] = "Top-Right", ["Top-Left"] = "Top-Left",
                ["Bottom-Right"] = "Bottom-Right", ["Bottom-Left"] = "Bottom-Left",
            }, fire: true);
        HookToggle("EkEnable",    "easyknife.enabled");
        HookSlider("EkFlick",     "easyknife.flick", 10, 180);
        HookSlider("EkPause",     "easyknife.pause", 0, 100);
        HookToggle("EspPlayers",  "esp.players");
        HookToggle("EspBoxes",    "esp.box");
        HookToggle("EspNames",    "esp.names");
        HookToggle("EspHealth",   "esp.health");
        HookToggle("EspDistance", "esp.distance");
        HookToggle("EspSkeleton", "esp.skeleton");
        HookToggle("EspChams",    "esp.chams");
        HookToggle("EspTracers",  "esp.tracers");
        HookToggle("EspHeadDot",  "esp.head");
        HookToggle("EspLook",     "esp.look");
        HookToggle("EspOutline",  "esp.outline");
        HookToggle("EspTeamOn",   "esp.team.on");
        HookToggle("EspVerified", "esp.verified");
        HookToggle("EspSpectator","esp.spectator");
        if (FindName("EspBoxType") is ComboBox box)
            box.SelectionChanged += (_, _) => PushChoice("esp.style", box, new()
            {
                ["Corner"] = "Corner", ["Full"] = "Full", ["3D"] = "Filled",
            }, fire: true);
    }

    // ---- Character card (Dashboard) + PageCharacter: map every control into its move.* catalog key. The Dashboard
    // card has the master ModChar toggle plus Flight/Noclip/InfJump/Speed on-switches and the two main speed sliders,
    // all mirrored on PageCharacter with per-feature keybinds and mode (Always/Hold/Toggle) segments.
    void HookCharacter()
    {
        // Dashboard card
        HookToggle("ModChar",      "move.enabled");
        HookToggle("CharFlight",   "move.flight");
        HookToggle("CharNoclip",   "move.noclip");
        HookToggle("CharInfJump",  "move.infinitejump");
        HookToggle("CharSpeed",    "move.speed.enabled");
        HookSlider("CharFlySpeed", "move.flight.speed", 1, 150);
        HookSlider("CharWalkMult", "move.speed",        1, 3);
        // Dashboard keybind buttons (share the same capture pipeline as Aim/Trigger)
        HookKeyButton("CharFlyKey",    "move.fly");
        HookKeyButton("CharNoclipKey", "move.noclip.key");
        HookKeyButton("CharSpeedKey",  "move.speed.key");
        // PageCharacter deep controls (mirror into the same keys so the two pages stay in sync)
        HookToggle("PcFlight",  "move.flight");
        HookToggle("PcNoclip",  "move.noclip");
        HookToggle("PcSpeed",   "move.speed.enabled");
        HookToggle("PcInfJump", "move.infinitejump");
        HookToggle("PcTeleport","move.teleport");
        HookSlider("PcFlySpeed",  "move.flight.speed", 1, 150);
        HookSlider("PcSpeedMult", "move.speed",        1, 3);
        HookKeyButton("PcFlyKey",    "move.fly");
        HookKeyButton("PcNoclipKey", "move.noclip.key");
        HookKeyButton("PcSpeedKey",  "move.speed.key");
        HookKeyButton("PcJumpKey",   "move.jump");
        HookKeyButton("PcTpKey",     "move.tp");
        // Mode segments. Each RadioButton flips the matching *.key.mode catalog key. Dashboard and PageCharacter both
        // bind into the same shim key via BindModeRadio, so clicking Toggle on one page flips Toggle on the other.
        HookModeSegment3("CharFlyAlways",    "CharFlyHold",    "CharFlyToggle",    "move.fly.mode");
        HookModeSegment3("CharNoclipAlways", "CharNoclipHold", "CharNoclipToggle", "move.noclip.key.mode");
        HookModeSegment3("CharSpeedAlways",  "CharSpeedHold",  "CharSpeedToggle",  "move.speed.key.mode");
        HookModeSegment3("PcFlyAlways",    "PcFlyHold",      "PcFlyToggle",    "move.fly.mode");
        HookModeSegment3("PcNoclipAlways", "PcNoclipHold",   "PcNoclipToggle", "move.noclip.key.mode");
        HookModeSegment3("PcSpeedAlways",  "PcSpeedHold",    "PcSpeedToggle",  "move.speed.key.mode");
    }

    // ---- Fish page: master toggle + macro (auto/legit) toggles & modes & keybinds, mini-game toggles (insta,
    // lockbar, barsize), the three timing sliders + legit jitter, and the teleport dropdown + key + "Go now" button.
    // Every control pushes into shim keys the FishModule reads each tick. The TP dropdown reloads from
    // fish-waypoints.json so dropping new destinations in and switching tabs picks them up without a restart.
    void HookFish()
    {
        HookToggle("FishEnabled",       "fish.enabled");
        HookToggle("FishAuto",          "fish.auto.enabled");
        HookToggle("FishLegit",         "fish.legit.enabled");
        HookToggle("FishInsta",         "fish.insta.enabled");
        HookToggle("FishLockBar",       "fish.lockbar.enabled");
        HookToggle("FishBarSizeEnabled","fish.barsize.enabled");
        HookToggle("FishTpEnabled",     "fish.tp.enabled");
        HookSlider("FishCastHold", "fish.auto.cast_hold_ms",   200,  5000);
        HookSlider("FishBiteWait", "fish.auto.bite_wait_ms",  1000, 30000);
        HookSlider("FishReel",     "fish.auto.reel_ms",       2000, 60000);
        HookSlider("FishJitter",   "fish.legit.jitter_pct",      0,    60);
        HookSlider("FishBarSize",  "fish.barsize.mult",        0.5,     8);
        HookKeyButton("FishAutoKeyBtn",  "fish.auto.key");
        HookKeyButton("FishLegitKeyBtn", "fish.legit.key");
        HookKeyButton("FishTpKeyBtn",    "fish.tp.key");
        HookModeSegment3("FishAutoAlways",  "FishAutoHold",  "FishAutoToggle",  "fish.auto.key.mode");
        HookModeSegment3("FishLegitAlways", "FishLegitHold", "FishLegitToggle", "fish.legit.key.mode");
        HookModeSegment3("FishTpAlways",    "FishTpHold",    "FishTpToggle",    "fish.tp.key.mode");

        // Teleport dropdown: populate from fish-waypoints.json on load, when the page is shown, and after any
        // settings change. Writes fish.tp.target shim key on selection. If the JSON is missing or empty, insert a
        // disabled "(none)" placeholder so the user sees why the dropdown is empty.
        if (FindName("FishTpTarget") is ComboBox cb)
        {
            RefillFishTpTarget(cb);
            // Nav changes can leave this control stale - refill when the Fish nav gets focus.
            cb.DropDownOpened += (_, _) => RefillFishTpTarget(cb);
            cb.SelectionChanged += (_, _) =>
            {
                if (syncingShim) return;
                if (cb.SelectedItem is string s && s != "(none)")
                {
                    shimValues["fish.tp.target"] = s;
                    Fire("fish.tp.target");
                }
            };
        }
    }

    // Reload fish-waypoints.json and rebuild the TP dropdown. Preserves the current selection if it still exists.
    internal void RefillFishTpTarget(ComboBox cb)
    {
        string? previous = cb.SelectedItem as string;
        cb.Items.Clear();
        var names = LoadFishWaypointNames();
        if (names.Count == 0) { cb.Items.Add("(none)"); cb.SelectedIndex = 0; return; }
        foreach (var n in names) cb.Items.Add(n);
        cb.SelectedItem = previous != null && names.Contains(previous) ? previous : names[0];
    }

    internal static List<string> LoadFishWaypointNames()
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "fish-waypoints.json");
        var result = new List<string>();
        if (!System.IO.File.Exists(path)) return result;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var prop in doc.RootElement.EnumerateObject()) result.Add(prop.Name);
        }
        catch (Exception e) when (e is System.IO.IOException or System.Text.Json.JsonException) { }
        return result;
    }

    // "Go now" one-shot teleport: pulse the TP key-mode through Always for a single Fire so FishModule teleports
    // on its next tick (25 ms), then restore the user's original mode. Stays compatible with the module's gate
    // (fish.tp.enabled + a valid waypoint still required).
    internal void FishTpNow_Click(object sender, RoutedEventArgs e)
    {
        if (!shimValues.TryGetValue("fish.tp.enabled", out var en) || !bool.TryParse(en, out var ok) || !ok)
        {
            AddLog("Teleport: enable the TP toggle first");
            return;
        }
        string previous = shimValues.TryGetValue("fish.tp.key.mode", out var m) ? m : "Hold";
        shimValues["fish.tp.key.mode"] = "Always";
        Fire("fish.tp.key.mode");
        // Give the module one tick to write, then revert so the key goes back to its user-chosen mode.
        var revert = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        revert.Tick += (_, _) =>
        {
            revert.Stop();
            shimValues["fish.tp.key.mode"] = previous;
            Fire("fish.tp.key.mode");
        };
        revert.Start();
    }

    // Register a RadioButton as part of a mode-group for one shim key. The RadioButton's own GroupName still owns
    // visual exclusivity within one page; this registry adds CROSS-page sync - when one is checked by the user,
    // we flip every other radio registered for the same shim key to its matching value.
    void BindModeRadio(string name, string key, string value)
    {
        if (FindName(name) is not RadioButton rb) return;
        if (!modeRadios.TryGetValue(key, out var list)) modeRadios[key] = list = new();
        list.Add((rb, value));
        // Reflect the current shim value onto this RadioButton right now so both pages come up pointing at the same
        // mode (otherwise Dashboard could show "Always" checked while PageCharacter shows "Toggle" checked just from
        // their XAML defaults).
        if (shimValues.TryGetValue(key, out var seeded) && string.Equals(seeded, value, StringComparison.OrdinalIgnoreCase))
            rb.IsChecked = true;
        rb.Checked += (_, _) =>
        {
            if (syncingMode) return;
            syncingMode = true;
            try
            {
                shimValues[key] = value;
                // Cross-page sync: check the matching radio on every other page registered for this key.
                foreach (var entry in modeRadios[key])
                    if (!ReferenceEquals(entry.rb, rb))
                        entry.rb.IsChecked = string.Equals(entry.value, value, StringComparison.OrdinalIgnoreCase);
            }
            finally { syncingMode = false; }
            Fire(key);
        };
    }

    void HookModeSegment3(string alwaysName, string holdName, string toggleName, string key)
    {
        BindModeRadio(alwaysName, key, "Always");
        BindModeRadio(holdName,   key, "Hold");
        BindModeRadio(toggleName, key, "Toggle");
    }

    void HookModeSegment2(string holdName, string toggleName, string key)
    {
        BindModeRadio(holdName,   key, "Hold");
        BindModeRadio(toggleName, key, "Toggle");
    }

    // ---- Keybind buttons: Aim / Trigger / Character. Click the button to enter capture; the next key or mouse
    // button becomes the bind. Mode radios flip aim.key.mode Hold / Toggle in ControlSettings. Each push also fires
    // Fire(key) so ModuleHost picks it up live.
    Button? captureButton;
    string? captureKey;
    void HookKeybinds()
    {
        HookKeyButton("AaKeyBtn", "aim.key");
        HookKeyButton("TrKeyBtn", "trigger.key");
        HookKeyButton("RageKeyBtn", "rage.key");
        // Aim key mode now goes through the shared mode-radio registry so RefreshHookedUiFromShim can push a loaded
        // profile's "aim.key.mode" value back onto the correct segment.
        HookModeSegment3("AaModeAlways", "AaModeHold", "AaModeToggle", "aim.key.mode");
        HookModeSegment3("RageAlways", "RageHold", "RageToggle", "rage.key.mode");
    }

    void HookKeyButton(string name, string key)
    {
        if (FindName(name) is not Button btn) return;
        if (!keyButtons.TryGetValue(key, out var list)) keyButtons[key] = list = new();
        list.Add(btn);
        // Reflect the seeded / loaded shim value onto the button text right away so both pages start in sync with
        // whatever the catalog defaults handed us. HookCharacter runs after EarlyAttach seeded the move.* defaults,
        // so by now shimValues already has move.fly="F", move.noclip.key="N", etc.
        if (shimValues.TryGetValue(key, out var seeded) && !string.IsNullOrEmpty(seeded)) btn.Content = seeded;
        btn.Click += (_, _) =>
        {
            captureButton = btn;
            captureKey = key;
            btn.Content = "Press a key…";
            Focus();  // make sure KeyDown fires
        };
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (captureButton == null || captureKey == null) return;
        if (e.Key == System.Windows.Input.Key.Escape) { EndCapture(label: null); return; }
        string label = e.Key.ToString();
        EndCapture(label);
        e.Handled = true;
    }

    protected override void OnPreviewMouseDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (captureButton == null || captureKey == null) return;
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left && e.OriginalSource == captureButton) return;
        string label = e.ChangedButton switch
        {
            System.Windows.Input.MouseButton.Left => "Mouse 1",
            System.Windows.Input.MouseButton.Right => "Mouse 2",
            System.Windows.Input.MouseButton.Middle => "Mouse 3",
            System.Windows.Input.MouseButton.XButton1 => "Mouse 4",
            System.Windows.Input.MouseButton.XButton2 => "Mouse 5",
            _ => "Mouse"
        };
        EndCapture(label);
        e.Handled = true;
    }

    void EndCapture(string? label)
    {
        if (captureButton == null || captureKey == null) return;
        if (label != null)
        {
            shimValues[captureKey] = label;
            // Mirror the new label onto EVERY button bound to this key - that's how Dashboard and PageCharacter stay
            // in sync when the user rebinds from one side.
            if (keyButtons.TryGetValue(captureKey, out var list))
                foreach (var b in list) b.Content = label;
            Fire(captureKey);
            AddLog($"Keybind set: {captureKey} = {label}");
        }
        else captureButton.Content = shimValues.TryGetValue(captureKey, out var old) && !string.IsNullOrEmpty(old) ? old : "None";
        captureButton = null;
        captureKey = null;
    }

    // ---- Settings page: stream-proof wires to SetWindowDisplayAffinity on BOTH the main menu and the watermark.
    void HookSettings()
    {
        if (FindName("StreamProof") is not ToggleButton sp) return;
        sp.Checked   += (_, _) => { PushBool("ui.streamproof", true);  ApplyStreamProofToAll(true);  Fire("ui.streamproof"); };
        sp.Unchecked += (_, _) => { PushBool("ui.streamproof", false); ApplyStreamProofToAll(false); Fire("ui.streamproof"); };
    }

    void ApplyStreamProofToAll(bool enabled)
    {
        ApplyStreamProof(enabled, Handle);
        if (_wmWindow != null)
        {
            var h = new WindowInteropHelper(_wmWindow).EnsureHandle();
            ApplyStreamProof(enabled, h);
        }
        // Active card ships with the same Stream-proof policy as the menu + watermark. It queries the StreamProof
        // toggle via its own predicate on every ApplyStreamProof() call, so this is just a kick.
        _activeWindow?.ApplyStreamProof();
    }

    IntPtr Handle => new WindowInteropHelper(this).Handle;

    void ApplyStreamProof(bool enabled, IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        uint desired = enabled ? 0x11u : 0u;
        bool ok = SetWindowDisplayAffinity(hwnd, desired);
        if (!ok) { AddLog("Stream-proof could not be applied by Windows"); return; }
        if (GetWindowDisplayAffinity(hwnd, out var actual) && actual != desired)
            AddLog("Stream-proof affinity read-back mismatched");
    }

    // ---- Attached / Injected pill + Rivals detection. StatusText and StatusDot / StatusHalo are the GUI's own pill
    // elements. Rivals tweaks only light up when GameState.Frame's PlaceId matches Rivals, OR we were already in a
    // Rivals session and the user teleported (private server / FFA / other Rivals place variants). The Rivals session
    // flag clears when Frame has been null for RivalsReleaseSeconds in a row - that's "actually left", not a teleport.
    DateTime nextMismatchNotice = DateTime.MinValue;
    bool wasRivalsThisAttach;
    DateTime lastFrameSeen = DateTime.MinValue;
    const double RivalsReleaseSeconds = 15;

    void RefreshAttachedPill()
    {
        // Belt and braces: make sure the module host exists every tick. EarlyAttach is a no-op after the first
        // successful construction, so this is a free safety net for the "OnSourceInitialized didn't reach us" case.
        if (moduleHost == null) EarlyAttach();
        UpdatePerWeaponAim();
        // Easy knife macro: cheap check, driven by the same 120 ms status timer. Tick() returns silently if the
        // user has the feature off, the key isn't pressed, or OCR has no knife identified.
        try
        {
            if (CurrentSettings.Toggle("easyknife.enabled"))
            {
                int vk = EasyKnifeKeyVk();
                bool down = vk != 0 && (GetAsyncKeyState(vk) & 0x8000) != 0;
                EasyKnifeModule.Tick(CurrentSettings, down, Diag);
            }
        }
        catch (Exception ekex) { Diag("EasyKnife tick threw: " + ekex.Message); }
        // Active card: lists features currently on next to the watermark. Honest about verified/spectator - those
        // need a memory offset we don't have a verified value for on this build, so they show "unavailable (offset)"
        // when the user has them toggled on. Everything else reads live state from the shim.
        try
        {
            UpdateActiveCardWindow();
            var chips = new System.Collections.Generic.List<ActiveChip>();
            string KeyOr(string key) => shimValues.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v) ? v : "";
            if (ShimIs("aim.enabled"))       chips.Add(new ActiveChip("Aim",       KeyOr("aim.key")));
            if (ShimIs("trigger.enabled"))   chips.Add(new ActiveChip("Trigger",   KeyOr("trigger.key")));
            if (ShimIs("rage.enabled"))      chips.Add(new ActiveChip("Rage",      KeyOr("rage.key")));
            if (ShimIs("esp.enabled"))       chips.Add(new ActiveChip("ESP",       null));
            if (ShimIs("move.flight"))       chips.Add(new ActiveChip("Flight",    KeyOr("move.fly")));
            if (ShimIs("move.noclip"))       chips.Add(new ActiveChip("Noclip",    KeyOr("move.noclip.key")));
            if (ShimIs("move.speed.enabled"))chips.Add(new ActiveChip("Walk speed",KeyOr("move.speed.key")));
            if (ShimIs("move.teleport"))     chips.Add(new ActiveChip("Teleport",  KeyOr("move.tp")));
            if (ShimIs("move.infinitejump")) chips.Add(new ActiveChip("Inf jump",  null));
            if (ShimIs("easyknife.enabled")) chips.Add(new ActiveChip("Easy knife",KeyOr("easyknife.key")));
            if (ShimIs("ui.streamproof"))    chips.Add(new ActiveChip("Stream-proof", null));
            RefreshActiveCard(chips);
        }
        catch { /* UI thread guard; we never block the status tick on a card update */ }
        // Guard: ticker fires from OnSourceInitialized (before Loaded) so ApplyGame can't touch GUI elements that
        // aren't in the visual tree yet. Attached-state update to StatusText is still safe because the title bar
        // elements come up in InitializeComponent.
        if (!IsLoaded) {
            if (StatusText != null && GameState.Attached && StatusText.Text != "Attached") StatusText.Text = "Attached";
            return;
        }
        bool live = GameState.Frame != null;
        bool attached = GameState.Attached;
        bool mismatch = GameState.MismatchDetected;
        bool injected = live && (GameState.Live.Rage || GameState.Live.Aim || GameState.Live.Trigger || GameState.Live.Flight || GameState.Live.FreeCamera);

        // Rivals session tracking. The user launches Rivals through the Latte Client shortcut which pins Rivals
        // server-side, so "attached to Roblox at all" is a safe proxy for "in Rivals". The older PlaceId-matching
        // logic kept flipping off whenever the 0x1a0 PlaceId offset drifted on the live build - attach would be
        // live, the pill would say Attached, and the Rivals card would still disappear. Three sources flip the
        // in-Rivals flag now:
        //   1) frame.PlaceId == RivalsPlaceId - the authoritative signal when the offset is in sync.
        //   2) We have a live frame at all (frame != null) - we read SOMETHING from Roblox, user is in a place.
        //   3) GameState.Attached - we hold an open handle on Roblox. Latte Client only targets Rivals, so this
        //      is a safe default.
        // The 15s grace window on release still smooths teleports + map loads.
        ulong place = GameState.Frame?.PlaceId ?? 0;
        if (live || attached)
        {
            lastFrameSeen = DateTime.UtcNow;
            wasRivalsThisAttach = true;
        }
        else if (wasRivalsThisAttach && (DateTime.UtcNow - lastFrameSeen).TotalSeconds > RivalsReleaseSeconds)
        {
            wasRivalsThisAttach = false;
        }
        bool inRivals = wasRivalsThisAttach && (live || attached || (DateTime.UtcNow - lastFrameSeen).TotalSeconds <= RivalsReleaseSeconds);

        // Drive the GUI's own game card: show Rivals only when we're actually in Rivals (or teleported from it).
        if (inRivals && _game == null) ApplyGame(GamePreset.Find("Rivals"));
        else if (!inRivals && _game != null) ApplyGame(null);

        string label; string brushKey;
        // Soft-mismatch policy: whenever we have an open handle on Roblox, say Attached - even if the layout pack
        // is ahead of or behind the running Roblox. The user asked for Attached and we attach. Drift gets a one-shot
        // line in the Live Log (below) and nothing else; no more overlay yank.
        if (injected)              { label = "Injected";     brushKey = "Success"; }
        else if (live || attached) { label = "Attached";     brushKey = "Success"; }
        else                       { label = "Not attached"; brushKey = "Warning"; }

        if (StatusText != null && StatusText.Text != label) StatusText.Text = label;
        foreach (var dot in new Shape?[] { StatusDot, StatusHalo })
            dot?.SetResourceReference(Shape.FillProperty, brushKey);

        if (mismatch && DateTime.UtcNow > nextMismatchNotice)
        {
            nextMismatchNotice = DateTime.UtcNow.AddSeconds(30);
            AddLog($"Layout drift: expected {GameLayout.ClientVersion}/{GameLayout.ImageSize}, running {GameState.MismatchActualVersion}/{GameState.MismatchActualSize}. Attach is live; features may not line up until the layout pack catches up.");
            // User asked for a prompt to open the right build when the pill says Attached but the layout is drifted.
            // BuildMismatchNotice.ShowOnce guards against repeat pops per session and carries an 'Install & Use'
            // button that downloads the pinned Roblox build from setup.rbxcdn.com and launches it against Rivals.
            try
            {
                BuildMismatchNotice.ShowOnce(GameLayout.Build, GameLayout.ClientVersion, GameLayout.ImageSize,
                    GameState.MismatchActualVersion, GameState.MismatchActualSize);
            }
            catch (Exception e) { AddLog("Build-mismatch prompt failed: " + e.Message); }
        }
        // When attach succeeds, retreat the BuildLayer so the menu is visible underneath. The disk-check's own
        // overlay is the only remaining path that can show BuildLayer.
        if (live && BuildLayer != null && BuildLayer.Visibility == Visibility.Visible)
        {
            HideBuildMismatch();
            AfterBuildCheck();
        }
    }

    // When Latte actually attaches to Roblox and finds a layout mismatch at runtime (not just on disk), route into the
    // GUI's own BuildLayer overlay. ShowBuildMismatch takes a RobloxBuild record (private to the build-check partial)
    // which we build from GameState's observed values. If the overlay is already up, don't re-fire it.
    void ShowRuntimeMismatch()
    {
        if (BuildLayer != null && BuildLayer.Visibility == Visibility.Visible) return;
        RobloxBuild? have = GameState.MismatchActualVersion != null
            ? new RobloxBuild(GameState.MismatchActualVersion, "", (uint)Math.Max(0, GameState.MismatchActualSize), "")
            : null;
        try { ShowBuildMismatch(have); } catch (Exception e) { AddLog("Build-mismatch overlay failed: " + e.Message); }
    }

    // ---- Roblox-aware visibility for the watermark window. SetOverlayViewport is called every ~120ms by OverlayHost
    // with Visible=true when Roblox is running AND is the foreground window (menu is showing). When that signal goes
    // false (Roblox closed, minimized, or alt-tabbed away) we hide the watermark too, and stream-proof it the same
    // way as the main menu whenever ui.streamproof is on.
    internal void HandleRoblox(bool visible)
    {
        try
        {
            if (!visible)
            {
                // Zero opacity before Hide to kill any pending WM_PAINT on the layered topmost windows - without
                // this the last composed frame of the watermark + active card lingered on top of the app the user
                // alt-tabbed to for a frame or two, which is what they kept seeing.
                if (_wmWindow != null) { _wmWindow.Opacity = 0; _wmWindow.Hide(); }
                if (_activeWindow != null) { _activeWindow.Opacity = 0; _activeWindow.Hide(); }
                return;
            }
            bool sp = shimValues.TryGetValue("ui.streamproof", out var v) && bool.TryParse(v, out var b) && b;
            if (_wmWindow != null)
            {
                _wmWindow.Opacity = 1;
                _wmWindow.Show();
                ApplyStreamProof(sp, new WindowInteropHelper(_wmWindow).EnsureHandle());
            }
            if (_activeWindow != null)
            {
                _activeWindow.Opacity = 1;
                _activeWindow.Show();
                _activeWindow.ApplyStreamProof();
            }
        }
        catch { /* window state race during shutdown */ }
    }

    // ---- Games page: Rivals-only for this release. The other presets stay in GamePresets.All (so the data model
    // doesn't change) but the GamesList ItemsSource is rewritten right after InitGames runs.
    void LockGamesToRivals()
    {
        if (FindName("GamesList") is not ItemsControl list) return;
        var only = GamePreset.All.Where(g => g.Name == "Rivals").Select(g => new GameCard(g, true)).ToList();
        list.ItemsSource = only;
    }

    // ---- primitive push helpers.
    bool ShimIs(string key) => shimValues.TryGetValue(key, out var v) && v == "True";

    void PushBool(string key, bool value)
    {
        var s = value.ToString();
        if (shimValues.TryGetValue(key, out var prev) && prev == s) return;
        shimValues[key] = s;
    }
    void PushNum(string key, Slider? slider, double min, double max, double scale = 0)
    {
        if (slider == null) return;
        double v = scale > 0 ? slider.Value * scale : slider.Value;
        v = Math.Clamp(v, min, max);
        shimValues[key] = v.ToString(CultureInfo.InvariantCulture);
    }
    void PushChoice(string key, ComboBox? box, Dictionary<string, string> map, bool fire = false)
    {
        if (box == null) return;
        string? content = (box.SelectedItem as ComboBoxItem)?.Content as string;
        if (content != null && map.TryGetValue(content, out var mapped))
        {
            shimValues[key] = mapped;
            if (fire) Fire(key);
        }
    }
    // Minimal choice push - the ComboBoxItem's Content is also the catalog value. Used by Rage dropdowns whose
    // visible labels match the catalog choices verbatim (Closest / Lowest Health / Crosshair, etc.).
    void PushChoiceBox(ComboBox box, string key)
    {
        if ((box.SelectedItem as ComboBoxItem)?.Content is not string content) return;
        shimValues[key] = content;
        Fire(key);
    }
    void HookChoice(string name, string key)
    {
        if (FindName(name) is not ComboBox cb) return;
        if (!hookedCombos.TryGetValue(key, out var list)) hookedCombos[key] = list = new();
        list.Add(cb);
        cb.SelectionChanged += (_, _) => { if (syncingShim) return; PushChoiceBox(cb, key); };
    }

    // ---- hook helpers: Toggle / Slider that push into shimValues AND fire SettingsChanged.
    void HookToggle(string name, string key)
    {
        if (FindName(name) is not ToggleButton tb) return;
        if (!hookedToggles.TryGetValue(key, out var list)) hookedToggles[key] = list = new();
        list.Add(tb);
        tb.Checked   += (_, _) => { if (syncingShim) return; PushBool(key, true);  Fire(key); };
        tb.Unchecked += (_, _) => { if (syncingShim) return; PushBool(key, false); Fire(key); };
    }
    void HookSlider(string name, string key, double min, double max, double scale = 0)
    {
        if (FindName(name) is not Slider sl) return;
        if (!hookedSliders.TryGetValue(key, out var list)) hookedSliders[key] = list = new();
        list.Add((sl, min, max, scale));
        sl.ValueChanged += (_, _) => { if (syncingShim) return; PushNum(key, sl, min, max, scale); Fire(key); };
    }

    // Push the live shim dict back onto every hooked toggle / slider / key button / mode radio / combo box. Called
    // by ApplyConfigShim when the user loads a different profile. syncingShim guards against the Change handlers
    // above re-firing SettingsChanged for every control we touch here.
    internal void RefreshHookedUiFromShim()
    {
        syncingShim = true;
        try
        {
            foreach (var (key, list) in hookedToggles)
            {
                if (!shimValues.TryGetValue(key, out var v)) continue;
                bool on = string.Equals(v, "True", StringComparison.OrdinalIgnoreCase);
                foreach (var tb in list) tb.IsChecked = on;
            }
            foreach (var (key, list) in hookedSliders)
            {
                if (!shimValues.TryGetValue(key, out var v) || !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw)) continue;
                foreach (var (sl, min, max, scale) in list)
                {
                    double val = scale > 0 ? raw * scale : raw;
                    sl.Value = Math.Clamp(val, min, max);
                }
            }
            foreach (var (key, list) in keyButtons)
            {
                if (!shimValues.TryGetValue(key, out var label) || string.IsNullOrEmpty(label)) continue;
                foreach (var b in list) b.Content = label;
            }
            syncingMode = true;
            try
            {
                foreach (var (key, list) in modeRadios)
                {
                    if (!shimValues.TryGetValue(key, out var v)) continue;
                    foreach (var (rb, value) in list) rb.IsChecked = string.Equals(value, v, StringComparison.Ordinal);
                }
            }
            finally { syncingMode = false; }
            foreach (var (key, list) in hookedCombos)
            {
                if (!shimValues.TryGetValue(key, out var v)) continue;
                foreach (var cb in list)
                    foreach (var item in cb.Items)
                        if (item is ComboBoxItem cbi && cbi.Content is string s && s == v) { cb.SelectedItem = cbi; break; }
            }
        }
        finally { syncingShim = false; }
        // One SettingsChanged fire at the end carries the whole snapshot so modules apply the new state once.
        try { SettingsChanged?.Invoke(new SettingsChange(CurrentSettings, new List<string>(shimValues.Keys), "profile")); }
        catch { }
        try { moduleHost?.Apply(new SettingsChange(CurrentSettings, new List<string>(shimValues.Keys), "profile")); }
        catch (Exception e) { AddLog("Profile apply failed: " + e.Message); }
    }

    void Fire(string key)
    {
        SettingsChanged?.Invoke(new SettingsChange(CurrentSettings, new[] { key }, "ui"));
        try { moduleHost?.Apply(new SettingsChange(CurrentSettings, new[] { key }, "ui")); }
        catch (Exception e) { AddLog("Settings apply failed: " + e.Message); }
    }

    // ---- Per-weapon aim assist. Each status tick: read the local player's current tool name, map it to a known
    // RivalsWeapons entry (exact match first, then loose substring either way so "Sniper Rifle" hits "Sniper"), pull
    // CurSens.For(matched name) OR a ceiling of 100 when the weapon / its group is in CurSens.Off, and push into
    // shimValues["aim.smooth"]. Off weapons collapse MouseAim.Rate's exponential (exp(-5) * LockRate ~= 0.007) so
    // there is effectively no assist on them without touching the user's aim.enabled switch. Runs even without an
    // active config - CurSens falls back to _noConfigSens which already carries the default exclusions.
    string _lastAimWeapon = "";
    string _lastAimCanon = "";
    double _lastAimPushed = double.NaN;
    DateTime _lastAimHeartbeat = DateTime.MinValue;
    DateTime _lastOcrScan = DateTime.MinValue;
    string _lastOcrAnnounced = "";
    string _graceWeapon = "";
    DateTime _graceWhen = DateTime.MinValue;
    void UpdatePerWeaponAim()
    {
        try
        {
            // Heartbeat every 2 s - proves this function is actually being called from the 300 ms status timer.
            // If this line stops appearing in attach.log, the timer or RefreshAttachedPill is broken.
            if ((DateTime.UtcNow - _lastAimHeartbeat).TotalSeconds > 2)
            {
                _lastAimHeartbeat = DateTime.UtcNow;
                var f = GameState.Frame;
                Diag("AimTick: IsLoaded=" + IsLoaded + " frame=" + (f == null ? "null" : "set") + " local=" + (f?.Local == null ? "null" : "set") + " weapon=\"" + (f?.Local?.Weapon ?? "<nolocal>") + "\" sensAll=" + CurSens.All.ToString("0.#", CultureInfo.InvariantCulture) + " ocr=\"" + WeaponOcr.LastWeapon + "\"");
            }

            if (!IsLoaded) return;
            var local = GameState.Frame?.Local;
            if (local == null) return;
            string raw = (local.Weapon ?? "").Trim();

            // OCR fallback. When neither the character nor the HUD subtree gave us a weapon, scan the screen with
            // Windows OCR, matching recognised words against the Rivals weapon list. Scans run on a background task;
            // we read the cached result here and trigger a fresh scan at most every 2 s while "Unknown".
            bool needOcr = string.IsNullOrEmpty(raw) || string.Equals(raw, "Unknown", StringComparison.OrdinalIgnoreCase);
            // 250 ms cadence: fast enough that weapon swaps register in a quarter second. TryScan is reentry-guarded,
            // so if a previous scan is still running this call returns immediately - we never queue scans.
            if (needOcr && GameState.Attached && (DateTime.UtcNow - _lastOcrScan).TotalMilliseconds >= 250)
            {
                _lastOcrScan = DateTime.UtcNow;
                WeaponOcr.TryScan(Diag);
            }
            if (needOcr && !string.IsNullOrEmpty(WeaponOcr.LastWeapon)
                && (DateTime.UtcNow - WeaponOcr.LastWhen).TotalSeconds < 15)
            {
                raw = WeaponOcr.LastWeapon;
            }
            // Grace period: once a weapon is known, keep it for 5 s even if OCR temporarily misses. Without this the
            // sens would oscillate - OCR hits "Sniper" one tick (10 %), misses the next (back to baseline 50 %), hits
            // again (10 %) - and MouseAim's smoothing math sees the step change as a target velocity change, so aim
            // wiggles. We only replace the latched weapon when OCR reports a DIFFERENT valid weapon, or 5 s elapses.
            string graceName = _graceWeapon;
            if (!string.IsNullOrEmpty(raw) && !string.Equals(raw, "Unknown", StringComparison.OrdinalIgnoreCase))
            {
                _graceWeapon = raw;
                _graceWhen = DateTime.UtcNow;
            }
            else if (!string.IsNullOrEmpty(graceName) && (DateTime.UtcNow - _graceWhen).TotalSeconds < 5)
            {
                raw = graceName;
            }
            else
            {
                _graceWeapon = "";
            }
            // Announce OCR status transitions in the Live Log so the user can tell detection kicked in or failed.
            string announce = needOcr && string.IsNullOrEmpty(WeaponOcr.LastWeapon) ? WeaponOcr.Status : "";
            if (announce.Length > 0 && announce != _lastOcrAnnounced)
            {
                _lastOcrAnnounced = announce;
                AddLog("Weapon detection · " + announce);
            }

            string canon = MatchRivalsWeapon(raw);
            var sens = CurSens;
            string? cat = RivalsWeapons.All.FirstOrDefault(w => string.Equals(w.Name, canon, StringComparison.OrdinalIgnoreCase)).Category;
            string? group = cat != null ? RivalsWeapons.Groups.FirstOrDefault(g => g.Category == cat).Name : null;
            bool weaponOff = !string.IsNullOrEmpty(canon) && sens.Off.Contains(canon);
            bool groupOff  = group != null && sens.Off.Contains(group);
            double effective = (weaponOff || groupOff) ? 100.0 : (string.IsNullOrEmpty(canon) ? sens.All : sens.For(canon));
            // Log when the detected tool changes - without this the user has no way to see which name the game actually
            // reports, which is the single most common reason an exclusion silently does nothing.
            if (raw != _lastAimWeapon)
            {
                _lastAimWeapon = raw;
                string tag = string.IsNullOrEmpty(canon) || string.Equals(canon, raw, StringComparison.OrdinalIgnoreCase)
                    ? raw : raw + " -> " + canon;
                string status = weaponOff || groupOff ? "aim assist off (exclusion)" : "aim assist " + effective.ToString("0.#", CultureInfo.InvariantCulture) + "%";
                if (!string.IsNullOrEmpty(raw))
                {
                    AddLog("Equipped: " + tag + " · " + status);
                    Diag("Weapon detected raw=\"" + raw + "\" canon=\"" + canon + "\" category=\"" + (cat ?? "") + "\" " + status);
                }
                else
                {
                    Diag("Weapon detection: EMPTY (no tool on character) · using baseline " + sens.All.ToString("0.#", CultureInfo.InvariantCulture) + "%");
                }
            }
            if (canon == _lastAimCanon && Math.Abs(effective - _lastAimPushed) < 0.01) return;
            _lastAimCanon = canon;
            _lastAimPushed = effective;
            shimValues["aim.smooth"] = effective.ToString("0.###", CultureInfo.InvariantCulture);
            Fire("aim.smooth");
        }
        catch (Exception e)
        {
            Diag("UpdatePerWeaponAim THREW: " + e.GetType().Name + ": " + e.Message);
        }
    }

    // Loose match a tool name coming out of Rivals (which uses display names like "Sniper Rifle", "Marksman Bow")
    // against the canonical list in RivalsWeapons.All. Returns "" when nothing resembles it so the caller falls
    // back to CurSens.All. Order: exact, raw contains canon, canon contains raw, each with space / underscore
    // collapsed so "AssaultRifle" and "Assault Rifle" are treated the same.
    static string MatchRivalsWeapon(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw == "Unknown") return "";
        string Normalize(string s) => new string(s.Where(c => !char.IsWhiteSpace(c) && c != '_').ToArray()).ToLowerInvariant();
        string r = Normalize(raw);
        foreach (var (name, _) in RivalsWeapons.All)
            if (string.Equals(name, raw, StringComparison.OrdinalIgnoreCase)) return name;
        foreach (var (name, _) in RivalsWeapons.All)
        {
            string n = Normalize(name);
            if (n == r) return name;
        }
        foreach (var (name, _) in RivalsWeapons.All)
        {
            string n = Normalize(name);
            if (r.Contains(n) || n.Contains(r)) return name;
        }
        return "";
    }

    // ---- hook into the window's lifecycle without touching the GUI script. EarlyAttach runs synchronously here so
    // the ModuleHost is alive the moment the HWND exists - OverlayHost's first SetOverlayViewport tick lands on a
    // real host and the daemon handshake fires. Hook the pill ticker right here too so the status flips as soon as
    // GameState.Attached becomes true, before any other wiring finishes. The rest of the control wiring deferred to
    // Loaded, where every FindName target is present in the visual tree.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        EarlyAttach();
        if (statusTimer == null)
        {
            statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };   // was 300 - weapon swap reacts in <120 ms now
            statusTimer.Tick += (_, _) => RefreshAttachedPill();
            statusTimer.Start();
        }
        Dispatcher.BeginInvoke(new Action(EnsureWired), DispatcherPriority.Loaded);
    }

    // Rebuilds the humanization curve preview Path from the three live slider values + curve mode. Called on any of
    // their value-changed events and once at hook time so the preview matches the current settings from the start.
    // Geometry: 300x80 canvas, origin bottom-left (y=80 at bottom). Three inputs:
    //   rand (0..100)  - width of the jitter envelope the path wiggles inside
    //   react (0..400) - ms; translates to how far right the curve defers acceleration (flat early, steep later)
    //   jitter (0..10) - px; amplitude of the superimposed noise sine
    // Curve mode shapes the family: Bezier (default), Ease-out, Linear.
    void UpdateCurvePreview()
    {
        try
        {
            if (FindName("AimCurvePath") is not System.Windows.Shapes.Path path) return;
            double rand   = (FindName("AbRand")  as Slider)?.Value ?? 18;
            double react  = (FindName("AbReact") as Slider)?.Value ?? 120;
            double jitter = (FindName("AbJit")   as Slider)?.Value ?? 2.5;
            string mode   = ((FindName("AbCurve") as ComboBox)?.SelectedItem as ComboBoxItem)?.Content as string ?? "Bezier";

            // Baseline curve: react pushes the inflection right (0..400 ms -> 0..60 % of width).
            double reactX = 90 + react / 400.0 * 120.0;
            string bezier = mode switch
            {
                "Linear"   => $"M0,80 L300,0",
                "Ease-out" => $"M0,80 C60,40 150,10 300,0",
                _          => $"M0,80 C{reactX.ToString("0.#", CultureInfo.InvariantCulture)},80 {(reactX + 30).ToString("0.#", CultureInfo.InvariantCulture)},6 300,0",
            };

            // Overlay noise: sample along the curve at 40 points, add rand% of a sine wave + jitter px of random.
            var sb = new System.Text.StringBuilder(bezier);
            if (rand > 0 || jitter > 0)
            {
                sb.Append(" M0,80");
                var rng = new Random(13);
                int samples = 40;
                for (int i = 1; i <= samples; i++)
                {
                    double t = i / (double)samples;
                    double x = t * 300;
                    // Base y follows the canonical curve: ease-in with Bezier-like falloff.
                    double y = mode == "Linear" ? 80 * (1 - t) : 80 * Math.Pow(1 - t, 2.3);
                    double envelope = Math.Sin(t * Math.PI) * (rand / 100.0) * 6;
                    double noise = (rng.NextDouble() * 2 - 1) * jitter;
                    y += envelope + noise;
                    sb.Append($" L{x.ToString("0.#", CultureInfo.InvariantCulture)},{Math.Clamp(y, -5, 85).ToString("0.#", CultureInfo.InvariantCulture)}");
                }
            }
            path.Data = Geometry.Parse(sb.ToString());
        }
        catch (Exception e) { Diag("UpdateCurvePreview failed: " + e.Message); }
    }
}
