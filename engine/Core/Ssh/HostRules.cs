using System.Text.RegularExpressions;

namespace SshManager;

/// <summary>
/// Which names may go into an SSH configuration. A name that carries a space, a quote, a percent sign, a line end or a leading dash could become an option or a
/// command, so these are refused wherever a name comes from: typed, brought in, put together or written.
/// </summary>
public static partial class HostRules
{
    [GeneratedRegex(@"\A[A-Za-z0-9_][A-Za-z0-9._-]{0,62}\z")] private static partial Regex Name();
    [GeneratedRegex(@"\A(?=.{1,253}\z)[A-Za-z0-9_]([A-Za-z0-9_-]{0,62})(\.[A-Za-z0-9_][A-Za-z0-9_-]{0,62})*\.?\z")] private static partial Regex Host();
    [GeneratedRegex(@"\A[A-Za-z0-9_][A-Za-z0-9._@\\+$-]{0,103}\z")] private static partial Regex Login();

    /// <summary>What a person types after ssh, for example "home-server".</summary>
    public static bool IsName(string text) => Name().IsMatch(text);
    public static bool IsLogin(string text) => Login().IsMatch(text);
    public static bool IsAddress(string text) => Host().IsMatch(text) || (text.Contains(':') && !text.Contains('%') && System.Net.IPAddress.TryParse(text, out _));

    /// <summary>The address in a commit. It goes into files of ssh and Git, where these signs mean something.</summary>
    public static bool IsMail(string text) => text is { Length: > 2 and <= 254 } && text.IndexOf('@') > 0 && !text.EndsWith('@') && !text.Any(letter => char.IsControl(letter) || char.IsWhiteSpace(letter) || "\",*?!<>#".Contains(letter));

    /// <summary>The name in a commit. Git drops some signs without saying so, so they are refused.</summary>
    public static bool IsPerson(string text) => text is { Length: > 0 and <= 200 } && text.Trim().Length == text.Length && !text.Any(letter => char.IsControl(letter) || "<>".Contains(letter));

    public static bool IsPort(int port) => port is > 0 and < 65536;

    /// <summary>Throws with the part that can't be used.</summary>
    public static void Check(ServerEntry server)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!IsName(server.Name)) throw new Problem(Reason.NameNotAllowed, "name");
        if (!IsAddress(server.Address)) throw new Problem(Reason.NameNotAllowed, "address");
        if (!IsLogin(server.Login)) throw new Problem(Reason.NameNotAllowed, "login");
        if (!IsPort(server.Port)) throw new Problem(Reason.NameNotAllowed, "port");
    }
}
