using System.Diagnostics.CodeAnalysis;

namespace SshManager;

/// <summary>The address of a repository on a known Git site. These sites have the same repositories under SSH and HTTPS.</summary>
/// <param name="Path">For example "mira/notes.git".</param>
/// <param name="HoldsLogin">A name, a password or a token stands in the address. Whoever sees it could use it.</param>
public sealed record GitAddress(GitSite Site, string Path, bool IsSsh, bool HoldsLogin = false)
{
    /// <summary>False for another site, another port or a name that only the person's own ssh knows. Nobody can say there where the other way leads.</summary>
    public static bool TryRead(string? address, [NotNullWhen(true)] out GitAddress? read)
    {
        read = null;
        if (address is null || address.Length > 2000 || address.Any(letter => char.IsControl(letter) || letter == ' ')) return false;
        string path, host, login = "";
        bool isSsh = true;
        if (address.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "ssh") || uri.Query.Length + uri.Fragment.Length > 0) return false;
            isSsh = uri.Scheme == "ssh";
            if (isSsh ? uri.Port is not (-1 or 22) || uri.UserInfo != "git" : uri.Port != 443) return false;
            (host, login) = (uri.Host, isSsh ? "" : uri.UserInfo);
            // The letters of the address itself, because Uri writes some of them in another way.
            int from = address.IndexOf('/', address.IndexOf("://", StringComparison.Ordinal) + 3);
            path = from < 0 ? "" : address[from..];
        }
        else if (address.Split(':', 2) is [['g', 'i', 't', '@', .. var name], var rest]) (host, path) = (name, rest);
        else return false;
        path = path.Trim('/');
        if (GitSites.Find(host) is not { } site || path.Length == 0 || !path.Contains('/', StringComparison.Ordinal) || path.StartsWith('-')) return false;
        read = new(site, path, isSsh, login.Length > 0);
        return true;
    }

    public string Ssh => $"git@{Site.Address}:{Path}";
    public string Https => $"https://{Site.Address}/{Path}";
    /// <summary>The address for people, without a password or a token in it.</summary>
    public string Shown => HoldsLogin ? $"https://…@{Site.Address}/{Path}" : IsSsh ? Ssh : Https;
}
