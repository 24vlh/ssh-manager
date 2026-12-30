using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Messages.Transport;
using Renci.SshNet.Security;

namespace SshManager;

/// <summary>What a server showed before anybody logged in.</summary>
/// <param name="Key">The key by which it proved itself.</param>
/// <param name="Software">What it says about itself, for example "SSH-2.0-OpenSSH_9.9". Not proven.</param>
public sealed record ServerSeen(PublicKey Key, string Software)
{
    public bool IsWindows => Software.Contains("for_Windows", StringComparison.OrdinalIgnoreCase);
}

public enum LoginFound
{
    /// <summary>The server let us in with the key.</summary>
    Works,
    /// <summary>The server would take the key, but nobody knows its passphrase here.</summary>
    NeedsPassphrase,
    /// <summary>It takes none of the keys that it was shown.</summary>
    NoKeyFits
}

/// <param name="Key">The entry of the key that the server takes, or null.</param>
/// <param name="TakesPassword">A login with a password is possible.</param>
public sealed record LoginAnswer(LoginFound Found, Entry? Key, bool TakesPassword);

/// <summary>A server that stands in front of another one, with the key that opens it. It can stand behind a third one itself.</summary>
/// <param name="Trusted">The key of the server that the person trusts.</param>
/// <param name="Open">Opens the key for one signature.</param>
public sealed record Passage(ServerLogin Server, PublicKey Trusted, Entry Key, Func<Entry, PrivateKey> Open);

/// <summary>
/// Finds out how a person gets onto a server: which key it has, which of our keys it takes, and if none, puts one there with the password. Every connection checks the
/// key of the server first. Nothing about the person goes out before that, no key and no password.
/// </summary>
public sealed class ServerLogin(string address, int port, string login) : IDisposable
{
    private const string Folder = ".ssh", File = Folder + "/authorized_keys", Shared = "/C:/ProgramData/ssh/administrators_authorized_keys";
    private const int MostBytes = 1 << 20;

    private Standing? passage;
    // What Try has learned about passwords. Each connection without a login counts against this PC, so nobody asks twice.
    private bool? takesPassword, takesQuestions;

    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>
    /// The server in front of this one, or null. It is logged in once, so its key is used once, and stays so until this object is disposed.
    /// A <see cref="Problem"/> about it names its address, not the one of the server behind it.
    /// </summary>
    public Passage? Through { get; init; }

    public void Dispose() => passage?.Dispose();

    // A server shows one key for each connection. These are the kinds that it can have, each with its names in a connection.
    private static readonly string[][] Kinds = [[PublicKey.Ed25519], ["ecdsa-sha2-nistp256"], ["ecdsa-sha2-nistp384"], ["ecdsa-sha2-nistp521"], ["rsa-sha2-512", "rsa-sha2-256"]];

    /// <summary>Ask the server for the key that ssh would use. The connection ends there, before a login.</summary>
    public async Task<ServerSeen> Look(CancellationToken stop = default) => await Ask(null, stop).ConfigureAwait(false) ?? throw new Problem(Reason.NoAnswer, address);

    /// <summary>
    /// Ask for the other keys that the server has. The page of a provider often names another kind than ssh uses, and whoever compares the two would believe in an attack.
    /// This takes a connection for each kind, and a server can lock out an address that comes often without logging in. So ask only when somebody has a key to compare that
    /// isn't the first one.
    /// </summary>
    /// <returns>All of them. When one could not be asked for there is no answer, because a kind that is missing in silence would look like an attack too.</returns>
    public async Task<IReadOnlyList<PublicKey>> LookAtOthers(PublicKey first, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(first);
        var others = new List<PublicKey>();
        foreach (string[] kind in Kinds.Where(kind => !kind.Contains(first.Type == PublicKey.Rsa ? "rsa-sha2-512" : first.Type)))
            if (await Ask(kind, stop).ConfigureAwait(false) is { } seen) others.Add(seen.Key);
        return others;
    }

