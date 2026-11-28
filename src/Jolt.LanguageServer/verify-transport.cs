#!/usr/bin/env dotnet run
#:exclude **/*.cs
#:include Transport.cs
#:include StdioInput.cs
#:property PublishAot=false
using System.Diagnostics;
using System.Text;
using Jolt.LanguageServer;

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var token = timeout.Token;
if (args is ["--pipe-reader"])
{
    using var input = StdioInput.Open();
    using var cancel = new CancellationTokenSource();
    var buffer = new byte[1];
    var pending = input.ReadAsync(buffer, cancel.Token);
    // 原管道等协议消息期间，内嵌运行时访问的标准输入必须立刻返回 EOF。
    using var native = Console.OpenStandardInput();
    if (native.ReadByte() != -1)
        throw new InvalidOperationException("Expected independent EOF on native stdin.");
    cancel.Cancel();
    try
    {
        await pending;
        throw new InvalidOperationException("Expected the pending pipe read to be cancelled.");
    }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
    Console.WriteLine("ready");
    if (await input.ReadAsync(buffer, token) != 1 || buffer[0] != 42 || await input.ReadAsync(buffer, token) != 0)
        throw new InvalidOperationException("Expected a resumed byte read, followed by EOF.");
    return;
}
const string message = "中文消息";
var small = Frame(message);
var large = Frame(new string('中', 5000));
var batch = small.Concat(small).Concat(large).ToArray();

await VerifyAsync(new CountingInput(batch), expectedReads: 3);
await VerifyAsync(new CountingInput(batch, maximumChunk: 1), expectedReads: batch.Length + 1);
await VerifyTruncationAsync("Content-Len"u8.ToArray());
await VerifyTruncationAsync("Content-Length: 14\r\n"u8.ToArray());
await VerifyTruncationAsync(small[..^1]);
if (OperatingSystem.IsWindows())
{
    using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--pipe-reader")
    {
        RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false,
    })!;
    try
    {
        if (await child.StandardOutput.ReadLineAsync(token) != "ready")
            throw new InvalidOperationException("The redirected pipe did not resume after cancellation.");
        child.StandardInput.BaseStream.WriteByte(42);
        child.StandardInput.Close();
        await child.WaitForExitAsync(token);
        if (child.ExitCode != 0)
            throw new InvalidOperationException($"Pipe reader exited with {child.ExitCode}.");
    }
    finally
    {
        if (!child.HasExited)
        {
            child.Kill();
            await child.WaitForExitAsync();
        }
    }
    Console.WriteLine("Verified independent native stdin, Windows pipe cancellation, resumed reads and disconnect.");
}
Console.WriteLine("Verified UTF-8, coalesced frames, byte fragmentation and EOF. Batch input reads: 3; byte-fragmented input reads: " + (batch.Length + 1) + ".");

async Task VerifyAsync(CountingInput stream, int expectedReads)
{
    using (stream)
    {
        var transport = new Transport(stream, Stream.Null);
        foreach (var expected in new[] { message, message, new string('中', 5000) })
            if ((await transport.ReadAsync(token))?.GetProperty("message").GetString() != expected)
                throw new InvalidOperationException("The frame body was corrupted.");
        if (await transport.ReadAsync(token) is not null || stream.Reads != expectedReads)
            throw new InvalidOperationException($"Expected EOF after {expectedReads} reads, saw {stream.Reads} reads.");
    }
}

async Task VerifyTruncationAsync(byte[] bytes)
{
    using var input = new CountingInput(bytes);
    try
    {
        await new Transport(input, Stream.Null).ReadAsync(token);
    }
    catch (EndOfStreamException)
    {
        return;
    }
    throw new InvalidOperationException("A truncated frame must raise EndOfStreamException.");
}

static byte[] Frame(string message)
{
    var body = Encoding.UTF8.GetBytes("{\"message\":\"" + message + "\"}");
    return Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n").Concat(body).ToArray();
}

sealed class CountingInput(byte[] contents, int maximumChunk = int.MaxValue) : MemoryStream(contents)
{
    public int Reads { get; private set; }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Reads++;
        return base.ReadAsync(buffer[..Math.Min(buffer.Length, maximumChunk)], cancellationToken);
    }
}
