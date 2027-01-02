namespace SshManager;

public enum AgentVerdict { Quiet, Ask, Refuse }

/// <summary>Why a request goes through, asks or is refused.</summary>
public enum AgentReason
{
    // Quiet
    OwnServer, GitWasAllowed, AllowedUntilLocked,
    // Asks
    KeyAsksEveryTime, OtherServer, OtherLogin, OtherKey, OldProgram, ServerNotNamed, Forwarded, FirstGitSignature,
    // Refused
    NotAllowedToForward, NotALogin, NotForGit, WrongSession, BrokenConnection, UnknownKey, TooWeak, AskedRecently, Denied, GaveUp, NoPassphrase, Paused, Locked, KeyLocked, SwitchedOff, CannotSign
}

/// <summary>What the agent knows without the vault: names and public parts. The same stands readable in the SSH configuration.</summary>
public sealed record AgentView(IReadOnlyList<AgentKey> Keys, IReadOnlyList<AgentServer> Servers, IReadOnlySet<string> GitKeys)
{
    public static AgentView Empty { get; } = new([], [], new HashSet<string>());

    /// <summary>The Linux systems that the person connected. True means that the ssh there says when it hands the agent on.</summary>
    public IReadOnlyDictionary<string, bool> Linux { get; init; } = new Dictionary<string, bool>();

    /// <param name="gitKeys">The entries of the keys that sign for Git on this PC: the usual one and those of single folders.</param>
    public static AgentView Of(IEnumerable<Entry> entries, IEnumerable<string> gitKeys)
    {
        var all = entries.ToArray();
        return new(
            [.. all.Select(entry => entry.Current.Key is { PrivateFile: not null } key && PublicKey.TryReadBase64(key.Public, out var shown) && shown.IsKnown ? new AgentKey(entry.Id, key.Name, shown, key.Ask == AskWhen.EveryTime) : null).OfType<AgentKey>()],
            [.. all.Select(entry => entry.Current.Server is { } server ? new AgentServer(entry.Id, server.Name, server.Login, server.Key, [.. server.HostKeys.Select(host => PublicKey.TryReadBase64(host.Public, out var trusted) ? trusted : null).OfType<PublicKey>()], server.MayForward) { AsksEveryTime = server.Ask is { } rule ? rule == AskWhen.EveryTime : null } : null).OfType<AgentServer>()],
            gitKeys.ToHashSet());
    }
}

public sealed record AgentKey(string Id, string Name, PublicKey Public, bool AsksEveryTime);
public sealed record AgentServer(string Id, string Name, string Login, string? Key, IReadOnlyList<PublicKey> HostKeys, bool MayForward)
{
    /// <summary>The rule of this server. Null follows the key.</summary>
    public bool? AsksEveryTime { get; init; }
}

/// <summary>The program at the other end.</summary>
/// <param name="Program">What the person knows, for example "Git" or "ssh". Information, never a proof.</param>
/// <param name="Place">Windows, or the name of a Linux.</param>
/// <param name="TellsForwarding">It is an ssh from 8.9 on in its own place, so it says when it hands the agent on to a server. An older one keeps silent about it.</param>
public sealed record AgentClient(string Program, string Place, bool TellsForwarding)
{
    /// <summary>The folder in which it works, for example "D:\Code\shop". Git starts ssh in the folder of the project. Empty when nobody can tell. Information, never a proof.</summary>
    public string Folder { get; init; } = "";
    /// <summary>Waits a moment for the end of the program and gives its number, 0 when all was well. Null when it goes on, or when nobody can tell, as in a Linux.</summary>
    public Func<CancellationToken, Task<int?>>? Exit { get; init; }
    /// <summary>It is ssh-link, which speaks for a Linux. Until it has said for which one, it gets nothing.</summary>
    public bool IsBridge { get; init; }
}

/// <summary>A server proved to ssh that it has this key, and ssh passed the proof on.</summary>
internal sealed record Binding(PublicKey Host, byte[] Session, bool Forwarding);

/// <summary>A judged request. It has everything that a question or the list of uses shows.</summary>
public sealed record Judgement(AgentVerdict Verdict, AgentReason Reason)
{
    public AgentKey? Key { get; init; }
    public bool IsGit { get; init; }
    /// <summary>The login name of the request. Empty for a signature.</summary>
    public string Login { get; init; } = "";
    /// <summary>The key by which the server proved itself. Null while nobody knows the server.</summary>
    public PublicKey? Host { get; init; }
    /// <summary>The entry of that server, or null when it is not in the list.</summary>
    public AgentServer? Server { get; init; }
    /// <summary>The server from which the request comes, when it was handed on.</summary>
    public AgentServer? From { get; init; }

