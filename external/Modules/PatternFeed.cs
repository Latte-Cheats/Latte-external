using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Latte.Modules;

internal sealed class PatternFeed
{
    public string? RobloxBuildHash { get; set; }
    public string? LastUpdated { get; set; }
    public PatternEntry[] Raycast { get; set; } = Array.Empty<PatternEntry>();
    public PatternEntry[] RaycastBinding { get; set; } = Array.Empty<PatternEntry>();
    public PatternEntry[] WeaponFire { get; set; } = Array.Empty<PatternEntry>();

    public sealed class PatternEntry
    {
        public string Tag { get; set; } = "";
        public string Bytes { get; set; } = "";
        public string Mask { get; set; } = "";
        public int Score { get; set; }
    }

    internal static PatternFeed? Load(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<PatternFeed>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                NumberHandling = JsonNumberHandling.AllowReadingFromString,
            });
        }
        catch { return null; }
    }

    internal static void Save(PatternFeed feed, string path)
    {
        var json = JsonSerializer.Serialize(feed, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    internal static (byte[] bytes, string mask) Parse(string pattern)
    {
        var parts = pattern.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var bytes = new byte[parts.Length];
        var mask = new char[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == "??" || parts[i] == "?") { bytes[i] = 0; mask[i] = '?'; }
            else { bytes[i] = Convert.ToByte(parts[i], 16); mask[i] = 'x'; }
        }
        return (bytes, new string(mask));
    }

    internal static string HashFile(string path)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        using var fs = File.OpenRead(path);
        byte[] h = sha.ComputeHash(fs);
        return Convert.ToHexString(h).ToLowerInvariant();
    }
}
