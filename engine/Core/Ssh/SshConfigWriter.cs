using System.Globalization;
using System.Text;

namespace SshManager;

/// <summary>Who opens the keys for the ssh of a login in a Linux.</summary>
public enum LinuxWay
{
    /// <summary>The app, as long as the vault is open. No private key has to lie in the Linux.</summary>
    App,
    /// <summary>ssh reads a key file of the login and asks for its passphrase each time.</summary>
    EachTime,
    /// <summary>ssh reads a key file of the login, and an agent of this login keeps the key open until the Linux stops.</summary>
    UntilItStops
}

/// <summary>Which key files lie in .ssh of the account that reads a configuration.</summary>
/// <param name="Files">The names of the files, by the ID of the key in the vault.</param>
public sealed record KeysOfLogin(LinuxWay Way, IReadOnlyDictionary<string, string> Files)
{
    /// <summary>So many minutes a key stays open that ssh opened once, or 0 until the Linux stops.</summary>
    public int Minutes { get; init; }
    public static KeysOfLogin None { get; } = new(LinuxWay.App, new Dictionary<string, string>());

    /// <summary>The file as Git and a shell name it, or null when there is none or its name can't stand in a configuration.</summary>
    internal string? FileOf(string key) => Files.TryGetValue(key, out string? file) && !file.Any(letter => char.IsControl(letter) || letter is '"' or '\\' or '/' or '$') ? "~/.ssh/" + file : null;
    internal string? ForSsh(string key) => FileOf(key) is { } file ? $"\"{file.Replace("%", "%%", StringComparison.Ordinal)}\"" : null;
}

/// <summary>
/// The files of the app's folder beside the SSH configuration. They hold names, addresses and public keys, never a secret. ssh reads them, finds the public key
/// that belongs to a server and asks the app to sign.
/// </summary>
public static class SshConfigWriter
{
    public const string Folder = "jsy-ssh-manager", IncludeLine = $"Include {Folder}/config";
    private const string Mark = "# Written by SSH Manager. The next change in the app replaces this file.\n";