    /// <summary>"Allow until locked" would be about something proven: a server by its key, or signatures of one key in one place. Without that only a single yes is offered.</summary>
    public bool CanBeAllowedUntilLocked => Verdict == AgentVerdict.Ask && (IsGit || Host is not null) && Reason is AgentReason.FirstGitSignature or AgentReason.KeyAsksEveryTime or AgentReason.OtherServer or AgentReason.OtherLogin or AgentReason.OtherKey;
}

/// <summary>What may be signed. These rules know no window, no vault and no time, so every case can be tested.</summary>
internal static class AgentRules
{
    private const byte UserAuthRequest = 50;

    public static Judgement Judge(AgentView view, AgentKey key, ReadOnlySpan<byte> data, IReadOnlyList<Binding> bindings, AgentClient client)
    {
        // Bytes that are neither a login nor a Git signature could be anything, for example a letter in your name.
        if (data.StartsWith("SSHSIG"u8))
            return GitSignature.PurposeOf(data) == "git" && view.GitKeys.Contains(key.Id)
                ? new(AgentVerdict.Ask, key.AsksEveryTime ? AgentReason.KeyAsksEveryTime : AgentReason.FirstGitSignature) { Key = key, IsGit = true }
                : new(AgentVerdict.Refuse, AgentReason.NotForGit) { Key = key };
        var request = new WireReader(data);
        var session = request.Bytes();
        byte type = request.Byte();
        string login = request.Text(), service = request.Text(), method = request.Text();
        byte signed = request.Byte();
        string algorithm = request.Text();
        var inside = request.Bytes();
        bool named = method == "publickey-hostbound-v00@openssh.com";
        var host = named ? request.Bytes() : default;
        if (!request.IsAtEnd || type != UserAuthRequest || service != "ssh-connection" || signed != 1 || session.Length is < 16 or > 128 || !(named || method == "publickey") || !inside.SequenceEqual(key.Public.Blob))
            return new(AgentVerdict.Refuse, AgentReason.NotALogin) { Key = key };
        var about = new Judgement(AgentVerdict.Refuse, AgentReason.TooWeak) { Key = key, Login = login };
        if (key.Public.Type == PublicKey.Rsa ? algorithm is not ("rsa-sha2-256" or "rsa-sha2-512") : algorithm != key.Public.Type) return about;
        if (bindings.Count == 0)
            // A request that names the server and was not bound contradicts itself.
            return named ? about with { Reason = AgentReason.WrongSession } : about with { Verdict = AgentVerdict.Ask, Reason = AgentReason.ServerNotNamed };

        var last = bindings[^1];
        if (last.Forwarding || !session.SequenceEqual(last.Session) || (named && !host.SequenceEqual(last.Host.Blob))) return about with { Reason = AgentReason.WrongSession };
        var there = view.Servers.Where(server => server.HostKeys.Contains(last.Host)).ToArray();
        var exact = there.FirstOrDefault(server => server.Login == login && server.Key == key.Id);
        about = about with { Host = last.Host, Server = exact ?? there.FirstOrDefault(server => server.Login == login) ?? there.FirstOrDefault() };
        if (bindings.Count > 1)
        {
            // Everybody on the way can use the agent, so each server on the way needs the permission.
            var way = bindings.SkipLast(1).Select(step => view.Servers.FirstOrDefault(server => server.MayForward && server.HostKeys.Contains(step.Host))).ToArray();
            about = about with { From = way[^1] ?? view.Servers.FirstOrDefault(server => server.HostKeys.Contains(bindings[^2].Host)) };
            return way.Contains(null) || bindings.SkipLast(1).Any(step => !step.Forwarding) ? about with { Reason = AgentReason.NotAllowedToForward } : about with { Verdict = AgentVerdict.Ask, Reason = AgentReason.Forwarded };
        }
        about = about with { Verdict = AgentVerdict.Ask };
        if (exact is null) return about with { Reason = there.Length == 0 ? AgentReason.OtherServer : there.Any(server => server.Login == login) ? AgentReason.OtherKey : AgentReason.OtherLogin };
        if (!client.TellsForwarding) return about with { Reason = AgentReason.OldProgram };
        // One server can stand in the list twice, under two names. Nobody can tell which one was meant, so the one that asks counts.
        bool asks = there.Where(server => server.Login == login && server.Key == key.Id).Any(server => server.AsksEveryTime ?? key.AsksEveryTime);
        return asks ? about with { Reason = AgentReason.KeyAsksEveryTime } : about with { Verdict = AgentVerdict.Quiet, Reason = AgentReason.OwnServer };
    }
}
