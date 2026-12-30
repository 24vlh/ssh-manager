using System.Diagnostics;
using System.Net.Sockets;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>The agent that somebody used before. A real ssh-agent stands for the one of Windows, which speaks the same language.</summary>
public sealed class OtherAgentTests : Samples
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static (int Code, string Said) Run(string address, string tool, params string[] words)
    {
        var start = new ProcessStartInfo(tool, words) { RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["SSH_AUTH_SOCK"] = address;
        using var run = Process.Start(start)!;
        var wrong = run.StandardError.ReadToEndAsync();
        string said = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        return (run.ExitCode, said + wrong.Result);
    }

    private static async Task<Stream> Connect(string address)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(address), Stop);
        return new NetworkStream(socket, true);
    }

    [Fact]
    public async Task Only_the_named_key_leaves_a_real_agent()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("The agent of Windows is tried in the test computer."); return; }
        string address = File("other.sock");
        using var agent = Process.Start(new ProcessStartInfo("ssh-agent", ["-D", "-a", address]) { RedirectStandardOutput = true })!;
        try
        {
            for (int i = 0; i < 100 && !IO.Exists(address); i++) await Task.Delay(50, Stop);
            using PrivateKey home = PrivateKey.NewEd25519(), old = Made.Rsa(3072), work = PrivateKey.NewEcdsa();
            foreach (var (key, name) in new[] { (home, "home"), (old, "old one"), (work, "work") })
            {
                string path = File(name);
                using (var file = KeyFile.Write(key, name, null)) IO.WriteAllBytes(path, file.Bytes.ToArray());
                IO.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                var (code, said) = Run(address, "ssh-add", path);
                Assert.True(code == 0, said);
            }
            await using (var there = await Connect(address))
            {
                Assert.Equal([(home.Public, "home"), (old.Public, "old one"), (work.Public, "work")], await OtherAgent.Keys(there, Stop));
                Assert.True(await OtherAgent.Remove(there, old.Public, Stop));
                // It is gone, so a second time takes nothing out.
                Assert.False(await OtherAgent.Remove(there, old.Public, Stop));
                Assert.Equal(["home", "work"], (await OtherAgent.Keys(there, Stop)).Select(one => one.Comment));
            }
            string left = Run(address, "ssh-add", "-l").Said;
            Assert.Contains(home.Public.Fingerprint, left);
            Assert.Contains(work.Public.Fingerprint, left);
            Assert.DoesNotContain(old.Public.Fingerprint, left);
            Run(address, "ssh-add", "-D");
            await using var empty = await Connect(address);
            Assert.Empty(await OtherAgent.Keys(empty, Stop));
        }
        finally
        {
            agent.Kill();
            await agent.WaitForExitAsync(CancellationToken.None);
        }
    }

    /// <summary>Another program can stand behind that name. Whatever it says, the window goes on, and nothing counts as done.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("0000")]
    [InlineData("00000000")]
    [InlineData("7fffffff0c")]
    [InlineData("0000000105")]
    [InlineData("000000050c00000001")]
    [InlineData("000000090c0000000100000040")]
    [InlineData("000000050cffffffff")]
    public async Task A_strange_answer_is_no_answer(string answer)
    {
        using var stream = new Said(Convert.FromHexString(answer));
        Assert.Equal(Reason.NoAnswer, (await Assert.ThrowsAsync<Problem>(() => OtherAgent.Keys(stream, Stop))).Reason);
    }

    [Fact]
    public async Task A_refusal_and_a_silence_take_nothing_out()
    {
        using var key = PrivateKey.NewEd25519();
        using var no = new Said([0, 0, 0, 1, 5]);
        Assert.False(await OtherAgent.Remove(no, key.Public, Stop));
        // Remove one identity, and which.
        Assert.Equal([0, 0, 0, (byte)(5 + key.Public.Blob.Length), 18, 0, 0, 0, (byte)key.Public.Blob.Length, .. key.Public.Blob], no.Asked.ToArray());

        using var silent = new Said(null);
        var asked = OtherAgent.Keys(silent, Stop);
        Assert.Equal(Reason.NoAnswer, (await Assert.ThrowsAsync<Problem>(() => asked.WaitAsync(TimeSpan.FromSeconds(30), Stop))).Reason);
        // Whoever stops it gets the stop and no story about the agent.
        using var stop = new CancellationTokenSource();
        var stopped = OtherAgent.Keys(silent, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);
    }

    /// <summary>An agent that has one answer, or none at all.</summary>
    private sealed class Said(byte[]? answer) : Stream
    {
        private readonly MemoryStream from = new(answer ?? []);
        public MemoryStream Asked { get; } = new();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (answer is null) await Task.Delay(Timeout.Infinite, cancellationToken);
            return await from.ReadAsync(buffer, cancellationToken);
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => Asked.WriteAsync(buffer, cancellationToken);
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
