namespace SshManager;

/// <summary>What the ssh of one account makes of the name of a server.</summary>
public enum NameFound
{
    /// <summary>Nothing leads this name anywhere.</summary>
    Missing,
    /// <summary>Our lines are there, and they count.</summary>
    Written,
    /// <summary>Lines of somebody else lead it to another place.</summary>
    Other,
    /// <summary>ssh gives no answer, because it isn't there or can't read its settings.</summary>
    Unclear
}

/// <param name="Said">Where the name leads, or what ssh said when it gives no answer.</param>
public sealed record NameThere(NameFound Found, string Said);

/// <summary>Asks ssh itself what a name means to it. It connects to nothing. Whoever reads only our own file would miss that another program has changed the settings above it.</summary>
public static class ServerName
{
    /// <summary>A server whose name the person took out of one place. Other servers can still lead through it, so its lines stay under a name that nobody types.</summary>
    public static string Hidden(string entry) => "ssh-manager-" + entry;

    public static IReadOnlyList<string> Words(string name) => ["-G", "--", HostRules.IsName(name) ? name : throw new Problem(Reason.NameNotAllowed, name)];

    /// <summary>The same question in a Linux.</summary>
    public static string Script(string name) => $"LC_ALL=C ssh {string.Join(' ', Words(name).Select(word => $"'{word}'"))} 2>&1 || true\n";

    public static NameThere Read(string said, ServerEntry server)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(server);
        string[] lines = [.. said.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
        string Of(string word) => lines.FirstOrDefault(line => line.StartsWith(word + " ", StringComparison.OrdinalIgnoreCase)) is { } line ? line[(word.Length + 1)..] : "";
        string host = Of("hostname"), user = Of("user"), port = Of("port");
        if (host.Length == 0) return new(NameFound.Unclear, lines.FirstOrDefault() ?? "");
        // Only our own lines name this file, so a server whose name is its address isn't taken for written.
        bool isOurs = Of("userknownhostsfile").Contains($"{SshConfigWriter.Folder}/known_hosts", StringComparison.Ordinal);
        string where = $"{user}@{host}" + (port == "22" ? "" : ":" + port);
        bool IsSame(string one, string two) => string.Equals(one, two, StringComparison.OrdinalIgnoreCase);
        if (isOurs && IsSame(host, server.Address) && user == server.Login && port == server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)) return new(NameFound.Written, where);
        return IsSame(host, server.Name) ? new(NameFound.Missing, "") : new(NameFound.Other, where);
    }
}
