using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;

namespace Latte;

/// <summary>Rivals weapons, grouped the way the game's loadout screen groups them.</summary>
public static class RivalsWeapons
{
    public static readonly string[] Categories = ["Primary", "Secondary", "Melee", "Utility"];

    private static (string, string)[] Group(string cat, params string[] names) => names.Select(n => (n, cat)).ToArray();

    public static readonly (string Name, string Category)[] All =
    [
        .. Group("Primary", "Assault Rifle", "Bow", "Burst Rifle", "Crossbow", "Distortion", "Energy Rifle", "Flamethrower", "Grenade Launcher",
                 "Gunblade", "Minigun", "Paintball Gun", "Permafrost", "RPG", "Shotgun", "Sniper", "Wildcat"),
        .. Group("Secondary", "Daggers", "Energy Pistols", "Exogun", "Flare Gun", "Handgun", "Revolver", "Shorty", "Slingshot", "Spray", "Uzi", "Warper"),
        .. Group("Melee", "Battle Axe", "Chainsaw", "Fists", "Katana", "Knife", "Maul", "Riot Shield", "Scythe", "Trowel"),
        .. Group("Utility", "Flashbang", "Freeze Ray", "Grappler", "Grenade", "Jump Pad", "Medkit", "Molotov", "Satchel", "Smoke Grenade",
                 "Subspace Tripmine", "War Horn", "Warpstone"),
    ];

    public static int CategoryIndex(string category) => Array.IndexOf(Categories, category);

    /// <summary>Group exclusions: one entry that covers every weapon of a type.</summary>
    public static readonly (string Name, string Category)[] Groups = [("All melee", "Melee"), ("All utility", "Utility")];

    public static bool IsGroup(string name) => Groups.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every name that can be excluded: the groups and each weapon.</summary>
    public static IEnumerable<(string Name, string Category)> Excludable => Groups.Concat(All);

    /// <summary>List order: primary weapons, then secondary, then the melee/utility groups, then single melee/utility weapons (A–Z inside each).</summary>
    public static int SortRank(string name, string category) =>
        category == "Primary" ? 0 : category == "Secondary" ? 1 : IsGroup(name) ? 2 + CategoryIndex(category) : 4 + CategoryIndex(category);
}

/// <summary>Aim assist strength for one config, in percent: one value for every weapon, plus excluded weapons with their own.</summary>
public sealed class WeaponSensData
{
    /// <summary>The all-weapons value starts at the Aim Assist smoothing default.</summary>
    public const double Min = 0, Max = 100, Default = 35;
    /// <summary>Sniper and Crossbow start excluded at this strength.</summary>
    public const double ScopedDefault = 10;

    public double All { get; set; } = Default;
    /// <summary>Excluded weapons and their own strength.</summary>
    public Dictionary<string, double> Custom { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Exclusions switched off: no aim assist at all on those weapons.</summary>
    public HashSet<string> Off { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static double Clean(double v) => double.IsFinite(v) ? Math.Round(Math.Clamp(v, Min, Max)) : Default;

    public double For(string weapon) => Custom.TryGetValue(weapon, out var v) ? v : All;

    public WeaponSensData Clone() => new() { All = All, Custom = new(Custom, StringComparer.OrdinalIgnoreCase), Off = new(Off, StringComparer.OrdinalIgnoreCase) };

    /// <summary>The starting setup, 4 exclusions: Sniper and Crossbow at 10%, All melee and All utility switched off.</summary>
    public static WeaponSensData CreateDefault(double all = Default)
    {
        var d = new WeaponSensData { All = Clean(all) };
        d.Custom["Sniper"] = ScopedDefault;
        d.Custom["Crossbow"] = ScopedDefault;
        foreach (var (name, _) in RivalsWeapons.Groups) { d.Custom[name] = d.All; d.Off.Add(name); }
        return d;
    }

    /// <summary>Makes loaded data safe: values in range, only known weapons. No saved value means the starting setup.</summary>
    public static WeaponSensData FromSaved(double? all, Dictionary<string, double>? custom, List<string>? off = null)
    {
        if (all is not { } a) return CreateDefault();
        var d = new WeaponSensData { All = Clean(a) };
        foreach (var (name, v) in custom ?? [])
        {
            var known = RivalsWeapons.Excludable.FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase)).Name;
            if (known != null) d.Custom[known] = Clean(v);
        }
        // the previous version excluded every melee and utility weapon one by one: fold those into the group exclusion
        foreach (var (group, cat) in RivalsWeapons.Groups)
        {
            if (d.Custom.ContainsKey(group)) continue;
            var members = RivalsWeapons.All.Where(w => w.Category == cat).Select(w => w.Name).ToList();
            if (!members.All(d.Custom.ContainsKey)) continue;
            // the group takes the value most of them share; any weapon set differently stays as its own exclusion
            var common = members.GroupBy(m => d.Custom[m]).OrderByDescending(g => g.Count()).First().Key;
            d.Custom[group] = common;
            foreach (var m in members) if (d.Custom[m] == common) d.Custom.Remove(m);
        }
        // saves from before the on/off switch: the melee and utility groups start off, as in a new config
        foreach (var name in off ?? RivalsWeapons.Groups.Select(g => g.Name).ToList())
            if (d.Custom.Keys.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } key) d.Off.Add(key);
        return d;
    }

    /// <summary>"45", "45%" or "45.4" all mean 45%. Null if it isn't a number.</summary>
    public static double? Parse(string? text)
    {
        var t = (text ?? "").Trim().TrimEnd('%').Trim().Replace(',', '.');
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v)) return null;
        return Clean(v);
    }

    public static string Format(double v) => v.ToString("0", CultureInfo.InvariantCulture);
}

