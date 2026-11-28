using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Jolt.LanguageServer;

internal static class StdioInput
{
    private static SafeFileHandle? _nativeInput;

    internal static Stream Open()
    {
        if (!OperatingSystem.IsWindows())
            return Console.OpenStandardInput();

        const int stdInput = -10;
        const int fileTypePipe = 3;
        var handle = GetStdHandle(stdInput);
        if (GetFileType(handle) != fileTypePipe)
            return Console.OpenStandardInput();

        using var mode = new SafeFileHandle(handle, ownsHandle: false);
        var input = new NamedPipeClientStream(PipeDirection.In, mode.IsAsync,
            new SafePipeHandle(handle, ownsHandle: false));
        // A queued read on the synchronous LSP pipe blocks libnode's native stdin
        // queries during pnpm restore. Give the embedded runtime its own EOF input.
        // Keep the replacement alive for the process, including Node's shutdown.
        var nativeInput = File.OpenHandle("NUL", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (!SetStdHandle(stdInput, nativeInput))
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError());
            nativeInput.Dispose();
            input.Dispose();
            throw error;
        }
        _nativeInput = nativeInput;
        return input;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetStdHandle(int kind);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetFileType(IntPtr handle);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetStdHandle(int kind, SafeFileHandle handle);
}
