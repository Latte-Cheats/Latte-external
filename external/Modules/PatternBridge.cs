using System;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace Latte.Modules;

// Shared-memory pattern delivery. C# writes a fixed-size binary blob into a named section
// (`Local\latte-core-patterns-v1`), the DLL reads it in `hook_install` and uses it in place of hardcoded
// seed sigs. Fixed-size record layout (no serialization library needed on the C++ side).
//
// Layout:
//   +0x0000  uint32 magic   = 'LPT1'
//   +0x0004  uint32 version = 1
//   +0x0008  uint32 patternCount
//   +0x000C  uint32 reserved
//   +0x0010  PatternRecord records[64]
//
// struct PatternRecord {
//   uint32 classId;       // 0=raycast-impl, 1=raycast-bind, 2=weapon-fire
//   uint32 byteCount;     // <= 48
//   int32  score;
//   uint32 reserved;
//   uint8  bytes[48];
//   uint8  mask[48];
//   char   tag[32];       // zero-terminated
// }
// sizeof(PatternRecord) = 144
// total = 16 + 64*144 = 9232 bytes
internal static class PatternBridge
{
    internal const string MapName = "Local\\latte-core-patterns-v1";
    const uint Magic = 0x3154504C;  // 'LPT1' little-endian
    const uint Version = 1;
    const int MaxPatterns = 64;
    const int MaxPatternBytes = 48;
    const int TagLen = 32;
    const int RecordSize = 4 + 4 + 4 + 4 + MaxPatternBytes + MaxPatternBytes + TagLen;  // 144
    const int HeaderSize = 16;
    const int TotalSize = HeaderSize + MaxPatterns * RecordSize;

    internal enum PatternClass : uint { RaycastImpl = 0, RaycastBinding = 1, WeaponFire = 2 }

    static MemoryMappedFile? section;

    internal static bool Publish(PatternFeed feed)
    {
        try
        {
            section ??= MemoryMappedFile.CreateOrOpen(MapName, TotalSize, MemoryMappedFileAccess.ReadWrite);
            using var view = section.CreateViewAccessor(0, TotalSize);

            var buf = new byte[TotalSize];
            BitConverter.GetBytes(Magic).CopyTo(buf, 0);
            BitConverter.GetBytes(Version).CopyTo(buf, 4);
            BitConverter.GetBytes((uint)0).CopyTo(buf, 8);     // patternCount filled in below
            BitConverter.GetBytes((uint)0).CopyTo(buf, 12);

            int idx = 0;
            idx = WriteClass(buf, idx, feed.Raycast,        PatternClass.RaycastImpl);
            idx = WriteClass(buf, idx, feed.RaycastBinding, PatternClass.RaycastBinding);
            idx = WriteClass(buf, idx, feed.WeaponFire,     PatternClass.WeaponFire);

            BitConverter.GetBytes((uint)idx).CopyTo(buf, 8);
            view.WriteArray(0, buf, 0, TotalSize);
            return true;
        }
        catch { return false; }
    }

    static int WriteClass(byte[] buf, int idx, PatternFeed.PatternEntry[] entries, PatternClass cls)
    {
        foreach (var e in entries)
        {
            if (idx >= MaxPatterns) break;
            var (bytes, mask) = ParseEither(e.Bytes, e.Mask);
            if (bytes.Length == 0 || bytes.Length > MaxPatternBytes) continue;

            int off = HeaderSize + idx * RecordSize;
            BitConverter.GetBytes((uint)cls).CopyTo(buf, off + 0);
            BitConverter.GetBytes((uint)bytes.Length).CopyTo(buf, off + 4);
            BitConverter.GetBytes(e.Score).CopyTo(buf, off + 8);
            // Reserved at off+12
            Array.Copy(bytes, 0, buf, off + 16, bytes.Length);
            for (int i = 0; i < mask.Length && i < MaxPatternBytes; i++) buf[off + 16 + MaxPatternBytes + i] = (byte)mask[i];

            byte[] tagBytes = Encoding.ASCII.GetBytes(e.Tag ?? "");
            int tagCopy = Math.Min(tagBytes.Length, TagLen - 1);
            Array.Copy(tagBytes, 0, buf, off + 16 + MaxPatternBytes + MaxPatternBytes, tagCopy);
            buf[off + 16 + MaxPatternBytes + MaxPatternBytes + tagCopy] = 0;
            idx++;
        }
        return idx;
    }

    // Accept both "48 89 5C 24 ??" syntax and raw \xNN sequences plus a separate mask string.
    static (byte[] bytes, string mask) ParseEither(string bytesField, string maskField)
    {
        if (string.IsNullOrEmpty(bytesField)) return (Array.Empty<byte>(), "");
        if (bytesField.Contains(' '))
        {
            // Space-separated hex with ?? wildcards; mask is implicit.
            return PatternFeed.Parse(bytesField);
        }

        // Raw "\xNN\xNN..." form with an explicit mask field.
        var list = new System.Collections.Generic.List<byte>();
        int i = 0;
        while (i < bytesField.Length)
        {
            if (bytesField[i] == '\\' && i + 3 < bytesField.Length && (bytesField[i + 1] == 'x' || bytesField[i + 1] == 'X'))
            {
                list.Add(Convert.ToByte(bytesField.Substring(i + 2, 2), 16));
                i += 4;
            }
            else i++;
        }
        return (list.ToArray(), maskField ?? "");
    }
}
