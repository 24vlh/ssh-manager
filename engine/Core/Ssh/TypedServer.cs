using System.Collections.Immutable;
using System.Text;

namespace SshManager;

/// <summary>
/// What a person typed or pasted to get somewhere: "alex@nas:2222", a whole line such as "ssh -i key.pem -p 2222 alex@nas", or the address of a Git repository.
/// Only login, address, port, key file and the server in front are used. Every other option could start a program or open a door, so it is only named.
/// </summary>
/// <param name="Login">Empty when nobody said it.</param>
public sealed record TypedServer(string Login, string Address, int Port)
{
    private const string Alone = "46AaCfGgKkMNnqsTtVvXxYy", WithValue = "BbcDEeFIiJLlmOoPpQRSWw";

    /// <summary>The path after -i, as it was written. Empty when there is none.</summary>
    public string KeyFile { get; private init; } = "";

    /// <summary>The server after -J that the connection goes through, as it was written: a name or an address. Empty when there is none. A way through several is only named.</summary>
    public string Through { get; private init; } = "";

    /// <summary>It is the address of a repository or of a known Git site.</summary>
    public bool IsGit { get; private init; }

    /// <summary>The parts of the line that the app leaves out, to show them.</summary>
    public ImmutableArray<string> NotUsed { get; private init; } = [];

    /// <summary>Null when it can't be understood.</summary>
    public static TypedServer? Read(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        if (Words(typed) is not { } words) return null;
        // A line from a guide often brings the sign of the prompt along.
        if (words is ["$" or "#" or ">", ..]) words.RemoveAt(0);
        switch (words)
        {
            case ["ssh" or "ssh.exe", ..]: return Line(words[1..], true);
            case ["git" or "git.exe", "clone", ..]:
                return words.Skip(2).Where(word => !word.StartsWith('-')).Select(word => Place(word)).FirstOrDefault(place => place is { IsGit: true });
            default: return Line(words, false);
        }
    }

    private static TypedServer? Line(List<string> words, bool isCommand)
    {
        string? login = null, file = null, through = null;
        int? port = null;
        TypedServer? place = null;
        var left = new List<string>();
        int at = 0;
        for (; at < words.Count; at++)
        {
            string word = words[at];
            if (word.Length < 2 || word[0] != '-')
            {
                if (place is not null) break;
                if ((place = Place(word)) is null) return null;
                // The first one counts, as in ssh.
                if (place.Login.Length > 0) login ??= place.Login;
                if (place.HasPort) port ??= place.Port;
                continue;
            }
            if (word == "--") continue;
            for (int i = 1; i < word.Length; i++)
            {
                char option = word[i];
                if (Alone.Contains(option, StringComparison.Ordinal)) { left.Add("-" + option); continue; }
                if (!WithValue.Contains(option, StringComparison.Ordinal)) return null;
                string value = i + 1 < word.Length ? word[(i + 1)..] : ++at < words.Count ? words[at] : "";
                if (value.Length == 0) return null;
                switch (option)
                {
                    case 'l' when login is null: login = value; break;
                    case 'p' when port is null: if (!Number(value, out int number)) return null; port = number; break;
                    case 'i' when file is null: file = value; break;
                    case 'J' when through is null && !value.Contains(',', StringComparison.Ordinal) && Place(value) is { IsGit: false }: through = value; break;
                    default: left.Add($"-{option} {value}"); break;
                }
                break;
            }
        }
        // What follows the address is a command for the server. Without "ssh" in front nobody can say what the line means.
        if (at < words.Count) { if (!isCommand) return null; left.Add(string.Join(' ', words[at..])); }
        if (place is null || (login is not null && !HostRules.IsLogin(login))) return null;
        return place with { Login = login ?? (place.IsGit ? "git" : ""), Port = port ?? place.Port, KeyFile = file ?? "", Through = through ?? "", NotUsed = [.. left] };
    }

    private bool HasPort { get; init; }

    private static TypedServer? Place(string word)
    {
        int scheme = word.IndexOf("://", StringComparison.Ordinal);
        string kind = scheme < 0 ? "" : word[..scheme].ToLowerInvariant(), rest = scheme < 0 ? word : word[(scheme + 3)..], path = "";
        if (kind is not ("" or "ssh" or "git+ssh" or "https" or "http")) return null;
        if (scheme >= 0)
        {
            int slash = rest.IndexOf('/', StringComparison.Ordinal);
            if (slash >= 0) (rest, path) = (rest[..slash], rest[(slash + 1)..].TrimEnd('/'));
        }
        int sign = rest.LastIndexOf('@');
        string login = sign < 0 ? "" : rest[..sign], address = rest[(sign + 1)..], end = "";
        if (address.StartsWith('['))
        {
            int close = address.IndexOf(']', StringComparison.Ordinal);
            if (close < 0) return null;
            (address, end) = (address[1..close], address[(close + 1)..]);
        }
        else if (address.IndexOf(':', StringComparison.Ordinal) is >= 0 and var colon && (scheme >= 0 || colon == address.LastIndexOf(':') || !System.Net.IPAddress.TryParse(address, out _)))
            (address, end) = (address[..colon], address[colon..]);
        int? port = null;
        if (end.Length > 0)
        {
            if (end[0] != ':' || end.Length == 1) return null;
            if (Number(end[1..], out int number)) port = number;
            // "git@github.com:mira/site.git". One letter in front is a drive of Windows, and digits alone were meant as a port.
            else if (scheme < 0 && address.Length > 1 && !end.AsSpan(1).ContainsAny('\\', ':') && end.AsSpan(1).ContainsAnyExceptInRange('0', '9')) path = end[1..];
            else return null;
        }
        if (!HostRules.IsAddress(address) || (login.Length > 0 && !HostRules.IsLogin(login))) return null;
        var site = GitSites.Find(address);
        bool git = path.Length > 0 || site is not null;
        // The page of a repository in a browser. ssh has another port there, and only a Git address says that ssh is meant at all.
        if (kind is "https" or "http") return site is not null || path.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? new("git", site?.Address ?? address, 22) { IsGit = true } : null;
        return new(login, site?.Address ?? address, port ?? 22) { IsGit = git, HasPort = port is not null };
    }

    private static bool Number(string text, out int port) => int.TryParse(text, System.Globalization.NumberStyles.None, null, out port) && HostRules.IsPort(port);

    // As a shell splits it, for both worlds: quotes hold a path with spaces together, and a backslash is part of a Windows path unless a space follows.
    private static List<string>? Words(string typed)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        char quote = '\0';
        bool open = false;
        for (int i = 0; i < typed.Length; i++)
        {
            char letter = typed[i];
            if (quote != '\0') { if (letter == quote) quote = '\0'; else word.Append(letter); }
            else if (letter is '"' or '\'') (quote, open) = (letter, true);
            else if (letter == '\\' && i + 1 < typed.Length && typed[i + 1] == ' ') { word.Append(' '); i++; }
            else if (!char.IsWhiteSpace(letter)) word.Append(letter);
            else if (word.Length > 0 || open) { words.Add(word.ToString()); word.Clear(); open = false; }
        }
        if (quote != '\0') return null;
        if (word.Length > 0 || open) words.Add(word.ToString());
        return words;
    }
}
