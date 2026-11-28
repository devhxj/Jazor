using System.Buffers;
using System.Text;

namespace Jazor.Emit;

/// <summary>Publishes one project file without exposing partial content or touching unchanged files.</summary>
internal static class ProjectFileWriter
{
    public static bool Write(string path, string content)
    {
        var utf8 = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetByteCount(content));
        try
        {
            var length = Encoding.UTF8.GetBytes(content, utf8);
            return Write(path, utf8.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(utf8);
        }
    }

    public static bool Write(string path, ReadOnlySpan<byte> content)
    {
        if (File.Exists(path))
        {
            try
            {
                if (HasSameBytes(path, content))
                    return false;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A directory can permit atomic replacement even when the old file cannot be read.
            }
        }

        if (Directory.Exists(path))
            throw new IOException($"Output target is a directory, not a file: '{path}'.");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".jazor-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporary, content);
            // A watcher or SSR worker must observe a complete file even during an incremental build.
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
            throw;
        }
    }

    private static bool HasSameBytes(string path, ReadOnlySpan<byte> expected)
    {
        // 清单哈希描述磁盘字节。解码为文本会把 BOM 或 UTF-16 输出误判为未变。
        using var file = File.OpenRead(path);
        if (file.Length != expected.Length)
            return false;
        Span<byte> buffer = stackalloc byte[8192];
        while (!expected.IsEmpty)
        {
            var count = file.Read(buffer[..Math.Min(buffer.Length, expected.Length)]);
            if (count == 0 || !expected[..count].SequenceEqual(buffer[..count]))
                return false;
            expected = expected[count..];
        }
        return true;
    }
}