/// <summary>One weapon row in the sensitivity list.</summary>
public sealed class WeaponRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Raised when the user changes this row (not when it's filled in from a config).</summary>
    public event Action<WeaponRow>? Edited;

    private void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    private bool _custom, _filling, _on = true;
    private double _value = WeaponSensData.Default, _allValue = WeaponSensData.Default;
    private string _text = "100";

    public WeaponRow(string name, string category) { Name = name; Category = category; }

    public string Name { get; }
    public string Category { get; }
    public string AutoName => "Aim assist for " + Name;
    public string CustomAutoName => "Exclude " + Name;
    public string ValueAutoName => "Aim assist value for " + Name;

    /// <summary>True when this weapon is excluded: it has its own strength instead of the all-weapons value.</summary>
    public bool IsCustom
    {
        get => _custom;
        set
        {
            if (_custom == value) return;
            _custom = value;
            if (!value) { SetValue(_allValue, notify: false); _on = true; Raise(nameof(IsOn)); Raise(nameof(ValueOpacity)); }   // back to following all weapons
            Raise(); Raise(nameof(Note)); Raise(nameof(RowOpacity));
            if (!_filling) Edited?.Invoke(this);
        }
    }

    /// <summary>The aim assist strength (percent) this weapon uses right now.</summary>
    public double Value
    {
        get => _value;
        set
        {
            var v = WeaponSensData.Clean(value);
            if (Math.Abs(v - _value) < 0.0001) return;
            SetValue(v, notify: true);
        }
    }

    /// <summary>The value box. Bad input snaps back to the current value.</summary>
    public string ValueText
    {
        get => _text;
        set
        {
            if (WeaponSensData.Parse(value) is { } v) SetValue(v, notify: true);
            else { _text = WeaponSensData.Format(_value); Raise(); }
        }
    }

    public bool IsGroup => RivalsWeapons.IsGroup(Name);
    public string Note => !_on ? (IsGroup ? $"Off · no aim assist on {Category.ToLowerInvariant()} ({RivalsWeapons.All.Count(w => w.Category == Category)})" : "Off · no aim assist")
                        : IsGroup ? $"Every {Category.ToLowerInvariant()} weapon ({RivalsWeapons.All.Count(w => w.Category == Category)})" : Category;
    public string RemoveAutoName => "Remove exclusion for " + Name;
    public double RowOpacity => _custom ? 1 : 0.62;
    public string OnAutoName => "Aim assist on for " + Name;

    /// <summary>Off = no aim assist at all on this weapon. The value is kept for when it's switched back on.</summary>
    public bool IsOn
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Raise(); Raise(nameof(Note)); Raise(nameof(ValueOpacity));
            if (!_filling) Edited?.Invoke(this);
        }
    }
    public double ValueOpacity => _on ? 1 : 0.4;

    private void SetValue(double v, bool notify)
    {
        _value = v;
        _text = WeaponSensData.Format(v);
        Raise(nameof(Value)); Raise(nameof(ValueText));
        if (!notify || _filling) return;
        // moving the slider of a weapon that follows "all weapons" gives it its own value
        if (!_custom) { _custom = true; Raise(nameof(IsCustom)); Raise(nameof(Note)); Raise(nameof(RowOpacity)); }
        Edited?.Invoke(this);
    }

    /// <summary>Fills the row from a config without counting as an edit.</summary>
    public void Fill(WeaponSensData d)
    {
        _filling = true;
        try
        {
            _allValue = d.All;
            _custom = d.Custom.ContainsKey(Name);
            _on = !d.Off.Contains(Name);
            SetValue(d.For(Name), notify: false);
            Raise(nameof(IsCustom)); Raise(nameof(IsOn)); Raise(nameof(Note)); Raise(nameof(RowOpacity)); Raise(nameof(ValueOpacity));
        }
        finally { _filling = false; }
    }

    /// <summary>The all-weapons value changed: rows without their own value follow it.</summary>
    public void FollowAll(double all)
    {
        _allValue = all;
        if (_custom) return;
        _filling = true;
        try { SetValue(all, notify: false); } finally { _filling = false; }
    }
}
