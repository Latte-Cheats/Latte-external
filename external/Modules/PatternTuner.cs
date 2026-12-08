using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Latte.Modules;

// Signature tuner for LatteCore's raycast hook. Attaches to a running RobloxPlayerBeta, locates the raycast
// C++ functions by walking string xrefs, and emits `patterns.json` for the DLL and PatternFeed to consume.
//
// Approach (no debugger required):
//   1. Open RobloxPlayerBeta, read its PE sections (.text, .rdata).
//   2. Find ASCII strings in .rdata matching raycast-related tokens:
//        "Raycast", "WorldRoot", "RaycastParams", "RaycastResult", "BasePart::Raycast"
//   3. For each hit, scan .text for RIP-relative LEA / MOV instructions whose disp32 lands on the string.
//   4. Each xref address sits inside a function — walk backwards until we hit a function prologue signature
//      (common: 48 89 5C 24 ??, 40 55, 48 83 EC ??, etc.), capturing the function entry.
//   5. Extract the first N bytes of that function as a pattern, wildcarding bytes that look like immediates
//      (disp32 operands inside LEA/MOV/CALL, imm32 inside SUB RSP).
//   6. Rank candidates by heuristic score, output top few per pattern class.
//
// Produces: `patterns.json` matching PatternFeed schema. Latte-side can hot-reload this and push it to the
// injected DLL via the extended control channel (Phase 9's planned extension).
internal static class PatternTuner
{
    const uint PROCESS_QUERY_INFORMATION = 0x0400;
    const uint PROCESS_VM_READ = 0x0010;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadProcessMemory(IntPtr p, IntPtr addr, byte[] buf, ulong size, out ulong read);

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool EnumProcessModulesEx(IntPtr p, [Out] IntPtr[] modules, uint cb, out uint cbNeeded, uint flag);

