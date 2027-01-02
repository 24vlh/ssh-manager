using System.Buffers.Binary;

namespace SshManager;

public enum AgentAnswer { Deny, Once, UntilLocked }

/// <summary>One line in the list of uses. Refused requests stand there too.</summary>
public sealed record AgentUse(DateTimeOffset At, AgentClient Client, Judgement What, bool WasSigned);

/// <summary>A server took none of the keys, so the login failed.</summary>
/// <param name="Host">The key by which the server proved itself. <see cref="GitSites.Of"/> knows the usual sites by it.</param>
/// <param name="Shown">How many keys ssh could offer. Most servers end a login after six wrong ones.</param>
public sealed record NoKeyFits(DateTimeOffset At, AgentClient Client, PublicKey Host, int Shown);

/// <summary>What the agent needs from the application around it. All of it can be called from any thread.</summary>
public interface IAgentOwner
{
    /// <summary>Names and public keys, also while the vault is locked.</summary>
    AgentView View { get; }

    /// <summary>The open vault, or null while it is locked.</summary>
    Vault? Vault { get; }

    /// <summary>Windows is locked, so nobody could answer and nobody may use a key.</summary>
    bool IsPaused { get; }

    /// <summary>Ask for the password of the vault, because this request needs a key. False means "not now".</summary>
    Task<bool> Unlock(Judgement what, AgentClient client, CancellationToken stop);

    /// <summary>Ask for the password of the vault, because the person locked this one key. False means "not now", and so does whoever can't ask.</summary>
    Task<bool> UnlockKey(Judgement what, AgentClient client, CancellationToken stop) => Task.FromResult(false);

    /// <summary>Ask whether a key may be used.</summary>
    Task<AgentAnswer> Ask(Judgement what, AgentClient client, CancellationToken stop);

    /// <summary>Ask for the passphrase of a key file that the vault doesn't have. Null means "not now".</summary>
    Task<Secret?> AskPassphrase(Judgement what, AgentClient client, bool wasWrong, CancellationToken stop);

    /// <summary>Write it down and let the sign near the clock blink.</summary>
    void Used(AgentUse use);

    /// <summary>Somebody wanted to get onto a server that knows none of the keys. It comes once in ten minutes for a server.</summary>
    void Missed(NoKeyFits what);
}

