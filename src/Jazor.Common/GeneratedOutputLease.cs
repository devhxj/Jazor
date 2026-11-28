using System.Runtime.InteropServices;

namespace Jazor.Common;

internal static class GeneratedOutputLease
{
    internal const string FileName = ".jolt-build.lock";

    internal static async Task<FileStream> OpenAsync(string output, FileAccess access, CancellationToken token)
    {
        var path = Path.Combine(output, FileName);
        var share = access == FileAccess.Read ? FileShare.Read : FileShare.None;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return File.Open(path, FileMode.OpenOrCreate, access, share); }
            // F5 与构建共享产物。只等待共享冲突，权限或磁盘错误应立即报告。
            catch (IOException error) when (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? (error.HResult & 0xffff) == 32
                : error.HResult is 11 or 35) // EWOULDBLOCK on Linux and macOS.
            {
                await Task.Delay(50, token).ConfigureAwait(false);
            }
        }
    }
}