    [DllImport("psapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetModuleFileNameExW(IntPtr p, IntPtr module, StringBuilder name, uint size);

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool GetModuleInformation(IntPtr p, IntPtr module, out MODULEINFO info, uint size);

    [StructLayout(LayoutKind.Sequential)]
    struct MODULEINFO { public IntPtr BaseOfDll; public uint SizeOfImage; public IntPtr EntryPoint; }

    internal sealed record Candidate(string Tag, string Bytes, string Mask, int Score, ulong Address);

    internal sealed record TunerResult(
        bool Success, string? Error, string? BuildHash,
        Candidate[] Raycast, Candidate[] RaycastBinding, Candidate[] WeaponFire);

    internal static TunerResult Run(int robloxPid)
    {
        IntPtr proc = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, (uint)robloxPid);
        if (proc == IntPtr.Zero)
            return new(false, "OpenProcess failed: " + Marshal.GetLastWin32Error(), null,
                       Array.Empty<Candidate>(), Array.Empty<Candidate>(), Array.Empty<Candidate>());
        try
        {
            if (!FindMainModule(proc, out IntPtr baseAddr, out uint sizeOfImage, out string imagePath))
                return new(false, "main module not found", null,
                           Array.Empty<Candidate>(), Array.Empty<Candidate>(), Array.Empty<Candidate>());

            byte[] image = new byte[sizeOfImage];
            if (!ReadProcessMemory(proc, baseAddr, image, sizeOfImage, out _))
                return new(false, "RPM image failed: " + Marshal.GetLastWin32Error(), null,
                           Array.Empty<Candidate>(), Array.Empty<Candidate>(), Array.Empty<Candidate>());

            if (!GetSection(image, ".text", out int textOff, out int textSize) ||
                !GetSection(image, ".rdata", out int rdataOff, out int rdataSize))
                return new(false, "section lookup failed", null,
                           Array.Empty<Candidate>(), Array.Empty<Candidate>(), Array.Empty<Candidate>());

            var raycastStrings = FindAsciiStrings(image, rdataOff, rdataSize, new[]
            {
                "Raycast", "RaycastParams", "RaycastResult",
                "WorldRoot", "WorldRoot::Raycast", "BasePart::Raycast",
                "spherecast", "RaycastFilter",
            });

            var fireStrings = FindAsciiStrings(image, rdataOff, rdataSize, new[]
            {
                "Fire", "RemoteEvent", "FireServer", "weaponFire",
            });

            var raycastCandidates = BuildCandidatesForStrings(image, (ulong)(long)baseAddr, textOff, textSize,
                raycastStrings, "raycast");
            var fireCandidates = BuildCandidatesForStrings(image, (ulong)(long)baseAddr, textOff, textSize,
                fireStrings, "weapon-fire");

            // Top-N per class, deduped by address.
            Candidate[] top(IEnumerable<Candidate> src) =>
                src.GroupBy(c => c.Address).Select(g => g.OrderByDescending(x => x.Score).First())
                   .OrderByDescending(c => c.Score).Take(5).ToArray();

            var raycastTop = top(raycastCandidates.Where(c => c.Tag.Contains("impl")));
            var bindingTop = top(raycastCandidates.Where(c => c.Tag.Contains("bind")));
            if (bindingTop.Length == 0) bindingTop = top(raycastCandidates);
            var fireTop = top(fireCandidates);

            string buildHash = "";
            try { buildHash = PatternFeed.HashFile(imagePath); } catch { }

            return new(true, null, buildHash, raycastTop, bindingTop, fireTop);
        }
        finally { CloseHandle(proc); }
    }

    static bool FindMainModule(IntPtr proc, out IntPtr baseAddr, out uint sizeOfImage, out string imagePath)
    {
        baseAddr = IntPtr.Zero; sizeOfImage = 0; imagePath = "";
        IntPtr[] mods = new IntPtr[1024];
        if (!EnumProcessModulesEx(proc, mods, (uint)(mods.Length * IntPtr.Size), out uint cb, 0x03)) return false;
        int count = (int)(cb / IntPtr.Size);
        for (int i = 0; i < count; i++)
        {
            var name = new StringBuilder(260);
            GetModuleFileNameExW(proc, mods[i], name, (uint)name.Capacity);
            string path = name.ToString();
            if (path.EndsWith("RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase))
            {
                if (!GetModuleInformation(proc, mods[i], out MODULEINFO mi, (uint)Marshal.SizeOf<MODULEINFO>()))
                    return false;
                baseAddr = mi.BaseOfDll;
                sizeOfImage = mi.SizeOfImage;
                imagePath = path;
                return true;
            }
        }
        return false;
    }

    static bool GetSection(byte[] image, string name, out int offset, out int size)
    {
        offset = 0; size = 0;
        if (image.Length < 0x400) return false;
        int ntOff = BitConverter.ToInt32(image, 0x3C);
        if (ntOff + 0x200 > image.Length) return false;
        ushort numSections = BitConverter.ToUInt16(image, ntOff + 6);
        ushort sizeOfOpt = BitConverter.ToUInt16(image, ntOff + 20);
        int secStart = ntOff + 24 + sizeOfOpt;
        for (int i = 0; i < numSections; i++)
        {
            int so = secStart + i * 40;
            string sec = Encoding.ASCII.GetString(image, so, 8).TrimEnd('\0');
            if (sec == name)
            {
                offset = (int)BitConverter.ToUInt32(image, so + 12);  // VirtualAddress (offset into mapped image)
                size = (int)BitConverter.ToUInt32(image, so + 8);     // VirtualSize
                return true;
            }
        }
        return false;
    }

    // Find offsets of ASCII strings in a slice that match any token. Returns the RVA of each match.
    static List<(int rva, string match)> FindAsciiStrings(byte[] image, int off, int size, string[] tokens)
    {
        var hits = new List<(int, string)>();
        int end = Math.Min(off + size, image.Length);
        for (int i = off; i < end - 4; i++)
        {
            if (image[i] < 0x20 || image[i] > 0x7E) continue;
            int strEnd = i;
            while (strEnd < end && image[strEnd] >= 0x20 && image[strEnd] <= 0x7E) strEnd++;
            if (strEnd - i < 4) { i = strEnd; continue; }
            string s = Encoding.ASCII.GetString(image, i, strEnd - i);
            foreach (var tok in tokens)
            {
                if (s.Contains(tok, StringComparison.Ordinal)) { hits.Add((i, tok)); break; }
            }
            i = strEnd;
        }
        return hits;
    }

    // For each string RVA, scan .text for RIP-relative references to it. Walk backward from each xref to the
    // enclosing function prologue, then emit a wildcarded pattern for that prologue.
    static List<Candidate> BuildCandidatesForStrings(byte[] image, ulong imageBase, int textOff, int textSize,
                                                    List<(int rva, string match)> hits, string classTag)
    {
        var results = new List<Candidate>();
        if (hits.Count == 0) return results;

        int textEnd = Math.Min(textOff + textSize, image.Length);
        foreach (var (strRva, tok) in hits)
        {
            // RIP-relative scan: at position p in .text, a 4-byte disp32 at p+3 (for most LEA forms) points to
            // p + 7 + disp32. We want that == strRva.
            for (int p = textOff; p + 7 < textEnd; p++)
            {
                // Common LEA encoding: 48 8D ?? disp32
                if (image[p] != 0x48) continue;
                if (image[p + 1] != 0x8D) continue;
                // ModRM mod=00 rm=101 ⇒ RIP-relative. (modrm & 0xC7) == 0x05 catches lea <reg>, [rip+disp]
                byte modrm = image[p + 2];
                if ((modrm & 0xC7) != 0x05) continue;
                int disp = BitConverter.ToInt32(image, p + 3);
                long targetRva = (long)p + 7 + disp;
                if (targetRva != strRva) continue;

                int fnStart = FindFunctionStart(image, p, textOff);
                if (fnStart <= 0) continue;

                var cand = EmitCandidate(image, fnStart, classTag, tok, imageBase);
                if (cand != null) results.Add(cand);
            }
        }
        return results;
    }

    // Walk backward from an xref looking for a function prologue. Heuristics:
    //   - 0xCC padding (INT3) before a function start
    //   - Common prologues: 48 89 5C 24 ??, 40 55, 48 83 EC ??, 40 53
    //   - Bounded search — don't walk past 1024 bytes.
    static int FindFunctionStart(byte[] image, int xrefPos, int textOff)
    {
        int limit = Math.Max(textOff, xrefPos - 1024);
        for (int i = xrefPos - 1; i > limit; i--)
        {
            // INT3 padding before next instruction = likely function boundary.
            if (image[i] == 0xCC)
            {
                int j = i + 1;
                while (j < image.Length && image[j] == 0xCC) j++;
                return j;
            }
            if (i + 4 < image.Length)
            {
                // 48 89 5C 24 ??  (mov [rsp+??], rbx — common frame saver)
                if (image[i] == 0x48 && image[i + 1] == 0x89 && image[i + 2] == 0x5C && image[i + 3] == 0x24)
                    return i;
                // 40 55  (push rbp)
                if (image[i] == 0x40 && image[i + 1] == 0x55) return i;
                // 40 53  (push rbx)
                if (image[i] == 0x40 && image[i + 1] == 0x53) return i;
                // 48 83 EC ??  (sub rsp, imm8)
                if (image[i] == 0x48 && image[i + 1] == 0x83 && image[i + 2] == 0xEC) return i;
            }
        }
        return 0;
    }

    // Emit a pattern from the first 24 bytes of a function. Wildcards: disp32 inside LEA/MOV/CALL, imm32 in
    // SUB RSP, imm8 in SUB RSP imm8.
    static Candidate? EmitCandidate(byte[] image, int fnStart, string classTag, string strMatch, ulong imageBase)
    {
        const int LEN = 24;
        if (fnStart + LEN > image.Length) return null;

        var bytes = new StringBuilder();
        var mask = new StringBuilder();
        int i = 0;
        int score = 50;
        while (i < LEN)
        {
            int instrLen = DecodeInstrLen(image, fnStart + i, out int wildcardStart, out int wildcardLen);
            if (instrLen <= 0 || i + instrLen > LEN) break;
            for (int k = 0; k < instrLen; k++)
            {
                bool wild = wildcardStart >= 0 && k >= wildcardStart && k < wildcardStart + wildcardLen;
                bytes.Append($"\\x{image[fnStart + i + k]:X2}");
                mask.Append(wild ? '?' : 'x');
            }
            i += instrLen;
        }

        // Score boost: string match is strong signal for raycast impl specifically.
        if (strMatch.Contains("Raycast")) score += 20;
        if (strMatch.Contains("WorldRoot")) score += 10;
        if (strMatch.Contains("BasePart")) score += 10;

        string tag = classTag + "-via-" + strMatch.Replace(":", "_");
        if (classTag == "raycast") tag = (strMatch.Contains("::") ? "raycast-impl-" : "raycast-bind-") + strMatch.Replace(":", "_");

        return new Candidate(tag, bytes.ToString(), mask.ToString(), score, imageBase + (ulong)fnStart);
    }

    // Minimal x64 length decoder for the common prologue instructions we expect. Not a full disassembler —
    // just enough to walk 24 bytes of a function prologue reliably.
    static int DecodeInstrLen(byte[] image, int off, out int wildcardStart, out int wildcardLen)
    {
        wildcardStart = -1; wildcardLen = 0;
        if (off >= image.Length) return 0;
        byte b0 = image[off];
        byte b1 = off + 1 < image.Length ? image[off + 1] : (byte)0;
        byte b2 = off + 2 < image.Length ? image[off + 2] : (byte)0;

        // REX-prefixed forms (0x40..0x4F).
        if ((b0 & 0xF0) == 0x40)
        {
            // 48 89 /r  mov r/m64, r64 — 3 bytes for reg direct, 4 for [rsp+imm8] form
            if (b1 == 0x89 && b2 == 0x5C) return 5;     // 48 89 5C 24 ??
            if (b1 == 0x89 && b2 == 0x6C) return 5;
            if (b1 == 0x89 && b2 == 0x74) return 5;
            if (b1 == 0x89 && b2 == 0x7C) return 5;
            if (b1 == 0x83 && b2 == 0xEC) { wildcardStart = 3; wildcardLen = 1; return 4; }  // sub rsp, imm8
            if (b1 == 0x81 && b2 == 0xEC) { wildcardStart = 3; wildcardLen = 4; return 7; }  // sub rsp, imm32
            if (b1 == 0x8B)  return 3;                  // mov r64, r/m64 (register)
            if (b1 == 0x8D) {                            // lea rX, [rip+disp]
                byte modrm = b2;
                if ((modrm & 0xC7) == 0x05) { wildcardStart = 3; wildcardLen = 4; return 7; }
                return 3;
            }
            // Single byte push/pop
            if (b1 >= 0x50 && b1 <= 0x5F) return 2;
            return 2;
        }

        // Single byte push/pop
        if (b0 >= 0x50 && b0 <= 0x5F) return 1;
        // Int3 padding — shouldn't appear inside function prologue but treat as 1-byte.
        if (b0 == 0xCC) return 1;
        // Call rel32 — rare in prologue but possible for stack check
        if (b0 == 0xE8) { wildcardStart = 1; wildcardLen = 4; return 5; }
        // Default: 1-byte opcode (coarse; prologue path rarely hits this).
        return 1;
    }

    internal static void WriteToFeed(TunerResult r, string path)
    {
        var feed = new PatternFeed
        {
            RobloxBuildHash = r.BuildHash,
            LastUpdated = DateTime.UtcNow.ToString("o"),
            Raycast = r.Raycast.Select(ToEntry).ToArray(),
            RaycastBinding = r.RaycastBinding.Select(ToEntry).ToArray(),
            WeaponFire = r.WeaponFire.Select(ToEntry).ToArray(),
        };
        PatternFeed.Save(feed, path);
    }

    static PatternFeed.PatternEntry ToEntry(Candidate c) => new()
    {
        Tag = c.Tag,
        Bytes = c.Bytes,
        Mask = c.Mask,
        Score = c.Score,
    };
}
