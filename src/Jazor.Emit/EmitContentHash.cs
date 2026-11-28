using System.Buffers;
using System.Security.Cryptography;
using System.Text;

namespace Jazor.Emit;

internal static class EmitContentHash
{
    public static string ComputeFile(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(file, digest);
        return Convert.ToHexStringLower(digest);
    }

    public static string Compute(string content)
    {
        // Catalogs can embed large modules and maps. Reuse the UTF-8 buffer
        // so payload size doesn't drive GC pressure during verification.
        var utf8 = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetByteCount(content));
        try
        {
            var count = Encoding.UTF8.GetBytes(content, utf8);
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(utf8.AsSpan(0, count), digest);
            return Convert.ToHexStringLower(digest);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(utf8);
        }
    }
}