    /// <param name="kind">Only a key of this kind, or null for the one that ssh would use.</param>
    /// <returns>Null when the server has no such key.</returns>
    private async Task<ServerSeen?> Ask(string[]? kind, CancellationToken stop)
    {
        PublicKey? shown = null;
        using var nobody = new NoneAuthenticationMethod(login);
        using var road = await Reach(stop).ConfigureAwait(false);
        var info = Info(road, null, nobody);
        if (kind is not null) foreach (string other in info.HostKeyAlgorithms.Keys.Except(kind).ToArray()) info.HostKeyAlgorithms.Remove(other);
        using var client = new SshClient(info);
        client.HostKeyReceived += (_, asked) => { shown = Read(asked); asked.CanTrust = false; };
        try { await Connect(client, null, stop).ConfigureAwait(false); }
        catch (Problem) when (shown is not null) { }
        catch (Problem problem) when (kind is not null && problem.InnerException is SshConnectionException { DisconnectReason: DisconnectReason.KeyExchangeFailed }) { return null; }
        return shown is null ? throw new Problem(Reason.NoAnswer, address) : new(shown, info.ServerVersion ?? "");
    }

    /// <summary>
    /// Show the server public keys, one after the other, until it takes one, and prove that the login works. A private key is opened only after the server has said that
    /// it would take it, and only for one signature.
    /// </summary>
    /// <param name="trusted">The key of the server that the person trusts.</param>
    /// <param name="offer">What <see cref="KeyOffer"/> chose.</param>
    /// <param name="open">Opens a key. It throws <see cref="Reason.KeyNeedsPassphrase"/> when that isn't possible without the person.</param>
    public async Task<LoginAnswer> Try(PublicKey trusted, IReadOnlyCollection<Entry> offer, Func<Entry, PrivateKey> open, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(trusted);
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(open);
        if (offer.Count > KeyOffer.Most) throw new ArgumentOutOfRangeException(nameof(offer));
        Entry? taken = null;
        bool closed = false;
        var sources = offer.Select(entry => PublicKey.TryReadBase64(entry.Current.Key?.Public ?? "", out var key) ? new Offered(key, offer.Count == 1, data =>
        {
            taken = entry;
            try { using var own = open(entry); return own.Sign(data); }
            catch (Problem problem) when (problem.Reason == Reason.KeyNeedsPassphrase) { closed = true; throw; }
        }) : null).OfType<IPrivateKeySource>().ToArray();
        // Without a key the server is only asked what it would take.
        Offer[] offers = Offers();
        using var road = await Reach(stop).ConfigureAwait(false);
        using var client = new SshClient(Info(road, trusted, sources.Length > 0 ? [new PrivateKeyAuthenticationMethod(login, sources), .. offers] : offers));
        try
        {
            await Connect(client, trusted, stop).ConfigureAwait(false);
            return new(LoginFound.Works, taken, false);
        }
        catch (Problem) when (closed) { return new(LoginFound.NeedsPassphrase, taken, false); }
        catch (Problem problem) when (problem.Reason == Reason.LoginRefused)
        {
            Learn(offers);
            return new(LoginFound.NoKeyFits, null, offers.Any(way => way.IsThere));
        }
    }

