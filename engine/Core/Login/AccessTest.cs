using System.Globalization;
using System.Text.RegularExpressions;

namespace SshManager;

/// <summary>What came of a try to log in.</summary>
public enum Access
{
    /// <summary>The server let the person in.</summary>
    Opens,
    /// <summary>The server takes this key, and ssh has to ask for its passphrase first.</summary>
    NeedsPassphrase,
    /// <summary>The server is there and takes none of the keys.</summary>
    Refused,
    /// <summary>Nobody has compared the key of this server yet.</summary>
    UnknownServer,
    /// <summary>The server shows another key than before.</summary>
    OtherServerKey,
    NoSuchServer,
    NoAnswer,
    /// <summary>The server ended the connection before it said who it is.</summary>
    ClosedAtOnce,
    /// <summary>ssh refuses its own configuration, so it works nowhere.</summary>
    BadSettings,
    NoSsh,
    /// <summary>Nothing of the above. Only the words of ssh help.</summary>
    Unclear
}

/// <summary>What came of it, for a person who wants to know which key and which server.</summary>
/// <param name="Key">The file or the name of the key that the server took, or empty.</param>
/// <param name="Server">The address at which ssh arrived, or empty.</param>
/// <param name="NotRead">Key files that ssh refused, because others can read them or because they are damaged.</param>
/// <param name="Said">Everything that ssh said.</param>
public sealed record AccessResult(Access Kind, string Key, string Server, IReadOnlyList<string> NotRead, string Said);

/// <summary>
/// Tries a login with the ssh of an account, exactly as its terminal would do it, and asks nothing: with "BatchMode" ssh takes no passphrase, no password and no new server. So it shows what works without a word.
/// </summary>
public static partial class AccessTest
{
    /// <summary>The words for ssh.</summary>
    /// <param name="typed">A name from the list of servers, or what a person types after ssh.</param>
    public static IReadOnlyList<string> Words(string typed)
    {
        var there = TypedServer.Read(typed) ?? throw new Problem(Reason.NameNotAllowed, "address");
        return
        [
            "-v", "-T", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10", "-o", "ServerAliveInterval=5", "-o", "ServerAliveCountMax=2", "-o", "ControlMaster=no", "-o", "ControlPath=none", "-o", "ClearAllForwardings=yes",
            .. there.Port == 22 ? Array.Empty<string>() : ["-p", there.Port.ToString(CultureInfo.InvariantCulture)], .. there.Login.Length == 0 ? Array.Empty<string>() : ["-l", there.Login], "--", there.Address, "exit"
        ];
    }

    /// <summary>The script for a login of a Linux.</summary>
    public static string Script(string typed) => $$"""
        main() {
            if ! command -v ssh > /dev/null 2>&1; then echo none; echo end; return; fi
            said=$(LC_ALL=C ssh {{string.Join(' ', Words(typed).Select(word => "'" + word.Replace("'", "'\\''", StringComparison.Ordinal) + "'"))}} < /dev/null 2>&1 | head -c 65536 | base64 | tr -d '\n')
            printf 'said %s\n' "$said"
            echo end
        }
        main

        """;

    /// <summary>The answer to <see cref="Script"/>.</summary>
    public static AccessResult ReadLinux(string said)
    {
        ArgumentNullException.ThrowIfNull(said);
        string[][] lines = [.. said.Split('\n').Select(line => line.TrimEnd('\r').Split(' '))];
        if (!lines.Any(line => line is ["end"])) throw new Problem(Reason.CannotRead, "Linux");
        if (lines.Any(line => line is ["none"])) return new(Access.NoSsh, "", "", [], "");
        try { return Read(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(lines.First(line => line.Length == 2 && line[0] == "said")[1]))); }
        catch (Exception error) when (error is FormatException or InvalidOperationException) { throw new Problem(Reason.CannotRead, "Linux", error); }
    }

    /// <param name="said">Everything that ssh said, with "-v".</param>
    public static AccessResult Read(string said)
    {
        ArgumentNullException.ThrowIfNull(said);
        said = said.Replace("\r", "", StringComparison.Ordinal);
        bool Has(string words) => said.Contains(words, StringComparison.OrdinalIgnoreCase);
        var taken = Taken().Matches(said).LastOrDefault();
        string server = Connecting().Matches(said).LastOrDefault()?.Groups[1].Value ?? "";
        string[] refused = [.. NotRead().Matches(said).Select(match => match.Groups[1].Value + match.Groups[2].Value).Distinct()];
        // A server can do what it likes after the login, so only the words about the login itself count.
        var kind = Has("Authenticated to ") || Has("Authentication succeeded (") ? Access.Opens
            : Has("REMOTE HOST IDENTIFICATION HAS CHANGED") || Has("Host key for ") && Has(" has changed") ? Access.OtherServerKey
            : Has("Host key verification failed") || Has("host key is known for ") ? Access.UnknownServer
            : Has("Bad configuration option") || Has("Bad owner or permissions on") || Has("bad configuration options") || Has("keyword ") && Has(" at end of line") ? Access.BadSettings
            : Has("Could not resolve hostname") ? Access.NoSuchServer
            : Has("kex_exchange_identification") || Has("Connection closed by") && !Has("Authentications that can continue") ? Access.ClosedAtOnce
            : Has("Permission denied") || Has("Too many authentication failures") || Has("No more authentication methods") ? taken is null ? Access.Refused : Access.NeedsPassphrase
            : Has("connect to host") || Has("Connection timed out") || Has("Connection refused") || Has("banner exchange") ? Access.NoAnswer : Access.Unclear;
        return new(kind, taken?.Groups[1].Value ?? "", server, refused, said);
    }

    [GeneratedRegex(@"^debug1: Server accepts key: (.+?) (?:RSA|DSA|ECDSA|ED25519|ED25519-SK|ECDSA-SK)[A-Z0-9-]* SHA256:", RegexOptions.Multiline)] private static partial Regex Taken();
    [GeneratedRegex(@"^debug1: Connecting to .+? \[(.+?)\] port ", RegexOptions.Multiline)] private static partial Regex Connecting();
    [GeneratedRegex(@"^(?:Load key ""(.+?)"":|Permissions .+? for '(.+?)' are too open)", RegexOptions.Multiline)] private static partial Regex NotRead();
}