    /// <param name="agent">The pipe or socket of the app, for example "//./pipe/…". Slashes, because ssh would swallow backslashes.</param>
    /// <param name="folder">How ssh finds the folder of these files, for example "~/.ssh/jsy-ssh-manager".</param>
    /// <param name="forFolders">The entries of the Git accounts that count in single folders. Each gets a configuration of its own.</param>
    /// <param name="ofComputer">The configuration for all accounts of this PC, with slashes. ssh leaves it out when it is given a file, so the file names it.</param>
    /// <param name="own">Which key files the account has itself. A server then opens with them too, also while the vault is locked.</param>
    /// <param name="hidden">The entries of the servers whose names the person took out of this place. Whoever types such a name gets what ssh says without us.</param>
    /// <returns>File names with their content.</returns>
    public static IReadOnlyDictionary<string, string> Build(IEnumerable<Entry> entries, string agent, string folder, IEnumerable<string>? forFolders = null, string ofComputer = "", KeysOfLogin? own = null, IReadOnlySet<string>? hidden = null)
    {
        own ??= KeysOfLogin.None;
        if (agent.AsSpan().ContainsAny(" \t\r\n\"%\\") || folder.AsSpan().ContainsAny(" \t\r\n\"%\\") || ofComputer.AsSpan().ContainsAny("\r\n\"%\\")) throw new Problem(Reason.NameNotAllowed, "folder");
        var all = entries.ToArray();
        var keys = all.Where(entry => entry.Current.Key is { Public.Length: > 0, IsWhole: true }).ToDictionary(entry => entry.Id, entry => entry.Current.Key!);
        // A name that can't stand in a configuration is left out as a whole. The app says so beside the server.
        var servers = all.Where(entry => entry.Current.Server is { } server && IsGood(server)).ToDictionary(entry => entry.Id, entry => entry.Current.Server!);
        var files = new Dictionary<string, string>();
        var config = new StringBuilder(Mark);
        var known = new StringBuilder(Mark);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string NameOf(string id) => hidden?.Contains(id) == true ? ServerName.Hidden(id) : servers[id].Name;
        foreach (var (id, server) in servers.OrderBy(pair => pair.Value.Name, StringComparer.OrdinalIgnoreCase).ThenBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!names.Add(server.Name)) continue;
            // Someone who types the address gets the same settings. If several entries have it, the person has said which one counts.
            var there = servers.Values.Where(other => string.Equals(other.Address, server.Address, StringComparison.OrdinalIgnoreCase)).ToArray();
            bool counts = there.Length == 1 || (server.IsForAddress && there.Count(other => other.IsForAddress) == 1);
            bool isTyped = counts && !string.Equals(server.Name, server.Address, StringComparison.OrdinalIgnoreCase) && !servers.Values.Any(other => string.Equals(other.Name, server.Address, StringComparison.OrdinalIgnoreCase));
            // Git and the server can share an address. ssh collects keys from every part that fits, so for the login of Git only the part of the site fits.
            var site = server.IsGit ? null : SiteAt(server.Address);
            bool isNamedSo = string.Equals(server.Name, server.Address, StringComparison.OrdinalIgnoreCase);
            // An address counts only when the person types it. With a "Match final", as in Fedora, ssh reads everything once more, and "Host" then means the address that it found. So it would fit every other
            // server at this address too. The line "Host" stays for the name, also an empty one, because other programs list the servers by it.
            if (hidden?.Contains(id) == true)
            {
                Say(config, "Host " + NameOf(id), server);
                isNamedSo = false;
            }
            else if (isNamedSo) config.Append(CultureInfo.InvariantCulture, $"\nHost {server.Name}\n");
            else Say(config, "Host " + server.Name, server);
            if (isTyped || isNamedSo) Say(config, $"Match originalhost {server.Address}" + (site is null || site.Login == server.Login ? "" : $" !user {site.Login}"), server);
            // The line for git clone names the address, so that leads to the site also when its own name is another one.
            if (server.IsGit && !isTyped && !isNamedSo && SiteAt(server.Address) == server && !servers.Values.Any(other => other != server && other.Login == server.Login && !other.IsGit && string.Equals(other.Address, server.Address, StringComparison.OrdinalIgnoreCase)))
                Say(config, $"Match originalhost {server.Address} user {server.Login}", server);
            foreach (var host in server.HostKeys)
                if (PublicKey.TryReadBase64(host.Public, out var trusted)) known.Append(CultureInfo.InvariantCulture, $"{KnownHosts.Name(server.Address, server.Port)} {trusted.Type} {trusted.Base64}\n");
        }
        foreach (string id in forFolders ?? [])
        {
            if (!servers.TryGetValue(id, out var site) || site.Key is null || !keys.ContainsKey(site.Key)) continue;
            // In that folder the address leads to this account and to nothing else. ssh collects keys from every part that fits, so the rest must not fit.
            var its = new StringBuilder(Mark);
            Say(its, "Host " + (string.Equals(site.Name, site.Address, StringComparison.OrdinalIgnoreCase) ? site.Name : $"{site.Address} {site.Name}"), site);
            its.Append(CultureInfo.InvariantCulture, $"\nMatch originalhost *,!{site.Address},!{site.Name}\n  Include config\n");
            if (ofComputer.Length > 0) its.Append(CultureInfo.InvariantCulture, $"  Include \"{ofComputer}\"\n");
            files[ForFolder(id)] = its.ToString();
        }
        files["agent"] = agent + "\n";
        files["config"] = config.ToString();
        files["known_hosts"] = known.ToString();
        return files;

        // The account that counts at this address outside of single folders.
        ServerEntry? SiteAt(string address)
        {
            var sites = servers.Values.Where(other => other.IsGit && string.Equals(other.Address, address, StringComparison.OrdinalIgnoreCase)).ToArray();
            return sites.Length == 1 ? sites[0] : sites.Where(other => other.IsForAddress).Take(2).ToArray() is [var one] ? one : null;
        }

