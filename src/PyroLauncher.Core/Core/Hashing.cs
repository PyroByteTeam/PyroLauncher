using System.IO;
using System.Security.Cryptography;

namespace PyroLauncher.Core;

public static class Hashing
{
    public static string Sha1File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA1.HashData(fs));
    }

    public static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(fs));
    }

    public static string Sha512File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA512.HashData(fs));
    }

    /// <summary>
    /// CurseForge file fingerprint: MurmurHash2 (seed 1) over the file with whitespace bytes removed.
    /// Reads the file twice: first to count the non-whitespace bytes (the hash is seeded with that length), then to hash them.
    /// </summary>
    public static uint CurseForgeFingerprint(string path)
    {
        const uint m = 0x5bd1e995;
        const int r = 24;
        var buf = new byte[64 * 1024];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);

        long len = 0;
        int n;
        while ((n = fs.Read(buf, 0, buf.Length)) > 0)
            for (int i = 0; i < n; i++)
                if (!IsWhitespace(buf[i])) len++;

        fs.Position = 0;
        unchecked
        {
            uint h = 1u ^ (uint)len;
            uint k = 0;
            int fill = 0;
            while ((n = fs.Read(buf, 0, buf.Length)) > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    var b = buf[i];
                    if (IsWhitespace(b)) continue;
                    k |= (uint)b << (8 * fill);
                    if (++fill < 4) continue;
                    k *= m; k ^= k >> r; k *= m;
                    h *= m; h ^= k;
                    k = 0;
                    fill = 0;
                }
            }
            // MurmurHash2 tail: the 1-3 leftover bytes, combined little-endian.
            if (fill > 0) { h ^= k; h *= m; }
            h ^= h >> 13; h *= m; h ^= h >> 15;
            return h;
        }
    }

    private static bool IsWhitespace(byte b) => b is 9 or 10 or 13 or 32;
}