/// <summary>
/// The SSH agent. It speaks the protocol of OpenSSH, judges each request by <see cref="AgentRules"/>, asks where the rules say so, and opens a key only for the
/// moment of a signature.
/// </summary>
public sealed class Agent(IAgentOwner owner, TimeProvider? time = null)
{
    private const int MostMessage = 256 * 1024, MostBindings = 16;
    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(10), Patience = TimeSpan.FromSeconds(10);
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly Lock gate = new();
    // Answers of the person, only in memory. Each one is about what its question named.
    private readonly HashSet<string> allowed = [];
    private readonly Dictionary<string, long> denied = [], missed = [];
    private readonly Dictionary<string, (string Id, byte[] Sealed)> opened = [];
    // The key of the vault that they are encrypted under. A new password or a new recovery code gives the vault another one.
    private VaultKey? openedWith;
    // Done with the next lock. A yes counts only until then, so a late one gives nothing to the vault that is opened afterwards.
    private TaskCompletionSource locked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The vault was locked. Every permission ends, and so do the open questions and the keys that were opened for use.</summary>
    public void Forget()
    {
        lock (gate)
        {
            allowed.Clear();
            opened.Clear();
            openedWith = null;
            locked.SetResult();
            locked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>The vault gave up a passphrase. A key that was opened with it closes, and the permissions stay.</summary>
    public void CloseKeys()
    {
        lock (gate) opened.Clear();
    }

    /// <summary>The person wants to be asked again right away, although a request was denied just now.</summary>
    public void AskAgain()
    {
        lock (gate) { denied.Clear(); missed.Clear(); }
    }

    /// <summary>Requests that are refused without a question for the moment.</summary>
    public int Silenced
    {
        get { lock (gate) return denied.Values.Count(since => clock.GetElapsedTime(since) < Quiet); }
    }

    /// <summary>What happened on one connection so far.</summary>
    private sealed class Visit(AgentClient client)
    {
        public AgentClient Client { get; set; } = client;
        public List<Binding> Bindings { get; } = [];
        /// <summary>A proof was false, so nothing on this connection can be believed.</summary>
        public bool IsBroken { get; set; }
        /// <summary>How many keys it was shown. Null when it didn't look at them.</summary>
        public int? Shown { get; set; }
        public bool WantedSignature { get; set; }
        /// <summary>The Linux it comes from, or null for a program of Windows.</summary>
        public string? Linux { get; set; }
        /// <summary>The first byte of the next message. It is awaited also while a question is open, because then the end of the program is noticed.</summary>
        public byte[] First { get; } = new byte[1];
        public Task<int>? Next { get; set; }
        public bool HasLeft => Next is { IsCompleted: true } next && !(next.IsCompletedSuccessfully && next.Result > 0);
    }

    /// <summary>Serve one connection until the other end closes it.</summary>
    public async Task Serve(Stream stream, AgentClient client, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(client);
        var visit = new Visit(client);
        try { while (await Answer(stream, visit, stop).ConfigureAwait(false)) { } }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
        // Whoever opened the stream closes it now, and that ends a read that still waits.
        _ = visit.Next?.ContinueWith(static read => read.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        await LookBack(visit, stop).ConfigureAwait(false);
    }

    /// <returns>False when the connection is over.</returns>
    private async Task<bool> Answer(Stream stream, Visit visit, CancellationToken stop)
    {
        // A program may stay connected and say nothing. Once it begins a message, it has to end it.
        if (await (visit.Next ?? Begin()).ConfigureAwait(false) == 0) return false;
        byte[] head = [visit.First[0], 0, 0, 0];
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(Patience);
        await stream.ReadExactlyAsync(head.AsMemory(1), patience.Token).ConfigureAwait(false);
        uint length = BinaryPrimitives.ReadUInt32BigEndian(head);
        if (length is 0 or > MostMessage) return false;
        byte[] message = new byte[length];
        await stream.ReadExactlyAsync(message, patience.Token).ConfigureAwait(false);
        visit.Next = Begin();
        byte[] answer;
        if (visit.Client.IsBridge)
        {
            if (LinuxIn(message) is not { } linux || !owner.View.Linux.TryGetValue(linux, out bool tells)) return false;
            (visit.Client, visit.Linux) = (new("", linux, tells), linux);
            answer = Yes;
        }
        // The person can switch a Linux off at any moment. A program there that is still connected gets nothing from then on.
        else if (!MayAsk(visit)) return false;
        else switch (message[0])
        {
            case 11: answer = List(visit); break;
            case 13: visit.WantedSignature = true; answer = await Sign(message, visit, stop).ConfigureAwait(false); break;
            case 27 when IsBinding(message, visit): answer = Yes; break;
            // Adding, removing, locking and every other extension: this agent has only the keys of the vault.
            default: answer = No; break;
        }
        byte[] whole = new byte[4 + answer.Length];
        BinaryPrimitives.WriteInt32BigEndian(whole, answer.Length);
        answer.CopyTo(whole, 4);
        await stream.WriteAsync(whole, stop).ConfigureAwait(false);
        await stream.FlushAsync(stop).ConfigureAwait(false);
        return true;
        Task<int> Begin() => stream.ReadAsync(visit.First, stop).AsTask();
    }

    /// <summary>
    /// ssh asks for a signature only when a server would take a key. So when it knew the server, saw the keys and left without that wish, none of them fitted. A login with
    /// a password or with a key file outside of the vault looks the same from here. Only the end of ssh tells them apart.
    /// </summary>
    private async Task LookBack(Visit visit, CancellationToken stop)
    {
        const int failed = 255;
        if (visit is not { Shown: { } shown, WantedSignature: false, IsBroken: false, Bindings: [{ Forwarding: false } there], Client.Exit: { } exit }) return;
        if (await exit(stop).ConfigureAwait(false) != failed) return;
        lock (gate)
        {
            // Git tries again and again, and an editor does so by itself.
            if (missed.TryGetValue(there.Host.Fingerprint, out long since) && clock.GetElapsedTime(since) < Quiet) return;
            missed[there.Host.Fingerprint] = clock.GetTimestamp();
        }
        owner.Missed(new(clock.GetUtcNow(), visit.Client, there.Host, shown));
    }

    private bool MayAsk(Visit visit) => visit.Linux is not { } linux || owner.View.Linux.ContainsKey(linux);

    private static readonly byte[] No = [5], Yes = [6];

    // The first message of ssh-link: for which Linux it speaks.
    private static string? LinuxIn(byte[] message)
    {
        var reader = new WireReader(message.AsSpan(1));
        return message[0] == 27 && reader.Text() == "linux@jsy-ssh-manager" && reader.Text() is { Length: > 0 } name && reader.IsAtEnd ? name : null;
    }

    private byte[] List(Visit visit)
    {
        // Also while locked: ssh then asks for the one signature it needs, and the question can name the key and the server.
        bool isPaused = owner.IsPaused;
        var keys = isPaused ? [] : owner.View.Keys;
        visit.Shown = isPaused ? null : keys.Count;
        using var answer = new WireWriter().Byte(12).Number((uint)keys.Count);
        foreach (var key in keys) answer.Bytes(key.Public.Blob).Text(key.Name);
        return answer.ToArray();
    }

    private static bool IsBinding(byte[] message, Visit visit)
    {
        var bindings = visit.Bindings;
        var reader = new WireReader(message.AsSpan(1));
        if (reader.Text() != "session-bind@openssh.com") return false;
        var host = reader.Bytes();
        byte[] session = reader.Bytes().ToArray();
        var proof = reader.Bytes();
        byte forwarding = reader.Byte();
        // After one false proof nothing on this connection can be believed.
        if (!reader.IsAtEnd || forwarding > 1 || session.Length is < 16 or > 128 || bindings.Count >= MostBindings || !PublicKey.TryRead(host, out var key) || !key.Verify(session, proof)) visit.IsBroken = true;
        // The same server again on the same connection is fine. Another one, or a second meaning, is not.
        else if (bindings.FirstOrDefault(own => own.Session.AsSpan().SequenceEqual(session)) is { } same) visit.IsBroken |= same.Host != key && !same.Host.Equals(key) || same.Forwarding;
        else if (bindings.Count > 0 && !bindings[^1].Forwarding) visit.IsBroken = true;
        else bindings.Add(new(key, session, forwarding == 1));
        return !visit.IsBroken;
    }

    private async Task<byte[]> Sign(byte[] message, Visit visit, CancellationToken stop)
    {
        var (bindings, client) = (visit.Bindings, visit.Client);
        var (key, data, flags) = ReadRequest(message);
        if (key is null) return Refused(new(AgentVerdict.Refuse, AgentReason.UnknownKey), client);
        var what = AgentRules.Judge(owner.View, key, data, bindings, client);
        if (visit.IsBroken) return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.BrokenConnection }, client);
        if (owner.IsPaused) return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.Paused }, client);
        if (what.Verdict == AgentVerdict.Refuse) return Refused(what, client);

