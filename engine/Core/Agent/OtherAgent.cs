using System.Buffers.Binary;

namespace SshManager;

/// <summary>Another SSH agent of the person, for example the one of Windows. It keeps a key that it got once, also while the vault is locked. Here somebody sees what it holds and takes it out again. Nothing is ever put in.</summary>
public static class OtherAgent
{
    private const int MostAnswer = 1 << 20;
    /// <summary>An agent answers at once. One that hangs may not hold up the window.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>The public halves of its keys. One of a kind that nobody here knows is left out.</summary>
    public static async Task<IReadOnlyList<(PublicKey Key, string Comment)>> Keys(Stream stream, CancellationToken stop = default)
    {
        byte[] answer = await Ask(stream, [11], stop).ConfigureAwait(false);
        return Read(answer) ?? throw new Problem(Reason.NoAnswer);
    }

    /// <summary>Take one key out. False when the agent didn't have it or refuses.</summary>
    public static async Task<bool> Remove(Stream stream, PublicKey key, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        using var request = new WireWriter().Byte(18).Bytes(key.Blob);
        return (await Ask(stream, request.ToArray(), stop).ConfigureAwait(false))[0] == 6;
    }

    private static List<(PublicKey, string)>? Read(byte[] answer)
    {
        if (answer[0] != 12) return null;
        var from = new WireReader(answer.AsSpan(1));
        uint count = from.Number();
        var all = new List<(PublicKey, string)>();
        for (uint i = 0; i < count && !from.IsBad; i++)
        {
            var blob = from.Bytes();
            string comment = from.Text();
            if (!from.IsBad && PublicKey.TryRead(blob, out var key)) all.Add((key, comment));
        }
        return from.IsBad ? null : all;
    }

    private static async Task<byte[]> Ask(Stream stream, byte[] request, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(Patience);
        byte[] head = new byte[4], whole = new byte[4 + request.Length];
        BinaryPrimitives.WriteInt32BigEndian(whole, request.Length);
        request.CopyTo(whole, 4);
        try
        {
            await stream.WriteAsync(whole, patience.Token).ConfigureAwait(false);
            await stream.FlushAsync(patience.Token).ConfigureAwait(false);
            await stream.ReadExactlyAsync(head, patience.Token).ConfigureAwait(false);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (length is 0 or > MostAnswer) throw new Problem(Reason.NoAnswer);
            byte[] answer = new byte[length];
            await stream.ReadExactlyAsync(answer, patience.Token).ConfigureAwait(false);
            return answer;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new Problem(Reason.NoAnswer); }
        catch (IOException) { throw new Problem(Reason.NoAnswer); }
    }
}
