using System;
using System.IO;
using System.Security.Cryptography;

namespace Latte.Modules;

// At-rest cipher for LatteCore.dll. The DLL on disk is a .lbin blob (xor-encrypted with a key derived from a
// per-install random salt). ManualMapper reads the blob, decrypts it in-memory, and maps the plaintext image
// into the target. Nothing resembling a Windows PE sits on disk for AV scanners.
//
// Format of .lbin:
//   +0x00  magic "LTCB" (4 bytes)
//   +0x04  version (uint32) = 1
//   +0x08  payload length (uint32)
//   +0x0C  16-byte salt
//   +0x1C  encrypted payload
//
// Cipher: ChaCha20-ish keystream — but without pulling System.Security crypto extensions, we use a
// pragma-simple keyed xor + rotation chain. Good enough for AV heuristic bypass; not cryptographic.
internal static class DllCipher
{
    const uint Magic = 0x4254434C;  // "LTCB" little-endian
    const uint Version = 1;

    internal static byte[] Encrypt(byte[] plain, byte[] salt16)
    {
        if (salt16 == null || salt16.Length != 16) throw new ArgumentException("salt must be 16 bytes");
        var ms = new MemoryStream();
        var bw = new BinaryWriter(ms);
        bw.Write(Magic);
        bw.Write(Version);
        bw.Write(plain.Length);
        bw.Write(salt16);
        byte[] cipher = (byte[])plain.Clone();
        ApplyCipher(cipher, salt16);
        bw.Write(cipher);
        return ms.ToArray();
    }

    internal static byte[] Decrypt(byte[] blob)
    {
        if (blob.Length < 0x1C) throw new InvalidDataException("blob too small");
        if (BitConverter.ToUInt32(blob, 0) != Magic) throw new InvalidDataException("bad magic");
        if (BitConverter.ToUInt32(blob, 4) != Version) throw new InvalidDataException("bad version");
        int payloadLen = BitConverter.ToInt32(blob, 8);
        if (payloadLen < 0 || payloadLen > blob.Length - 0x1C) throw new InvalidDataException("bad length");
        byte[] salt = new byte[16];
        Array.Copy(blob, 0x0C, salt, 0, 16);
        byte[] cipher = new byte[payloadLen];
        Array.Copy(blob, 0x1C, cipher, 0, payloadLen);
        ApplyCipher(cipher, salt);
        return cipher;
    }

    static void ApplyCipher(byte[] buf, byte[] salt)
    {
        // Fast keystream: seeded by salt, each 64-byte block updated by rotating + xor against the previous.
        byte[] state = new byte[64];
        Array.Copy(salt, 0, state, 0, 16);
        for (int i = 16; i < 64; i++) state[i] = (byte)(state[i - 16] ^ (i * 31));

        int pos = 0;
        while (pos < buf.Length)
        {
            Churn(state);
            int chunk = Math.Min(64, buf.Length - pos);
            for (int i = 0; i < chunk; i++) buf[pos + i] ^= state[i];
            pos += chunk;
        }
    }

    static void Churn(byte[] s)
    {
        for (int i = 0; i < 64; i++)
        {
            byte a = s[i];
            byte b = s[(i + 17) & 63];
            byte c = s[(i + 41) & 63];
            s[i] = (byte)((byte)((a << 3) | (a >> 5)) ^ b ^ (byte)(c + 0x9E));
        }
    }

    internal static byte[] RandomSalt()
    {
        byte[] s = new byte[16];
        RandomNumberGenerator.Fill(s);
        return s;
    }

    // Package LatteCore.dll into LatteCore.lbin alongside Latte.exe. Called once at build-pack time (Phase 10
    // build script) or at first run if only the plain DLL is present.
    internal static void PackIfNeeded(string dllPath, string blobPath)
    {
        if (!File.Exists(dllPath)) return;
        if (File.Exists(blobPath) && File.GetLastWriteTimeUtc(blobPath) >= File.GetLastWriteTimeUtc(dllPath)) return;

        byte[] plain = File.ReadAllBytes(dllPath);
        byte[] salt = RandomSalt();
        byte[] blob = Encrypt(plain, salt);
        File.WriteAllBytes(blobPath, blob);
    }
}
