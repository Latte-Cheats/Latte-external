using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Latte.Modules;

// Fire-diff probe. Takes a memory snapshot of key regions (Camera, Character, Workspace, LocalPlayer),
// the user fires a shot, then on second trigger takes another snapshot and writes a diff log.
//
// What we're hunting: whatever bytes CHANGED between snapshot-1 and snapshot-2 that represent fire direction
// or raycast state. If Rivals caches the fire LookVector in a Luau-side variable or a C++ side buffer we
// haven't found, the diff will surface it as a Vector3-shaped change.
//
// Usage flow:
//   1. Load into match, equip weapon, aim at nothing.
//   2. Press F8 (snapshot 1). Status bar shows "fire-diff: snapped, go fire".
//   3. Fire a shot.
//   4. Press F8 again (snapshot 2 + diff). Status bar shows "fire-diff written".
//   5. Send fire-diff.log.
//
// Regions probed (each up to 4096 bytes):
//   - Camera +0 .. +0x1000
//   - Character +0 .. +0x1000
//   - Workspace +0 .. +0x1000
//   - LocalPlayer +0 .. +0x1000
internal sealed class FireDiffProbe
{
    internal static string LogPath => Path.Combine(AppContext.BaseDirectory, "fire-diff.log");

    record Region(string Label, ulong Address, byte[] Bytes);

    List<Region>? snapshotA;

    internal string State => snapshotA == null ? "waiting for snap 1" : "awaiting fire + snap 2";

    internal string? Trigger(ProcessMemory mem, GameFrame f)
    {
        try
        {
            if (snapshotA == null)
            {
                snapshotA = Capture(mem, f);
                return null;
            }

            var snapshotB = Capture(mem, f);
            Write(snapshotA, snapshotB);
            snapshotA = null;
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    List<Region> Capture(ProcessMemory mem, GameFrame f)
    {
        var list = new List<Region>();
        Add(list, mem, "Camera", f.Camera, 0x1000);
        Add(list, mem, "LocalCharacter", f.Local.Character, 0x1000);
        Add(list, mem, "LocalPrimitive", f.Local.Primitive, 0x400);
        Add(list, mem, "LocalHumanoid", f.Local.Humanoid, 0x400);
        Add(list, mem, "Workspace", f.Workspace, 0x1000);
        Add(list, mem, "LocalPlayer", f.LocalPlayer, 0x1000);
        return list;
    }

    static void Add(List<Region> list, ProcessMemory mem, string label, ulong addr, int size)
    {
        if (addr == 0) return;
        try { list.Add(new Region(label, addr, mem.Bytes(addr, size))); }
        catch { }
    }

    static void Write(List<Region> a, List<Region> b)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Fire-diff probe ===");
        sb.AppendLine($"Timestamp: {DateTime.UtcNow:O}");
        sb.AppendLine();
        var byLabel = new Dictionary<string, Region>();
        foreach (var r in a) byLabel[r.Label] = r;
        foreach (var rb in b)
        {
            if (!byLabel.TryGetValue(rb.Label, out var ra)) continue;
            sb.AppendLine($"--- {rb.Label} @ 0x{rb.Address:X} ({rb.Bytes.Length} bytes) ---");
            int printed = 0;
            int consecutive = 0;
            for (int i = 0; i + 3 < Math.Min(ra.Bytes.Length, rb.Bytes.Length); i++)
            {
                // Compare 4 bytes at a time — catches float (Vector3 component), int32 changes.
                uint va = BitConverter.ToUInt32(ra.Bytes, i);
                uint vb = BitConverter.ToUInt32(rb.Bytes, i);
                if (va == vb) { consecutive = 0; continue; }

                float fa = BitConverter.ToSingle(ra.Bytes, i);
                float fb = BitConverter.ToSingle(rb.Bytes, i);
                string floatHint = (float.IsFinite(fa) && float.IsFinite(fb) && Math.Abs(fa) < 1e6 && Math.Abs(fb) < 1e6)
                    ? $" f=({fa:0.000} -> {fb:0.000})" : "";
                sb.AppendLine($"  +0x{i:X4}  0x{va:X8} -> 0x{vb:X8}{floatHint}");
                if (++printed > 200) { sb.AppendLine("  ... diff truncated"); break; }
                consecutive++;
                if (consecutive > 3) { i += 4; consecutive = 0; }  // skip ahead on dense diff sections
            }
            if (printed == 0) sb.AppendLine("  (no changes)");
            sb.AppendLine();
        }
        File.WriteAllText(LogPath, sb.ToString());
    }
}
