using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace Latte.Modules;

public enum ControlKind { Toggle, Number, Choice, Keybind }

public sealed record ControlDefinition(string Key, ControlKind Kind, string Default,
    double Minimum = 0, double Maximum = 0, string[]? Choices = null)
{
    public string Normalize(string? value)
    {
        if (value == null) return Default;
        return Kind switch
        {
            ControlKind.Toggle => bool.TryParse(value, out var b) ? b.ToString() : Default,
            ControlKind.Number => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                && double.IsFinite(n) ? Math.Clamp(n, Minimum, Maximum).ToString(CultureInfo.InvariantCulture) : Default,
            ControlKind.Choice => Choices!.FirstOrDefault(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase)) ?? Default,
            ControlKind.Keybind => NormalizeKey(value),
            _ => Default
        };
    }

    string NormalizeKey(string value)
    {
        value = value.Trim();
        value = value switch { "Left" => "Mouse 1", "Right" => "Mouse 2", "Middle" => "Mouse 3",
            "XButton1" => "Mouse 4", "XButton2" => "Mouse 5", _ => value };
        return value.Length is > 0 and <= 32 && value.All(c => char.IsLetterOrDigit(c) || c == ' ') ? value : Default;
    }
}

// Stable IDs shared by the menu, profiles, local preview, and compiled modules.
public static class ControlCatalog
{
    public const int SchemaVersion = 2;
    public static readonly IReadOnlyDictionary<string, ControlDefinition> All = Build();