        void Say(StringBuilder to, string header, ServerEntry server)
        {
            var key = server.Key is { } id ? keys.GetValueOrDefault(id) : null;
            to.Append(CultureInfo.InvariantCulture, $"\n{header}\n  HostName {server.Address}\n  Port {server.Port}\n  User {server.Login}\n");
            if (key is not null && PublicKey.TryReadBase64(key.Public, out var shown))
            {
                string? there = own.ForSsh(server.Key!);
                if (own.Way != LinuxWay.EachTime) to.Append(CultureInfo.InvariantCulture, $"  IdentityAgent {agent}\n");
                if (own.Way == LinuxWay.App)
                {
                    string file = server.Key + ".pub";
                    files[file] = shown.Line() + "\n";
                    to.Append(CultureInfo.InvariantCulture, $"  IdentityFile {folder}/{file}\n");
                }
                // After the app, so ssh reads the file only when the app didn't open the key.
                if (there is not null) to.Append(CultureInfo.InvariantCulture, $"  IdentityFile {there}\n");
                // Without a file of its own the login goes on as if this server had no key, with whatever ssh finds there by itself.
                if (own.Way == LinuxWay.App || there is not null) to.Append("  IdentitiesOnly yes\n");
            }
            if (server.Through is { } way && servers.TryGetValue(way, out var first) && first != server) to.Append(CultureInfo.InvariantCulture, $"  ProxyJump {NameOf(way)}\n");
            // Each entry says these itself, so that settings of the person for all servers can't change them.
            to.Append(CultureInfo.InvariantCulture, $"  UserKnownHostsFile {folder}/known_hosts\n  GlobalKnownHostsFile none\n  StrictHostKeyChecking yes\n  UpdateHostKeys no\n  AddKeysToAgent {(own.Way == LinuxWay.UntilItStops ? "yes" : "no")}\n  ForwardAgent {(server.MayForward && key is not null && own.Way != LinuxWay.EachTime ? "yes" : "no")}\n  ControlMaster no\n  ControlPath none\n");
        }
    }

    /// <summary>The name of the configuration for a Git account that counts in single folders.</summary>
    public static string ForFolder(string entry) => $"git-{entry}.ssh";

    /// <summary>The configuration for a Git that uses the app while the ssh in a terminal doesn't. Our servers come first, and everything else is as the person has it.</summary>
    /// <param name="ofComputer">The configuration for all accounts of this PC, with slashes, or empty.</param>
    public static string ForGit(string ofComputer) => Mark + $"{IncludeLine}\nInclude config\n" + (ofComputer.Length > 0 ? $"Include \"{ofComputer}\"\n" : "");

    /// <summary>Whose signatures Git shows as good: each address of the person with the key that signs for it.</summary>
    /// <param name="usual">The key that signs outside of the folders with an account of their own. It counts for every address, because Git's own settings say which one that is.</param>
    public static string AllowedSigners(IEnumerable<(string Address, PublicKey Key)> people, PublicKey? usual = null)
    {
        ArgumentNullException.ThrowIfNull(people);
        return Mark + (usual is null ? "" : $"* namespaces=\"git\" {usual.Line()}\n") + string.Concat(people.Select(one => HostRules.IsMail(one.Address) ? $"{one.Address} namespaces=\"git\" {one.Key.Line()}\n" : throw new Problem(Reason.NameNotAllowed, "address")));
    }

    /// <summary>The person's own configuration with our line on top. Everything else stays as it is, down to the line ends.</summary>
    public static string WithInclude(string config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (HasInclude(config)) return config;
        string end = config.Contains("\r\n", StringComparison.Ordinal) || config.Length == 0 && OperatingSystem.IsWindows() ? "\r\n" : "\n";
        int mark = MarkOf(config);
        return config[..mark] + IncludeLine + end + (config.Length > mark ? end : "") + config[mark..];
    }

    public static string WithoutInclude(string config)
    {
        ArgumentNullException.ThrowIfNull(config);
        int at = config.IndexOf(IncludeLine, StringComparison.Ordinal);
        if (at < 0) return config;
        int end = at + IncludeLine.Length;
        // The empty line below it was ours too.
        for (int i = 0; i < 2 && end < config.Length && config[end] is '\r' or '\n'; i++) end += config[end] == '\r' && end + 1 < config.Length && config[end + 1] == '\n' ? 2 : 1;
        return config[..at] + config[end..];
    }

    /// <summary>Our line works only before the first Host or Match, because it would belong to that block otherwise.</summary>
    public static bool HasInclude(string config)
    {
        ArgumentNullException.ThrowIfNull(config);
        foreach (string line in config[MarkOf(config)..].Split('\n'))
            switch (SshConfigReader.Words(line))
            {
                case [var key, ..] when key.Equals("Host", StringComparison.OrdinalIgnoreCase) || key.Equals("Match", StringComparison.OrdinalIgnoreCase): return false;
                case [var key, var value] when key.Equals("Include", StringComparison.OrdinalIgnoreCase) && value == $"{Folder}/config": return true;
            }
        return false;
    }

    // The mark of UTF-8 that some editors put first, read as text or as single bytes.
    private static int MarkOf(string config) => config.StartsWith('\uFEFF') ? 1 : config.StartsWith("\u00EF\u00BB\u00BF", StringComparison.Ordinal) ? 3 : 0;

    private static bool IsGood(ServerEntry server)
    {
        try { HostRules.Check(server); return true; }
        catch (Problem) { return false; }
    }
}