        string about = string.Join('\n', client.Place, client.Program, key.Id, what.IsGit ? "git" : what.Host?.Fingerprint ?? "?", what.Login, what.From?.Id);
        // Someone who has just said no isn't asked the same again at once. That holds back questions only: what needs none any more, because the vault is open now or a rule was
        // changed, goes on.
        bool isSilenced;
        lock (gate) isSilenced = denied.TryGetValue(about, out long since) && (clock.GetElapsedTime(since) < Quiet || !denied.Remove(about));
        byte[] Silent() => Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.AskedRecently }, client);
        if (owner.Vault is null)
        {
            if (isSilenced) return Silent();
            if (!await owner.Unlock(what, client, stop).ConfigureAwait(false)) { Deny(about); return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.Locked }, client); }
            // The person may have changed something on another PC, so the rules look at the open vault again.
            if (owner.View.Keys.FirstOrDefault(own => own.Public.Equals(key.Public)) is not { } now) return Refused(new(AgentVerdict.Refuse, AgentReason.UnknownKey), client);
            what = AgentRules.Judge(owner.View, key = now, data, bindings, client);
            if (what.Verdict == AgentVerdict.Refuse) return Refused(what, client);
        }
        byte[] KeyLocked() => Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.KeyLocked }, client);
        if (IsLocked(key))
        {
            if (isSilenced) return Silent();
            if (!await owner.UnlockKey(what, client, stop).ConfigureAwait(false)) { Deny(about); return KeyLocked(); }
        }
        // The question of Git names the place and the key, whatever program is above it.
        string permission = what.IsGit ? string.Join('\n', "git", client.Place, key.Id) : about;
        Task locks;
        bool before;
        lock (gate) (locks, before) = (locked.Task, what.CanBeAllowedUntilLocked && allowed.Contains(permission));
        if (before) what = what with { Verdict = AgentVerdict.Quiet, Reason = what.IsGit ? AgentReason.GitWasAllowed : AgentReason.AllowedUntilLocked };
        if (what.Verdict == AgentVerdict.Ask)
        {
            if (isSilenced) return Silent();
            var answer = await Ask(ends => owner.Ask(what, client, ends), locks, visit, stop).ConfigureAwait(false);
            // Neither is a no of the person, so the next request asks again.
            if (visit.HasLeft) return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.GaveUp }, client);
            if (answer == AgentAnswer.Deny && !locks.IsCompleted) { Deny(about); return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.Denied }, client); }
            lock (gate) if (answer == AgentAnswer.UntilLocked && what.CanBeAllowedUntilLocked && locked.Task == locks) allowed.Add(permission);
        }
        // The question can stay open for a while. What counted then has to count now.
        if (!MayAsk(visit)) return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.SwitchedOff }, client);
        if (stop.IsCancellationRequested || locks.IsCompleted || owner.IsPaused || owner.Vault is not { } vault) return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.Locked }, client);
        if (IsLocked(key)) return KeyLocked();
        try
        {
            using var open = await Open(vault, what, client, !isSilenced, locks, stop).ConfigureAwait(false);
            if (open is null && locks.IsCompleted) return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.Locked }, client);
            if (open is null && isSilenced) return Silent();
            if (open is null) { Deny(about); return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.NoPassphrase }, client); }
            if (!open.Public.Equals(key.Public)) return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.CannotSign }, client);
            // The name of the hash stands inside a login. The flag must say the same.
            bool sha256 = key.Public.Type == PublicKey.Rsa && (flags & 2) != 0 && (flags & 4) == 0;
            byte[] signature = open.Sign(data, sha256);
            using var answer = new WireWriter().Byte(14).Bytes(signature);
            owner.Used(new(clock.GetUtcNow(), client, what, true));
            return answer.ToArray();
        }
        catch (Exception error) when (error is Problem or ObjectDisposedException or System.Security.Cryptography.CryptographicException) { return Refused(what with { Verdict = AgentVerdict.Refuse, Reason = AgentReason.CannotSign }, client); }
    }

    /// <summary>The vault itself says it, so a lock counts from the moment in which it is saved.</summary>
    private bool IsLocked(AgentKey key) => owner.Vault?.Find(key.Id)?.Current.Key is { IsLocked: true };

    /// <summary>Let the person answer. The question closes when the vault is locked, and that is no answer.</summary>
    /// <param name="visit">
    /// The question closes also when this program has given up, because it would hold back every other one. Null for a question in which somebody types a password. Closed under their hands, the
    /// rest of it would go into another window.
    /// </param>
    private static async Task<T?> Ask<T>(Func<CancellationToken, Task<T>> ask, Task locks, Visit? visit, CancellationToken stop)
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(stop);
        try
        {
            var answer = ask(ends.Token);
            if (visit is not null) await Task.WhenAny(answer, locks, visit.Next!).ConfigureAwait(false);
            // A program may send its next message already. That is no end.
            if (visit is not { HasLeft: true }) await Task.WhenAny(answer, locks).ConfigureAwait(false);
            if (!answer.IsCompleted) await ends.CancelAsync().ConfigureAwait(false);
            return await answer.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return default; }
    }

    private (AgentKey? Key, byte[] Data, uint Flags) ReadRequest(byte[] message)
    {
        var reader = new WireReader(message.AsSpan(1));
        var blob = reader.Bytes();
        byte[] data = reader.Bytes().ToArray();
        uint flags = reader.Number();
        if (!reader.IsAtEnd || !PublicKey.TryRead(blob, out var wanted)) return (null, data, flags);
        return (owner.View.Keys.FirstOrDefault(key => key.Public.Equals(wanted)), data, flags);
    }

    private byte[] Refused(Judgement what, AgentClient client)
    {
        owner.Used(new(clock.GetUtcNow(), client, what, false));
        return No;
    }

    private void Deny(string about)
    {
        lock (gate)
        {
            if (denied.Count > 1000) denied.Clear();
            denied[about] = clock.GetTimestamp();
        }
    }

    // A passphrase is made slow on purpose, about half a second each time. So an opened key stays, encrypted under the key of the vault like everything else in it, until the vault is locked.
    /// <param name="mayAsk">The person can be asked for a passphrase that the vault doesn't have.</param>
    private async Task<PrivateKey?> Open(Vault vault, Judgement what, AgentClient client, bool mayAsk, Task locks, CancellationToken stop)
    {
        var entry = vault.Find(what.Key!.Id)?.Current.Key;
        if (entry?.PrivateFile is not { } file) throw new Problem(Reason.Missing);
        (string Id, byte[] Sealed) ready;
        var with = vault.Inside.Key;
        lock (gate)
        {
            if (openedWith != with) { opened.Clear(); openedWith = with; }
            ready = opened.GetValueOrDefault(file.Blob);
        }
        if (ready.Sealed is not null)
        {
            using var plain = VaultFormat.Open(with, ready.Id, ready.Sealed);
            return KeyFile.Read(plain.Bytes)!.Open();
        }
        using var bytes = vault.Read(file.Blob);
        var read = KeyFile.Read(bytes.Bytes) ?? throw new Problem(Reason.NotAKey);
        if (!read.IsEncrypted) return read.Open();
        PrivateKey? key = null;
        if (entry.Passphrase is { } kept)
        {
            using var passphrase = vault.Read(kept);
            key = read.Open(passphrase);
        }
        for (bool wrong = false; key is null; wrong = true)
        {
            if (!mayAsk) return null;
            bool again = wrong;
            using var typed = await Ask(ends => owner.AskPassphrase(what, client, again, ends), locks, null, stop).ConfigureAwait(false);
            if (typed is null) return null;
            try { key = read.Open(typed); }
            catch (Problem problem) when (problem.Reason is Reason.WrongPassphrase or Reason.KeyNeedsPassphrase) { }
        }
        using var whole = KeyFile.Write(key, "", null);
        lock (gate) if (openedWith == with && vault.Inside.Key == with) opened[file.Blob] = VaultFormat.Seal(with, whole.Bytes);
        return key;
    }
}