    static IReadOnlyDictionary<string, ControlDefinition> Build()
    {
        var d = new Dictionary<string, ControlDefinition>(StringComparer.Ordinal);
        void Toggle(string key) => d.Add(key, new(key, ControlKind.Toggle, bool.FalseString));
        void Number(string key, double value, double min, double max) => d.Add(key, new(key, ControlKind.Number, value.ToString(CultureInfo.InvariantCulture), min, max));
        void Choice(string key, params string[] options) => d.Add(key, new(key, ControlKind.Choice, options[0], Choices: options));
        void Key(string key, string value) => d.Add(key, new(key, ControlKind.Keybind, value));
        void Mode(string key, string value) => d.Add(key, new(key, ControlKind.Choice, value, Choices: new[] { "Always", "Toggle", "Hold" }));
        Toggle("aim.enabled"); Choice("aim.type", "Smooth", "Linear", "Instant"); Choice("aim.method", "Mouse", "Camera");
        Number("aim.fov", 120, 10, 360);
        // Smoothing slider: 0 = full lock (camera cannot be dragged off target while aim is engaged), 100 = basically
        // no observable assist. The internal rate law flattens above ~45, so the upper third of the dial gradually
        // fades out toward nothing - useful when the user wants to disable without toggling off.
        Number("aim.smooth", 15, 0, 100);
        Choice("aim.bone", "Head", "Torso", "Nearest"); Key("aim.key", "Mouse 2"); Mode("aim.key.mode", "Hold");
        Toggle("aim.team"); Toggle("aim.visible"); Toggle("aim.circle"); Toggle("aim.sticky"); Key("aim.toggle", "Q"); Toggle("aim.health"); Number("aim.hp", 10, 1, 100); Number("aim.range", 800, 50, 3000);
        Toggle("rage.enabled"); Key("rage.key", "Z"); Mode("rage.key.mode", "Toggle");
        Choice("rage.order", "Closest", "Lowest Health", "Crosshair"); Choice("rage.bone", "Head", "Torso", "Hit Scan");
        Toggle("rage.predict"); Choice("rage.cursor", "Center", "Leave"); Toggle("rage.safe"); Number("rage.safe.height", 5000, 50, 50000); Choice("rage.gate", "Clear Line", "Always"); Choice("rage.method", "Mouse Lock", "Camera Snap", "Teleport Strike");
        Number("rage.strike.distance", .3, 0, 20); Number("rage.strike.settle", 0, 0, 400); Number("rage.strike.tail", 35, 20, 500); Number("rage.strike.away", 60, 0, 1500);
        Number("rage.strike.stay", 100, 40, 600); Number("rage.strike.confirm", 0, 0, 500); Number("rage.strike.retries", 2, 0, 5); Choice("rage.strike.learn", "Auto", "Off"); Choice("rage.shield", "Auto", "Off");
        Choice("rage.verify", "On", "Off"); Choice("rage.strike.auto", "Auto", "Off"); Choice("rage.strike.lead", "Auto", "Off"); Number("rage.verify.stay", 1200, 300, 3000);
        Choice("rage.reload", "Auto", "Off"); Key("rage.reload.key", "R");
        Number("rage.rate", 8, 1, 30); Number("rage.hold", 55, 47, 150);
        Key("rage.ignore", "Insert"); Toggle("rage.wall"); Toggle("rage.team"); Toggle("rage.health"); Number("rage.hp", 10, 1, 100);
        Toggle("trigger.enabled"); Number("trigger.delay", 35, 0, 100);
        Toggle("trigger.visible"); Toggle("trigger.team"); Toggle("trigger.health"); Number("trigger.hp", 10, 1, 100);
        Number("trigger.burst", 3, 1, 10); Key("trigger.key", "Mouse 4"); Mode("trigger.key.mode", "Hold");
        Toggle("move.enabled"); Key("move.fly", "F"); Mode("move.fly.mode", "Toggle"); Key("move.jump", "Space");
        Key("move.tp", "Mouse 3"); Number("move.speed", 1.25, 1, 3);
        Toggle("move.flight"); Number("move.flight.speed",32,1,150);
        Toggle("move.noclip"); Toggle("move.teleport"); Toggle("move.infinitejump"); Toggle("move.speed.enabled");
        // Noclip and walk-speed each get their own keybind + mode (Always / Toggle / Hold), matching Aim and Rage.
        // Enabled in the card = armed. The key gates whether the write actually happens.
        Key("move.noclip.key", "N"); Mode("move.noclip.key.mode", "Always");
        Key("move.speed.key", "B"); Mode("move.speed.key.mode", "Always");
        Toggle("esp.enabled");
        foreach (var key in new[] { "players", "box", "names", "health" }) Toggle("esp." + key);
        foreach (var key in new[] { "skeleton", "distance", "items", "chams", "tracers", "head", "look", "outline", "team.on", "verified", "spectator" })
            Toggle("esp." + key);
        // Humanization pipeline knobs consumed by Humanization.cs (randomness, reaction delay, cursor jitter px).
        // All three default to light values so the pipeline stays active even after a profile reset.
        Number("aim.random", 18, 0, 100);
        Number("aim.reaction", 120, 0, 400);
        Number("aim.jitter", 2.5, 0, 10);
        Choice("aim.curve", "Bezier", "Ease-out", "Linear");
        // Active card: shows which features are currently on. corner = where it anchors on the game window.
        Toggle("misc.active.card"); Choice("misc.active.corner", "Top-Right", "Top-Left", "Bottom-Right", "Bottom-Left");
        // Easy knife macro: Rivals front-stab glitch (flick +92 deg -> flick back -> click).
        // key defaults to Mouse 2, mode Hold so the user presses once and the macro fires.
        Toggle("easyknife.enabled"); Key("easyknife.key", "Mouse 2"); Mode("easyknife.key.mode", "Hold");
        Number("easyknife.flick", 92, 10, 180);     // degrees; user controls the exact angle per their sensitivity
        Number("easyknife.pause", 15, 0, 100);      // ms between flick and return
        Choice("esp.style", "Corner", "Full", "Filled"); Number("esp.range", 500, 50, 2000);
        Choice("esp.enemy", "Rose", "Cream", "Mint", "Copper", "Lavender");
        Choice("esp.team", "Cream", "Rose", "Mint", "Copper", "Lavender");
        Toggle("world.bright"); Toggle("world.fog"); Toggle("world.shadow"); Toggle("world.camera.enabled");
        Number("world.fov", 90, 40, 120); Number("world.time", 14, 0, 24); Key("world.free", "V"); Mode("world.free.mode", "Toggle");
        Toggle("world.free.enabled");Number("world.free.speed",32,1,150);
        Toggle("misc.cross"); Toggle("misc.watermark"); Choice("misc.active", "On", "Off");
        foreach (var key in new[] { "fps", "keys", "interact", "afk" }) Toggle("misc." + key);
        Number("misc.size", 7, 2, 25); Key("misc.key", "End"); Toggle("ui.streamproof");
        // ============================================================ FISH (Roblox Fish)
        // Input-only features (Auto, Legit) work on ANY Roblox fishing title: pure SendInput mouse macros, no memory
        // offsets required. Memory-write features (Insta, Lock Bar, Bar Size) require per-build offsets that live in
        // fish-offsets.json next to the exe; FishModule gates each one behind a zero-value sentinel and logs a recipe
        // when the user toggles it without offsets. Teleport destinations live in fish-waypoints.json; without that
        // file every TP target reads as "(no destinations set)" and the TP button is inert.
        Toggle("fish.enabled");                     // master gate - every fish.* feature stays dark when this is Off
        // --- Auto catch: time-based mouse macro, cast -> wait -> hook -> wait -> loop.
        Toggle("fish.auto.enabled"); Key("fish.auto.key", "F6"); Mode("fish.auto.key.mode", "Toggle");
        Number("fish.auto.cast_hold_ms",  1200,  200, 5000);       // how long to HOLD mouse1 to charge a cast
        Number("fish.auto.bite_wait_ms",  8000, 1000, 30000);      // time from cast release to the hook click
        Number("fish.auto.reel_ms",      15000, 2000, 60000);      // time from hook click to next cast
        // --- Legit catch: same loop as Auto with added randomness. Jitter adds +-X% to every delay.
        Toggle("fish.legit.enabled"); Key("fish.legit.key", "F7"); Mode("fish.legit.key.mode", "Toggle");
        Number("fish.legit.jitter_pct",    22,    0,  60);         // +- % added to every timing step
        Number("fish.legit.cursor_px",      6,    0, 40);          // small cursor jitter during idle
        // --- Memory-write features. Each gated behind a known offset; without it the toggle logs a recipe once.
        Toggle("fish.insta.enabled");              // instant catch: zero-out the mini-game timer each tick
        Toggle("fish.lockbar.enabled");            // locks bar position onto the hook position each tick
        Toggle("fish.barsize.enabled"); Number("fish.barsize.mult", 2.0, 0.5, 8.0);  // bar-width multiplier
        // --- Teleport. target names Islands / NPCs loaded from fish-waypoints.json. Empty = no-op.
        Toggle("fish.tp.enabled"); Key("fish.tp.key", "T"); Mode("fish.tp.key.mode", "Hold");
        Choice("fish.tp.target", "(none)");         // choices rebuilt at runtime from waypoint JSON
        return new ReadOnlyDictionary<string, ControlDefinition>(d);
    }

