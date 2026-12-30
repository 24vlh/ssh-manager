using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;

namespace SshManager;

/// <summary>A server that an SSH configuration on this PC describes.</summary>
/// <param name="KeyFiles">Full paths of the private keys it names, in their order.</param>
/// <param name="Through">The server it goes through, as written there.</param>
/// <param name="LeftOut">What the app never takes over, for example ProxyCommand. The person has to know.</param>
public sealed record FoundServer(string Name, string Address, int Port, string Login, IReadOnlyList<string> KeyFiles, string Through, IReadOnlyList<PublicKey> HostKeys, IReadOnlyList<string> LeftOut);

/// <summary>Where the configuration of one account lies: on this PC, or in what a Linux said about itself.</summary>
public abstract class ConfigPlace
{
    /// <summary>The folder .ssh.</summary>
    protected internal abstract string Folder { get; }
    protected internal abstract string Home { get; }
    /// <summary>The full path, or null when it can't be one.</summary>
    protected internal abstract string? Full(string value, string start);
    /// <summary>The text of a file. Empty when it isn't there or can't be read.</summary>
    protected internal abstract string Read(string path);
    /// <summary>The files whose last part fits a pattern with * and ?.</summary>
    protected internal abstract IEnumerable<string> Matching(string pattern);
    protected internal virtual bool IsIn(string path, string folder) => path.StartsWith(Folder + "/" + folder + "/", StringComparison.Ordinal);
    protected internal virtual bool IsSame(string one, string two) => one == two;

    // "~" is the home folder. Other placeholders depend on the connection and are not followed.
    internal string? PathOf(string value, string start)
    {
        // A copy can lie in a folder with any name. Its own keys lie beside it.
        if (value.StartsWith("~/.ssh/", StringComparison.OrdinalIgnoreCase) || value.StartsWith("~\\.ssh\\", StringComparison.OrdinalIgnoreCase)) value = Folder + value[6..];
        if (value == "~" || value.StartsWith("~/", StringComparison.Ordinal) || value.StartsWith("~\\", StringComparison.Ordinal)) value = Home + value[1..];
        value = value.Replace("%d", Home, StringComparison.Ordinal);
        return value.Contains("${", StringComparison.Ordinal) || value.Replace("%%", "", StringComparison.Ordinal).Contains('%') ? null : Full(value.Replace("%%", "%", StringComparison.Ordinal), start);
    }
}

