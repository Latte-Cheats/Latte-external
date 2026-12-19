using System.Windows;
using System.Windows.Media;

namespace Latte;

/// <summary>A game-specific option shown as a tile under "Preferred settings for …".</summary>
public sealed record GameTweak(string Title, string Sub, string IconKey, bool On)
{
    public Geometry Icon => (Geometry)Application.Current.FindResource(IconKey);
}

/// <summary>The recommended value for one of the four Dashboard modules.</summary>
public sealed record ModuleHint(string Module, string Value, string IconKey)
{
    public Geometry Icon => (Geometry)Application.Current.FindResource(IconKey);
}

/// <summary>
/// Preferred settings for a supported game. Display data only: the dashboard sliders
/// are moved to these values so the module cards match the preset.
/// </summary>
public sealed record GamePreset(
    string Name,
    string? PlaceId,
    string Note,
    GameTweak[] Tweaks,
    ModuleHint[] Hints,
    double AimSmoothing,
    double SilentHitChance,
    double TriggerDelay,
    double TriggerBurst,
    double EspDistance)
{
    public string Initial => Name[..1];

    // ---- Games page display data
    public string Genre { get; init; } = "";
    public string Status { get; init; } = "Ready";          // Ready · Coming soon
    public bool Released => Status != "Coming soon";
    /// <summary>Has the per-weapon aim sensitivity panel (Rivals).</summary>
    public bool HasWeaponSens { get; init; }
    public string Image { get; init; } = "";               // Assets/Games/<Image>.jpg
    public string BannerFrom { get; init; } = "#E8A36A";
    public string BannerTo { get; init; } = "#9A4E2A";
    public string Summary => Released ? $"{Tweaks.Length} game tweaks" : "Not released yet";
    private Brush? _banner;

    /// <summary>The game's picture (falls back to a colour gradient if the image can't be loaded).</summary>
    public Brush Banner => _banner ??= MakeBanner();

    private Brush MakeBanner()
    {
        if (Image.Length > 0)
        {
            try
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri($"pack://application:,,,/Assets/Games/{Image}.jpg");
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                var ib = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                ib.Freeze();
                return ib;
            }
            catch { /* fall through to the gradient */ }
        }
        {
            var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(BannerFrom),
                                            (Color)ColorConverter.ConvertFromString(BannerTo), 35);
            b.Freeze();
            return b;
        }
    }

    public static readonly GamePreset[] All =
    [
        new("Rivals", "17625359962", "Tuned by Latte · updated 2 days ago",
            [
                new("Easy knife", "Lunge onto close targets", "Icon.Knife", true),
                new("Verified badge check", "Flag players with a verified badge", "Icon.Check", true),
                new("Spectator alert", "Warn when someone watches", "Icon.Eye", true),
            ],
            [
                new("Aim Assist", "Smooth · 35%", "Icon.Aim"),
                new("Silent Aim", "Head · 100%", "Icon.Target"),
                new("Trigger", "35 ms · burst 3", "Icon.Bolt"),
                new("ESP", "Corner · 500 m", "Icon.Box"),
            ],
            AimSmoothing: 35, SilentHitChance: 100, TriggerDelay: 35, TriggerBurst: 3, EspDistance: 500)
        { Genre = "Competitive shooter", Image = "rivals", HasWeaponSens = true, BannerFrom = "#EDB07A", BannerTo = "#A4532C" },

        new("Arsenal", null, "Tuned by Latte · updated last week",
            [
                new("Weapon swap assist", "Re-aim after each swap", "Icon.Rotate", true),
                new("Melee reach", "Extend knife range a little", "Icon.Knife", false),
                new("Wallbang check", "Only through thin walls", "Icon.Box", true),
                new("Streak alert", "Ping when you're on a streak", "Icon.Bell", true),
            ],
            [
                new("Aim Assist", "Linear · 20%", "Icon.Aim"),
                new("Silent Aim", "Torso · 85%", "Icon.Target"),
                new("Trigger", "20 ms · burst 1", "Icon.Bolt"),
                new("ESP", "Full box · 800 m", "Icon.Box"),
            ],
            AimSmoothing: 20, SilentHitChance: 85, TriggerDelay: 20, TriggerBurst: 1, EspDistance: 800)
        { Genre = "Arena shooter", Status = "Coming soon", Image = "arsenal", BannerFrom = "#EE8A78", BannerTo = "#8E2F3F" },

        new("Phantom Forces", null, "Tuned by Latte · updated 4 days ago",
            [
                new("Recoil smoothing", "Settle the camera after bursts", "Icon.Gauge", true),
                new("Spotting assist", "Mark enemies you spot", "Icon.Eye", true),
                new("Scope sway", "Steadier sniper scopes", "Icon.Aim", false),
                new("Squad alert", "Ping when a squadmate is down", "Icon.Users", true),
            ],
            [
                new("Aim Assist", "Smooth · 25%", "Icon.Aim"),
                new("Silent Aim", "Head · 70%", "Icon.Target"),
                new("Trigger", "45 ms · burst 2", "Icon.Bolt"),
                new("ESP", "Corner · 900 m", "Icon.Box"),
            ],
            AimSmoothing: 25, SilentHitChance: 70, TriggerDelay: 45, TriggerBurst: 2, EspDistance: 900)
        { Genre = "Tactical FPS", Status = "Coming soon", Image = "phantom-forces", BannerFrom = "#9DB88A", BannerTo = "#3D5A3A" },

        new("Da Hood", null, "Tuned by Latte · updated last week",
            [
                new("Cash ESP", "Show dropped cash", "Icon.Spark", true),
                new("Crew colours", "Tint your crew differently", "Icon.Users", true),
                new("Auto reload", "Reload when you stop firing", "Icon.Rotate", true),
                new("Lock-on alert", "Warn when someone locks you", "Icon.Alert", false),
            ],
            [
                new("Aim Assist", "Snap · 15%", "Icon.Aim"),
                new("Silent Aim", "Torso · 90%", "Icon.Target"),
                new("Trigger", "25 ms · burst 1", "Icon.Bolt"),
                new("ESP", "Full box · 300 m", "Icon.Box"),
            ],
            AimSmoothing: 15, SilentHitChance: 90, TriggerDelay: 25, TriggerBurst: 1, EspDistance: 300)
        { Genre = "Open-world combat", Status = "Coming soon", Image = "da-hood", BannerFrom = "#B9A0E0", BannerTo = "#4E3A7E" },

        new("Murder Mystery 2", null, "Tuned by Latte · updated 3 days ago",
            [
                new("Role reveal", "Show the murderer and sheriff", "Icon.Eye", true),
                new("Gun drop ESP", "Mark the dropped gun", "Icon.Target", true),
                new("Coin ESP", "Show coins on the map", "Icon.Spark", false),
                new("Knife throw assist", "Lead moving targets", "Icon.Knife", true),
            ],
            [
                new("Aim Assist", "Smooth · 40%", "Icon.Aim"),
                new("Silent Aim", "Torso · 80%", "Icon.Target"),
                new("Trigger", "60 ms · burst 1", "Icon.Bolt"),
                new("ESP", "Corner · 250 m", "Icon.Box"),
            ],
            AimSmoothing: 40, SilentHitChance: 80, TriggerDelay: 60, TriggerBurst: 1, EspDistance: 250)
        { Genre = "Social deduction", Status = "Coming soon", Image = "murder-mystery-2", BannerFrom = "#7DB7E6", BannerTo = "#24507A" },

        new("Fish", null, "Tuned by Latte · 7 game tweaks · updated today",
            [
                new("Auto catch", "Cast, hook, reel on a loop", "Icon.Rotate", true),
                new("Legit catch", "Same loop with human-like timing", "Icon.Gauge", true),
                new("Insta catch", "Finish the mini-game on the first click", "Icon.Bolt", false),
                new("Lock bar", "Clamp the bar onto the hook", "Icon.Target", false),
                new("Custom bar size", "Widen the bar for an easier catch", "Icon.Sliders", false),
                new("TP to island / NPC", "Teleport to any named waypoint", "Icon.Target", true),
                new("Stream-proof overlay", "Hide Latte from OBS captures", "Icon.Eye", true),
            ],
            [
                new("Fish Macro", "Auto · 8 s bite", "Icon.Rotate"),
                new("Legit Timing", "±22% jitter", "Icon.Gauge"),
                new("Teleport", "Hold T · pick dest", "Icon.Target"),
                new("ESP", "Off (not needed)", "Icon.Box"),
            ],
            AimSmoothing: 0, SilentHitChance: 0, TriggerDelay: 0, TriggerBurst: 0, EspDistance: 0)
        { Genre = "Fishing", Image = "fish", BannerFrom = "#7FB7D6", BannerTo = "#1F4A6B" },

        new("BedWars", null, "Tuned by Latte · beta preset",
            [
                new("Bed ESP", "Show every team's bed", "Icon.Box", true),
                new("Resource ESP", "Iron, diamonds and emeralds", "Icon.Spark", true),
                new("Bridge assist", "Steadier fast bridging", "Icon.Layers", false),
                new("Void warning", "Alert near the edge", "Icon.Alert", true),
            ],
            [
                new("Aim Assist", "Smooth · 30%", "Icon.Aim"),
                new("Silent Aim", "Torso · 75%", "Icon.Target"),
                new("Trigger", "40 ms · burst 2", "Icon.Bolt"),
                new("ESP", "3D · 400 m", "Icon.Box"),
            ],
            AimSmoothing: 30, SilentHitChance: 75, TriggerDelay: 40, TriggerBurst: 2, EspDistance: 400)
        { Genre = "Team survival", Status = "Coming soon", Image = "bedwars", BannerFrom = "#EBCB72", BannerTo = "#8A6A1E" },
    ];

    /// <summary>A supported game by name. Games that aren't released yet are never "detected".</summary>
    public static GamePreset? Find(string name) =>
        All.FirstOrDefault(p => p.Released && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
