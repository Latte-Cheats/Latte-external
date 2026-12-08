using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace Latte.Modules;

// Pure-external Luau/DataModel probe. Attaches to a running Roblox via the existing ProcessMemory primitives
// and walks the entire instance tree from the DataModel root, dumping address + class + name + child count
// for every instance it finds. Also raw-memory-dumps ±128 bytes around each "interesting" node (local player,
// character primitives, camera, weapons) so we can hand-pick offsets for silent aim / magic bullet.
//
// Trigger: F10 while Latte is running. Output goes to probe.log next to Latte.exe.
//
// Scope decisions:
//   - Breadth-first with a depth limit (12) and node-count cap (50000) — enough to reach every weapon tool
//     through Backpack/Character, but bounded so a runaway reference cycle doesn't hang.
//   - Interesting node heuristic: names matching Camera/Humanoid/Tool/RemoteEvent/Mouse, plus LocalPlayer
//     subtree.
//   - Doesn't walk ANY script bytecode — that's inside Luau's VM memory, not the DataModel.
internal sealed class LuauProbe
{
    readonly HashSet<ulong> seen = new();
    readonly StringBuilder log = new();
    ProcessMemory? memory;
    GameFrame? frame;
    int nodeCount;
    int depthHit;
    const int MaxDepth = 12;
    const int MaxNodes = 50000;

    internal static string LogPath => Path.Combine(AppContext.BaseDirectory, "probe.log");

    internal string? Run(ProcessMemory mem, GameFrame f)
    {
        try
        {
            memory = mem;
            frame = f;
            seen.Clear();
            log.Clear();
            nodeCount = 0;
            depthHit = 0;

            log.AppendLine("=== Latte Luau runtime probe ===");
            log.AppendLine($"Timestamp:    {DateTime.UtcNow:O}");
            log.AppendLine($"Roblox pid:   {mem.Id}");
            log.AppendLine($"DataModel:    0x{f.Model:X}");
            log.AppendLine($"Players:      0x{f.Players:X}");
            log.AppendLine($"LocalPlayer:  0x{f.LocalPlayer:X}");
            log.AppendLine($"Workspace:    0x{f.Workspace:X}");
            log.AppendLine($"Camera:       0x{f.Camera:X}");
            log.AppendLine($"PlaceId:      {f.PlaceId}");
            log.AppendLine();

            DumpPrimary();
            log.AppendLine();
            log.AppendLine("=== DataModel tree ===");
            Walk(f.Model, 0, "DataModel");

            log.AppendLine();
            log.AppendLine($"Nodes walked: {nodeCount}");
            log.AppendLine($"Max depth seen: {depthHit}");
            log.AppendLine();
            log.AppendLine("=== Key subtree dumps ===");

            DumpInstanceNeighborhood("LocalPlayer", f.LocalPlayer);
            DumpInstanceNeighborhood("LocalPlayer.Character (Local.Character)", f.Local.Character);
            DumpInstanceNeighborhood("LocalPlayer.Character.Humanoid", f.Local.Humanoid);
            DumpInstanceNeighborhood("LocalPlayer.Character.Primitive", f.Local.Primitive);
            DumpInstanceNeighborhood("Camera", f.Camera);
            DumpInstanceNeighborhood("Workspace", f.Workspace);

            // Walk LocalPlayer for Backpack / weapons / Mouse
            FindAndDumpByName(f.LocalPlayer, "Backpack");
            FindAndDumpByName(f.LocalPlayer, "PlayerGui");
            FindAndDumpByName(f.LocalPlayer, "Mouse");

            // Walk Character looking for equipped Tool
            if (f.Local.Character != 0)
            {
                foreach (var child in memory!.Children(f.Local.Character))
                {
                    string cls = SafeClass(child);
                    if (cls == "Tool" || cls == "LocalScript" || cls == "Model")
                    {
                        DumpInstanceNeighborhood($"Equipped.{cls}", child);
                        DumpToolDetails(child);
                    }
                }
            }

            // Workspace camera CFrame raw dump (so we can hand-pick frame offsets).
            RawMemoryDump("Camera.CFrame region", f.Camera, 0x300);

            File.WriteAllText(LogPath, log.ToString());
            return null;
        }
        catch (Exception e)
        {
            try
            {
                log.AppendLine();
                log.AppendLine("=== PROBE ABORTED ===");
                log.AppendLine(e.ToString());
                File.WriteAllText(LogPath, log.ToString());
            }
            catch { }
            return e.Message;
        }
    }

    void DumpPrimary()
    {
        if (memory == null || frame == null) return;
        log.AppendLine("--- Primary globals ---");
        TryRead("DataModel", frame.Model);
        TryRead("DataModel+0x118 (LocalPlayer ptr)", memory.Pointer(frame.Model + GameLayout.LocalPlayer));
        TryRead("LocalPlayer.Character ptr", memory.Pointer(frame.LocalPlayer + GameLayout.Character));
    }

    void TryRead(string label, ulong addr)
    {
        if (addr == 0) { log.AppendLine($"  {label,-40} = 0 (null)"); return; }
        string cls = SafeClass(addr);
        string name = SafeName(addr);
        log.AppendLine($"  {label,-40} = 0x{addr:X}  [{cls}] \"{name}\"");
    }

