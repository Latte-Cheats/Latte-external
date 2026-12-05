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
        Toggle("aim.enabled"); Choice("aim.type", "Smooth", "Linear", "Instant");
        Number("aim.fov", 120, 10, 250); Number("aim.smooth", 35, 0, 100);
        Choice("aim.bone", "Head", "Torso", "Nearest"); Key("aim.key", "Mouse 5");
        Toggle("aim.team"); Toggle("aim.visible"); Toggle("aim.circle"); Toggle("aim.sticky"); Key("aim.toggle", "Q");
        Toggle("silent.enabled"); Choice("silent.mode", "Hit Scan", "Closest");
        Number("silent.fov", 180, 10, 250); Number("silent.chance", 100, 0, 100);
        Choice("silent.bone", "Head", "Torso", "Random"); Toggle("silent.wall");
        Toggle("silent.visible"); Toggle("silent.predict"); Toggle("silent.auto");
        Toggle("trigger.enabled"); Number("trigger.delay", 35, 0, 100);
        Toggle("trigger.visible");
        Number("trigger.burst", 3, 1, 10); Key("trigger.key", "Mouse 4");
        Toggle("move.enabled"); Key("move.fly", "F"); Key("move.jump", "Space");
        Key("move.tp", "Mouse 3"); Number("move.speed", 1.25, 1, 3);
        Toggle("move.flight"); Number("move.flight.speed",32,1,150);
        Toggle("move.noclip"); Toggle("move.teleport"); Toggle("move.infinitejump"); Toggle("move.speed.enabled");
        Toggle("esp.enabled");
        foreach (var key in new[] { "players", "box", "names", "health", "weapons" }) Toggle("esp." + key);
        foreach (var key in new[] { "skeleton", "distance", "items" }) Toggle("esp." + key);
        Choice("esp.style", "Corner", "Full", "Filled"); Number("esp.range", 500, 50, 2000);
        Choice("esp.enemy", "Rose", "Cream", "Mint", "Copper", "Lavender");
        Choice("esp.team", "Cream", "Rose", "Mint", "Copper", "Lavender");
        Toggle("world.bright"); Toggle("world.fog"); Toggle("world.shadow"); Toggle("world.camera.enabled");
        Number("world.fov", 90, 40, 120); Number("world.time", 14, 0, 24); Key("world.free", "V");
        Toggle("world.free.enabled");Number("world.free.speed",32,1,150);
        Toggle("misc.cross"); Toggle("misc.watermark");
        foreach (var key in new[] { "fps", "keys", "interact", "afk" }) Toggle("misc." + key);
        Number("misc.size", 7, 2, 25); Key("misc.key", "End"); Toggle("ui.streamproof");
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