    public static Dictionary<string,string> AllOff(IReadOnlyDictionary<string,string> source)
    {
        var result=Normalize(source);
        foreach(var definition in All.Values)if(definition.Kind==ControlKind.Toggle)result[definition.Key]=bool.FalseString;
        return result;
    }

    public static Dictionary<string, string> Normalize(IReadOnlyDictionary<string, string> source)
        => All.ToDictionary(x => x.Key, x => x.Value.Normalize(source.TryGetValue(x.Key, out var v) ? v : null), StringComparer.Ordinal);
}

public sealed class ControlSettings
{
    readonly IReadOnlyDictionary<string, string> values;
    public int SchemaVersion => ControlCatalog.SchemaVersion;
    public IReadOnlyDictionary<string, string> Values => values;
    public ControlSettings(IReadOnlyDictionary<string, string> source)
        => values = new ReadOnlyDictionary<string, string>(ControlCatalog.Normalize(source));
    public string Text(string key) => values.TryGetValue(key, out var value) ? value : throw new ArgumentException("Unknown control: " + key);
    public bool Toggle(string key) => bool.Parse(Require(key, ControlKind.Toggle));
    public double Number(string key) => double.Parse(Require(key, ControlKind.Number), CultureInfo.InvariantCulture);
    string Require(string key, ControlKind kind) => ControlCatalog.All.TryGetValue(key, out var d) && d.Kind == kind
        ? Text(key) : throw new ArgumentException("Incorrect control type: " + key);
}

public sealed record SettingsChange(ControlSettings Settings, IReadOnlyList<string> ChangedKeys, string Reason, ulong PlaceId=0);