    void Walk(ulong instance, int depth, string pathHint)
    {
        if (instance == 0 || memory == null) return;
        if (depth > depthHit) depthHit = depth;
        if (depth >= MaxDepth) { Line(depth, $"...depth cap @ {pathHint}"); return; }
        if (!seen.Add(instance)) { Line(depth, $"...already seen 0x{instance:X} @ {pathHint}"); return; }
        if (++nodeCount > MaxNodes) { Line(depth, "...node cap reached"); return; }

        string cls = SafeClass(instance);
        string name = SafeName(instance);
        Line(depth, $"[{cls,-24}] \"{name}\"  0x{instance:X}");

        ulong[] kids;
        try { kids = memory.Children(instance); }
        catch { Line(depth, "  (children read failed)"); return; }

        if (kids.Length > 0)
        {
            Line(depth, $"  children: {kids.Length}");
            for (int i = 0; i < kids.Length; i++)
            {
                Walk(kids[i], depth + 1, pathHint + "/" + name);
            }
        }
    }

    void DumpInstanceNeighborhood(string label, ulong instance)
    {
        if (memory == null) return;
        log.AppendLine();
        log.AppendLine($"-- {label} @ 0x{instance:X} --");
        if (instance == 0) { log.AppendLine("  (null)"); return; }
        log.AppendLine($"  Class:  {SafeClass(instance)}");
        log.AppendLine($"  Name:   \"{SafeName(instance)}\"");
        try
        {
            ulong parent = memory.Pointer(instance + GameLayout.Parent);
            log.AppendLine($"  Parent: 0x{parent:X} [{SafeClass(parent)}] \"{SafeName(parent)}\"");
        }
        catch { log.AppendLine("  Parent: (unreadable)"); }
        try
        {
            var kids = memory.Children(instance);
            log.AppendLine($"  Children ({kids.Length}):");
            for (int i = 0; i < Math.Min(kids.Length, 100); i++)
            {
                log.AppendLine($"    0x{kids[i]:X}  [{SafeClass(kids[i]),-20}] \"{SafeName(kids[i])}\"");
            }
            if (kids.Length > 100) log.AppendLine($"    ... {kids.Length - 100} more");
        }
        catch (Exception e) { log.AppendLine($"  Children: (error {e.Message})"); }
    }

    void FindAndDumpByName(ulong parent, string name)
    {
        if (parent == 0 || memory == null) return;
        try
        {
            ulong hit = memory.Find(parent, name);
            if (hit != 0) DumpInstanceNeighborhood($"Found by name: {name}", hit);
        }
        catch { }
    }

    void DumpToolDetails(ulong tool)
    {
        if (memory == null) return;
        log.AppendLine($"-- Tool detail @ 0x{tool:X} --");
        try
        {
            foreach (var child in memory.Children(tool))
            {
                string cls = SafeClass(child);
                string name = SafeName(child);
                log.AppendLine($"    0x{child:X}  [{cls,-20}] \"{name}\"");
                // Dive one level into any ModuleScript / LocalScript / RemoteEvent / Configuration children
                if (cls == "Configuration" || cls == "Folder" || cls == "Model")
                {
                    try
                    {
                        foreach (var grand in memory.Children(child))
                        {
                            log.AppendLine($"      0x{grand:X}  [{SafeClass(grand),-18}] \"{SafeName(grand)}\"");
                        }
                    }
                    catch { }
                }
            }
        }
        catch (Exception e) { log.AppendLine($"  (error {e.Message})"); }
    }

    void RawMemoryDump(string label, ulong addr, int size)
    {
        if (memory == null) return;
        log.AppendLine();
        log.AppendLine($"-- Raw @ 0x{addr:X} ({size} bytes) {label} --");
        if (addr == 0) { log.AppendLine("  (null address)"); return; }
        try
        {
            byte[] raw = memory.Bytes(addr, size);
            // Interpret as qwords and floats for convenience — useful for finding camera CFrame fields.
            for (int off = 0; off + 8 <= raw.Length; off += 8)
            {
                ulong q = BitConverter.ToUInt64(raw, off);
                float f1 = BitConverter.ToSingle(raw, off);
                float f2 = off + 4 <= raw.Length ? BitConverter.ToSingle(raw, off + 4) : 0f;
                string interp = "";
                if (q > 0x10000000 && q < 0x800000000000) interp = " ptr?";
                else if (q == 0) interp = " null";
                log.AppendLine($"   +0x{off:X3}  qword=0x{q:X16}  f=({f1,10:0.000}, {f2,10:0.000}){interp}");
            }
        }
        catch (Exception e) { log.AppendLine($"  (read failed: {e.Message})"); }
    }

    string SafeClass(ulong instance)
    {
        if (instance == 0 || memory == null) return "?";
        try { return memory.Class(instance); } catch { return "?"; }
    }

    string SafeName(ulong instance)
    {
        if (instance == 0 || memory == null) return "";
        try { return memory.Name(instance); } catch { return ""; }
    }

    void Line(int depth, string text)
    {
        for (int i = 0; i < depth; i++) log.Append("  ");
        log.AppendLine(text);
    }
}