/// <summary>The configuration of this account, or a copy of it in another folder.</summary>
public sealed class ConfigHere(string folder) : ConfigPlace
{
    protected internal override string Folder { get; } = Path.GetFullPath(folder);
    protected internal override string Home => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Folder)) ?? Folder;
    protected internal override string? Full(string value, string start)
    {
        try { return Path.GetFullPath(value.Replace('/', Path.DirectorySeparatorChar), start); }
        catch (ArgumentException) { return null; }
    }

    protected internal override string Read(string path) => SshConfigReader.ReadText(path);
    protected internal override IEnumerable<string> Matching(string pattern)
    {
        try { return [.. Directory.EnumerateFiles(Path.GetDirectoryName(pattern)!, Path.GetFileName(pattern)).Order(StringComparer.Ordinal)]; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    protected internal override bool IsIn(string path, string folder) => path.Contains(Path.DirectorySeparatorChar + folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    protected internal override bool IsSame(string one, string two) => string.Equals(one, two, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

/// <summary>The configuration of a login of a Linux, as <see cref="LinuxKeys.Settings"/> brought it.</summary>
/// <param name="files">The text of each file, by its full path.</param>
public sealed class ConfigOfLinux(string home, IReadOnlyDictionary<string, string> files) : ConfigPlace
{
    protected internal override string Home => home;
    protected internal override string Folder => home.TrimEnd('/') + "/.ssh";
    protected internal override string? Full(string value, string start)
    {
        // The app runs in Windows, whose rules for paths don't fit here.
        var parts = new List<string>();
        foreach (string part in (value.StartsWith('/') ? value : start + "/" + value).Split('/'))
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (part is not ("" or ".")) parts.Add(part);
        return "/" + string.Join('/', parts);
    }

    protected internal override string Read(string path) => files.GetValueOrDefault(path, "");
    protected internal override IEnumerable<string> Matching(string pattern)
    {
        int end = pattern.LastIndexOf('/') + 1;
        return [.. files.Keys.Where(path => path.AsSpan().StartsWith(pattern.AsSpan(0, end), StringComparison.Ordinal) && !path.AsSpan(end).Contains('/') && FileSystemName.MatchesSimpleExpression(pattern.AsSpan(end), path.AsSpan(end), ignoreCase: false)).Order(StringComparer.Ordinal)];
    }
}

/// <summary>What in the settings of one account names a key file.</summary>
/// <param name="Hosts">The names or patterns after Host. An asterisk alone means every server.</param>
/// <param name="Git">The settings of Git, for example "user.signingKey".</param>
/// <param name="IsUsual">Because of its name ssh tries this file at every server by itself.</param>
public sealed record FileUsers(IReadOnlyList<string> Hosts, IReadOnlyList<string> Git, bool IsUsual)
{
    public bool IsNobody => Hosts.Count == 0 && Git.Count == 0 && !IsUsual;
}

/// <summary>
/// Reads which servers a person uses. It only reads text. Asking "ssh -G" instead could start programs that the configuration names.
/// </summary>
public static class SshConfigReader
{
    private const int MostFiles = 64, MostSize = 1024 * 1024;
    private static readonly string[] NeverTaken = ["proxycommand", "localcommand", "remotecommand", "knownhostscommand", "certificatefile", "pkcs11provider", "securitykeyprovider"];

    private sealed record Line(string Key, string[] Values, string[]? Hosts);

    /// <param name="folder">The .ssh folder.</param>
    /// <param name="user">The name that counts where the configuration has none.</param>
    /// <param name="own">The folder that the app itself writes. It is left out.</param>
    public static IReadOnlyList<FoundServer> Read(string folder, string user, string own = SshConfigWriter.Folder) => Read(new ConfigHere(folder), user, own);

    public static IReadOnlyList<FoundServer> Read(ConfigPlace place, string user, string own = SshConfigWriter.Folder)
    {
        ArgumentNullException.ThrowIfNull(place);
        var lines = Lines(place, own);
        string[] names = [.. lines.Where(line => line.Key == "host").SelectMany(line => line.Values).Where(name => HostRules.IsName(name)).Distinct(StringComparer.OrdinalIgnoreCase)];
        var known = new KnownHosts(place.Read(place.Full("known_hosts", place.Folder)!) + "\n" + place.Read(place.Full("known_hosts2", place.Folder)!));
        return [.. names.Select(name => Describe(name, lines, place, user, known)).OfType<FoundServer>()];
    }

    // The names that ssh looks for in .ssh when nobody names a file.
    private static readonly string[] Usual = ["id_rsa", "id_ecdsa", "id_ecdsa_sk", "id_ed25519", "id_ed25519_sk", "id_xmss", "id_dsa"];

    /// <summary>Who names this key file, so that a person knows what stops when it goes.</summary>
    /// <param name="file">The full path of the private file.</param>
    /// <param name="git">The settings of Git of this account, by their name.</param>
    public static FileUsers UsersOf(string file, ConfigPlace place, IEnumerable<KeyValuePair<string, string>> git)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(place);
        // "IdentityFile x.pub" means the key in an agent, and the file beside it when there is none.
        bool IsIt(string value, string start) => place.PathOf(value.Trim('"', '\''), start) is { } path && (place.IsSame(path, file) || place.IsSame(path, file + ".pub"));
        var hosts = Lines(place, SshConfigWriter.Folder).Where(line => line.Key == "identityfile" && line.Values is [var value] && IsIt(value, place.Home)).SelectMany(line => line.Hosts ?? ["*"]).Where(host => !host.StartsWith('!'));
        return new([.. hosts.Distinct(StringComparer.OrdinalIgnoreCase)], [.. git.Where(one => Words(one.Value).Append(one.Value).Any(word => IsIt(word, place.Home))).Select(one => one.Key).Distinct(StringComparer.OrdinalIgnoreCase)],
            Usual.Any(name => place.IsSame(place.Full(name, place.Folder)!, file)));
    }

    private static List<Line> Lines(ConfigPlace place, string own)
    {
        var lines = new List<Line>();
        int files = 0;
        Collect(place.Full("config", place.Folder)!, place, own, [], ref files, lines);
        return lines;
    }

    private static FoundServer? Describe(string name, List<Line> lines, ConfigPlace place, string user, KnownHosts known)
    {
        // The first value counts, as in ssh. Only names of key files add up.
        var here = lines.Where(line => line.Key != "host" && (line.Hosts is null || Fits(name, line.Hosts))).ToArray();
        string First(string key) => here.FirstOrDefault(line => line.Key == key)?.Values.FirstOrDefault() ?? "";
        string address = First("hostname") is { Length: > 0 } host ? host.Replace("%h", name, StringComparison.Ordinal) : name, login = First("user") is { Length: > 0 } own ? own : user;
        int port = int.TryParse(First("port"), out int number) ? number : 22;
        if (!HostRules.IsAddress(address) || !HostRules.IsLogin(login) || !HostRules.IsPort(port)) return null;
        string through = First("proxyjump");
        return new(name, address, port, login,
            [.. here.Where(line => line.Key == "identityfile" && line.Values.Length == 1 && line.Values[0] != "none").Select(line => place.PathOf(line.Values[0], place.Home)).OfType<string>().Distinct()],
            through == "none" ? "" : through, known.Find(address, port), [.. here.Select(line => line.Key).Where(NeverTaken.Contains).Distinct()]);
    }

    private static bool Fits(string name, string[] patterns)
    {
        bool fits = false;
        foreach (string pattern in patterns)
        {
            bool not = pattern.StartsWith('!');
            if (!FileSystemName.MatchesSimpleExpression(not ? pattern[1..] : pattern, name, ignoreCase: true)) continue;
            if (not) return false;
            fits = true;
        }
        return fits;
    }

    private static void Collect(string path, ConfigPlace place, string own, string[]? hosts, ref int files, List<Line> to)
    {
        if (++files > MostFiles) return;
        // An empty list means: outside of any Host block, so for every server. A block of the kind Match is never followed, because it can start programs.
        string[]? now = hosts is [] ? null : hosts;
        bool skip = false;
        foreach (string raw in place.Read(path).Split('\n'))
        {
            if (Words(raw) is not [var key, .. var values] || values.Length == 0) continue;
            key = key.ToLowerInvariant();
            if (key == "match") { skip = true; continue; }
            if (key == "host") { (skip, now) = (false, values); to.Add(new(key, values, null)); continue; }
            if (skip) continue;
            if (key != "include") { to.Add(new(key, values, now)); continue; }
            foreach (string value in values)
                foreach (string file in Matching(value, place).Where(file => !place.IsIn(file, own)))
                    Collect(file, place, own, now ?? [], ref files, to);
        }
    }

    private static IEnumerable<string> Matching(string value, ConfigPlace place) =>
        place.PathOf(value, place.Folder) is not { } path ? [] : path[(path.LastIndexOfAny(['/', '\\']) + 1)..].AsSpan().ContainsAny('*', '?') ? place.Matching(path) : [path];

    // One line as ssh takes it apart: key and values with spaces or one "=", quotes hold a value together, # begins a remark.
    internal static string[] Words(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        bool quoted = false, any = false, equals = false;
        void End() { if (any) words.Add(word.ToString()); word.Clear(); any = false; }
        foreach (char letter in line.TrimEnd('\r'))
        {
            if (letter == '"') { quoted = !quoted; any = true; }
            else if (!quoted && letter == '#' && !any) break;
            else if (!quoted && (letter is ' ' or '\t' or '\f')) End();
            else if (!quoted && letter == '=' && !equals && words.Count == (any ? 0 : 1)) { equals = true; End(); }
            else { word.Append(letter); any = true; }
        }
        End();
        return quoted ? [] : [.. words];
    }

    internal static string ReadText(string path)
    {
        try { return new FileInfo(path) is { Exists: true, Length: <= MostSize } ? File.ReadAllText(path) : ""; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return ""; }
    }
}

/// <summary>The keys of servers that this PC has met, also where the names are hidden.</summary>
public sealed class KnownHosts
{
    private readonly List<(string[] Names, PublicKey Key)> lines = [];
    private readonly HashSet<PublicKey> revoked = [];

    public KnownHosts(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (string line in text.Split('\n'))
        {
            string[] parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string mark = parts.Length > 0 && parts[0].StartsWith('@') ? parts[0] : "";
            if (mark.Length > 0) parts = parts[1..];
            if (parts.Length < 3 || parts[0].StartsWith('#') || !PublicKey.TryReadBase64(parts[2], out var key) || key.Type != parts[1]) continue;
            // A key that signs others is no key of a server.
            if (mark == "@revoked") revoked.Add(key);
            else if (mark.Length == 0) lines.Add((parts[0].Split(','), key));
        }
    }

    public IReadOnlyList<PublicKey> Find(string address, int port = 22)
    {
        string name = Name(address, port);
        return [.. lines.Where(line => line.Names.Any(pattern => Fits(pattern, name))).Select(line => line.Key).Where(key => !revoked.Contains(key)).Distinct()];
    }

    internal static string Name(string address, int port) => port == 22 ? address.ToLowerInvariant() : $"[{address.ToLowerInvariant()}]:{port}";

    private static bool Fits(string pattern, string name)
    {
        if (!pattern.StartsWith("|1|", StringComparison.Ordinal)) return string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase);
        string[] parts = pattern.Split('|');
#pragma warning disable CA5350 // ssh hides the names this way.
        try { return parts.Length == 4 && HMACSHA1.HashData(Convert.FromBase64String(parts[2]), Encoding.ASCII.GetBytes(name)).AsSpan().SequenceEqual(Convert.FromBase64String(parts[3])); }
#pragma warning restore CA5350
        catch (FormatException) { return false; }
    }
}
