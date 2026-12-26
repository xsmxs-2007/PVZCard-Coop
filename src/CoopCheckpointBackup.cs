#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PVZCard.Coop;

internal static class CoopCheckpointBackup
{
    // The shared transport has a 4 MiB frame limit. Leave room for JSON encoding.
    internal const int MaxPayload = 3 * 1024 * 1024;
    internal const int MaxNativeBytes = 8 * 1024 * 1024;

    internal static string? Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length == 0 || file.Length > MaxNativeBytes) return null;
        using var compressed = new MemoryStream();
        using (var zip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            file.CopyTo(zip);
        if ((compressed.Length + 2) / 3 * 4 > MaxPayload) return null;
        return Convert.ToBase64String(compressed.GetBuffer(), 0, (int)compressed.Length);
    }

    internal static string? Decode(string? payload)
    {
        if (string.IsNullOrEmpty(payload) || payload.Length > MaxPayload) return null;
        using var compressed = new MemoryStream(Convert.FromBase64String(payload));
        using var zip = new GZipStream(compressed, CompressionMode.Decompress);
        using var native = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        int read;
        while ((read = zip.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (native.Length + read > MaxNativeBytes) return null;
            native.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(native.GetBuffer(), 0, (int)native.Length).TrimStart('\uFEFF');
    }
}