    /// <summary>Log in to a Git site and read its greeting. Nobody gets a terminal there: it says who the person is and closes.</summary>
    /// <param name="open">Opens the key for one signature. What it throws comes out here.</param>
    /// <returns>The name of the account, empty when the site doesn't say it. Null when the site doesn't know the key.</returns>
    public async Task<string?> Greet(PublicKey trusted, Entry key, Func<Entry, PrivateKey> open, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(trusted);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(open);
        if (!PublicKey.TryReadBase64(key.Current.Key?.Public ?? "", out var shown)) throw new Problem(Reason.KeyNotSupported, key.Current.Key?.Name ?? "");
        using var road = await Reach(stop).ConfigureAwait(false);
        using var client = new SshClient(Info(road, trusted, new PrivateKeyAuthenticationMethod(login, new Offered(shown, true, data => { using var own = open(key); return own.Sign(data); }))));
        try { await Connect(client, trusted, stop).ConfigureAwait(false); }
        catch (Problem problem) when (problem.Reason == Reason.LoginRefused) { return null; }
        // GitHub greets on the stream for errors, others on the usual one.
        using MemoryStream nothing = new(), said = new(), aside = new();
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var shell = client.CreateShellNoTerminal(nothing, said, aside, 1024);
            shell.Stopped += (_, _) => ended.TrySetResult();
            shell.ErrorOccurred += (_, _) => ended.TrySetResult();
            shell.Start();
            await Task.WhenAny(ended.Task, Task.Delay(Patience, stop)).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
        }
        // The login worked, and only the name is missing.
        catch (Exception error) when (error is SshException or SocketException or ObjectDisposedException) { stop.ThrowIfCancellationRequested(); }
        return GitSites.AccountIn(Encoding.UTF8.GetString([.. said.ToArray(), .. aside.ToArray()]));
    }

    /// <summary>
    /// Log in with the password once and write the public key into the list of the keys that may log in. The key is data in a file, never a part of a command. Whether the
    /// server really takes it is known only after <see cref="Try"/>.
    /// </summary>
    /// <returns>False when the key was there already.</returns>
    public async Task<bool> PutKey(PublicKey trusted, Secret password, PublicKey key, string comment, bool forAllAdministrators = false, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(password);
        // The library keeps the bytes that it is given, so it gets a copy that is cleared.
        using var typed = new Secret(password.Bytes);
        KeyboardInteractiveAuthenticationMethod Asked()
        {
            var asked = new KeyboardInteractiveAuthenticationMethod(login);
            bool more = false;
            asked.AuthenticationPrompt += (_, question) =>
            {
                // One hidden question is the password. Anything else is a second factor, and the password must not go there.
                if (question.Prompts is [{ IsEchoed: false } only] && !more) (only.Response, more) = (Encoding.UTF8.GetString(typed.Bytes), true);
                else if (question.Prompts.Count > 0) throw new Problem(Reason.NeedsMoreThanPassword, address);
            };
            return asked;
        }
        // One way only. A mistyped password that is sent twice counts as two failures, and some servers lock a person out after a few.
        if (takesPassword is null)
        {
            var offers = Offers();
            using var road = await Reach(stop).ConfigureAwait(false);
            using var client = new SshClient(Info(road, trusted, offers));
            try { await Connect(client, trusted, stop).ConfigureAwait(false); }
            catch (Problem problem) when (problem.Reason == Reason.LoginRefused) { }
            Learn(offers);
        }
        Func<AuthenticationMethod> way = takesPassword == true ? () => new PasswordAuthenticationMethod(login, typed.Raw) : takesQuestions == true ? Asked : throw new Problem(Reason.TakesNoPassword, address);
        return await PutKey(trusted, key, comment, forAllAdministrators, way, stop).ConfigureAwait(false);
    }

    /// <summary>
    /// Learns that the server offers a way to log in, and sends nothing. The library asks the server for its ways and then calls those among the given ones that it named. It
    /// tells its caller in no other way what the server offers.
    /// </summary>
    private sealed class Offer(string login, string name) : AuthenticationMethod(login)
    {
        public bool IsThere { get; private set; }
        public override string Name => name;

        public override AuthenticationResult Authenticate(Session session)
        {
            IsThere = true;
            return AuthenticationResult.Failure;
        }
    }

    private void Learn(Offer[] offers) => (takesPassword, takesQuestions) = (offers[0].IsThere, offers[1].IsThere);

    // The two ways to log in with a password.
    private Offer[] Offers() => [new(login, "password"), new(login, "keyboard-interactive")];

    /// <param name="way">Makes the login anew for each connection.</param>
    internal async Task<bool> PutKey(PublicKey trusted, PublicKey key, string comment, bool forAllAdministrators, Func<AuthenticationMethod> way, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(trusted);
        ArgumentNullException.ThrowIfNull(key);
        using var method = way();
        using var road = await Reach(stop).ConfigureAwait(false);
        using var client = new SftpClient(Info(road, trusted, method)) { OperationTimeout = Patience };
        await Connect(client, trusted, stop).ConfigureAwait(false);
        bool isWindows = new ServerSeen(trusted, client.ConnectionInfo.ServerVersion ?? "").IsWindows, isShared = false;
        if (isWindows && await IsAdministrator(trusted, way, stop).ConfigureAwait(false)) isShared = forAllAdministrators ? true : throw new Problem(Reason.OpensAllAdministrators, address);
        using var end = stop.Register(client.Dispose);
        try { return await Task.Run(() => Write(client, key.Line(string.Concat(comment.Where(letter => !char.IsControl(letter)))), isShared ? Shared : File, !isWindows), stop).ConfigureAwait(false); }
        catch (Exception error) when (error is SshException or IOException or ObjectDisposedException or SocketException)
        {
            stop.ThrowIfCancellationRequested();
            throw new Problem(Reason.NoPlaceForKeys, error is SftpPermissionDeniedException ? "rights" : address, error);
        }
    }

    /// <summary>A Windows server looks for the keys of its administrators in one file for all of them, and never in their own folders.</summary>
    private async Task<bool> IsAdministrator(PublicKey trusted, Func<AuthenticationMethod> way, CancellationToken stop)
    {
        using var method = way();
        using var road = await Reach(stop).ConfigureAwait(false);
        using var client = new SshClient(Info(road, trusted, method));
        await Connect(client, trusted, stop).ConfigureAwait(false);
        try
        {
            // The name of the group differs with the language of the server, its number doesn't.
            using var asked = client.CreateCommand("whoami /groups /fo csv /nh");
            asked.CommandTimeout = Patience;
            await asked.ExecuteAsync(stop).ConfigureAwait(false);
            return asked.Result.Contains("S-1-1-0", StringComparison.Ordinal) ? asked.Result.Contains("\"S-1-5-32-544\"", StringComparison.Ordinal) : throw new Problem(Reason.NoPlaceForKeys, "Windows");
        }
        catch (Exception error) when (error is SshException or SocketException)
        {
            stop.ThrowIfCancellationRequested();
            throw new Problem(Reason.NoPlaceForKeys, "Windows", error);
        }
    }

    /// <param name="hasModes">Windows has no modes. There a new file takes the rights of its folder, which the server accepts.</param>
    private static bool Write(SftpClient client, string line, string path, bool hasModes)
    {
        if (path == File && !client.Exists(Folder))
        {
            client.CreateDirectory(Folder);
            if (hasModes) client.ChangePermissions(Folder, 700);
        }
        bool isNew = !client.Exists(path);
        if (!isNew && client.GetAttributes(path).Size > MostBytes) throw new Problem(Reason.TooLarge, path);
        byte[] before = isNew ? [] : client.ReadAllBytes(path);
        string text = Encoding.UTF8.GetString(before), blob = line.Split(' ')[1];
        // A line can begin with options, so the key is looked for as a word. A line that is switched off doesn't count.
        if (text.Split('\n').Any(own => !own.TrimStart().StartsWith('#') && own.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(blob))) return false;
        // A last line without an end would swallow the key.
        byte[] added = Encoding.UTF8.GetBytes((before.Length > 0 && before[^1] != '\n' ? "\n" : "") + line + "\n");
        using (var file = client.Open(path, FileMode.Append, FileAccess.Write)) file.Write(added);
        if (isNew && hasModes) client.ChangePermissions(path, 600);
        return client.ReadAllBytes(path).AsSpan().EndsWith(added) ? true : throw new Problem(Reason.NotTheSameAfterWriting, path);
    }

    // ---- The connection

    /// <summary>Where the connection goes: to the server itself, or to a door on this PC that leads there. The door is open for this PC only, and only as long as the connection.</summary>
    private sealed record Road(string Host, int Port, ForwardedPortLocal? Door = null) : IDisposable
    {
        public void Dispose() => Door?.Dispose();
    }

    /// <summary>Logged in on the server in front, together with its own road.</summary>
    private sealed record Standing(SshClient Client, Road Road) : IDisposable
    {
        public void Dispose()
        {
            Client.Dispose();
            Road.Dispose();
        }
    }

    private async Task<Road> Reach(CancellationToken stop)
    {
        if (Through is not { } first) return new(address, port);
        if (passage is not { Client.IsConnected: true })
        {
            passage?.Dispose();
            passage = null;
            passage = await first.Server.Stand(first, stop).ConfigureAwait(false);
        }
        var door = new ForwardedPortLocal("127.0.0.1", address, (uint)port);
        try
        {
            passage.Client.AddForwardedPort(door);
            door.Start();
            return new("127.0.0.1", (int)door.BoundPort, door);
        }
        catch (Exception error) when (error is SshException or SocketException or InvalidOperationException)
        {
            door.Dispose();
            throw new Problem(Reason.NoAnswer, address, error);
        }
    }

    private async Task<Standing> Stand(Passage own, CancellationToken stop)
    {
        if (!PublicKey.TryReadBase64(own.Key.Current.Key?.Public ?? "", out var key)) throw new Problem(Reason.LoginRefused, address);
        var road = await Reach(stop).ConfigureAwait(false);
        SshClient? client = null;
        try
        {
            // The person may look for a password for a while, and a silent connection is often cut on its way.
            client = new SshClient(Info(road, own.Trusted, new PrivateKeyAuthenticationMethod(login, new Offered(key, true, data => { using var open = own.Open(own.Key); return open.Sign(data); })))) { KeepAliveInterval = TimeSpan.FromSeconds(20) };
            await Connect(client, own.Trusted, stop).ConfigureAwait(false);
            return new(client, road);
        }
        catch
        {
            client?.Dispose();
            road.Dispose();
            throw;
        }
    }

    private ConnectionInfo Info(Road road, PublicKey? trusted, params AuthenticationMethod[] ways)
    {
        var info = new ConnectionInfo(road.Host, road.Port, login, ways) { Timeout = Patience };
        // No SHA-1, and no certificates, which nobody could compare. A server has several keys, so the known kind comes first, as in ssh.
        var known = info.HostKeyAlgorithms.Where(kind => kind.Key != PublicKey.Rsa && !kind.Key.Contains("-cert-", StringComparison.Ordinal)).ToArray();
        bool IsTrusted(string kind) => trusted is not null && (kind == trusted.Type || (trusted.Type == PublicKey.Rsa && kind.StartsWith("rsa-sha2-", StringComparison.Ordinal)));
        info.HostKeyAlgorithms.Clear();
        foreach (var (kind, make) in known.OrderByDescending(kind => IsTrusted(kind.Key)).ThenByDescending(kind => kind.Key == PublicKey.Ed25519)) info.HostKeyAlgorithms.Add(kind, make);
        return info;
    }

    private static PublicKey? Read(HostKeyEventArgs asked) => PublicKey.TryRead(asked.HostKey, out var key) ? key : null;

    private async Task Connect(BaseClient client, PublicKey? trusted, CancellationToken stop)
    {
        bool other = false;
        if (trusted is not null) client.HostKeyReceived += (_, asked) => other = !(asked.CanTrust = trusted.Equals(Read(asked)));
        try { await client.ConnectAsync(stop).ConfigureAwait(false); }
        catch (Exception error) when (error is SshException or SocketException or ObjectDisposedException or CryptographicException or IOException)
        {
            stop.ThrowIfCancellationRequested();
            for (Exception? inner = error; inner is not null; inner = inner.InnerException) if (inner is Problem own) throw own;
            throw new Problem(other ? Reason.OtherServerKey : error is SshAuthenticationException ? Reason.LoginRefused : ClosesAtOnce(client, error) ? Reason.ClosedAtOnce : Reason.NoAnswer, address, error);
        }
    }

    /// <summary>
    /// The server took the connection and closed it before it said what it is. OpenSSH does that from 9.8 on with an address from which several logins failed, for as long as
    /// its penalty lasts. Something that isn't ssh does it too. The library doesn't tell what came before the end, so the words for the person name both.
    /// </summary>
    private bool ClosesAtOnce(BaseClient client, Exception error)
    {
        // Behind another server the end can come from the one in front, which leads nowhere.
        if (client.ConnectionInfo.ServerVersion is not null || Through is not null) return false;
        for (Exception? inner = error; inner is not null; inner = inner.InnerException)
            if (inner is SocketException { SocketErrorCode: SocketError.ConnectionReset or SocketError.ConnectionAborted } or SshConnectionException { DisconnectReason: DisconnectReason.ConnectionLost }) return true;
        return false;
    }

    /// <summary>A key as the library wants it: the public part is there at once, and signing asks the vault.</summary>
    /// <param name="alone">
    /// It is the only key. The library then signs at once instead of asking first whether the server would take it, and the person would type a passphrase for nothing.
    /// It asks as soon as there are two offers, so the only key is offered twice. A server that refuses it counts two of the six attempts.
    /// </param>
    private sealed class Offered(PublicKey key, bool alone, Func<byte[], byte[]> sign) : IPrivateKeySource
    {
        public IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms { get; } = [.. Enumerable.Repeat(new Signer(key.Type == PublicKey.Rsa ? "rsa-sha2-512" : key.Type, key, sign), alone ? 2 : 1)];
    }

    private sealed class Signer(string name, PublicKey key, Func<byte[], byte[]> sign) : HostAlgorithm(name)
    {
        public override byte[] Data => key.Blob;
        public override byte[] Sign(byte[] data) => sign(data);
        public override bool VerifySignature(byte[] data, byte[] signature) => key.Verify(data, signature);
    }
}
