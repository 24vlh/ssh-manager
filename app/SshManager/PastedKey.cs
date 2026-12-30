using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace SshManager.Window;

/// <summary>
/// A server key that a person copied from the page of a provider, compared with every kind that the server has. Only a whole key that is another one is a warning.
/// Half a key, or one in a form that can't be compared, says so. Otherwise a mistake in copying would look like an attack.
/// </summary>
/// <param name="Same">The key of the server that it is.</param>
/// <param name="Wrong">What is wrong with it, or empty.</param>
/// <param name="IsAnother">It is a whole key, and none of these.</param>
internal sealed partial record PastedKey(ServerKey? Same, string Wrong, bool IsAnother = false)
{
    [GeneratedRegex("(?<![A-Za-z0-9+/])[A-Za-z0-9+/]{43}(?![A-Za-z0-9+/])")] private static partial Regex Fingerprint();
    [GeneratedRegex("AAAA[A-Za-z0-9+/]{40,}={0,2}")] private static partial Regex PublicKey();
    [GeneratedRegex("([0-9a-fA-F]{2}:){15}[0-9a-fA-F]{2}")] private static partial Regex Older();

    public static PastedKey Compare(string text, ImmutableArray<ServerKey> keys)
    {
        if (string.IsNullOrWhiteSpace(text)) return new(null, "");
        // Providers show the fingerprint alone, in a line with its size and kind, or the whole public key.
        var whole = PublicKey().Match(text);
        string[] found = whole.Success ? [Of(whole.Value)] : [.. Fingerprint().Matches(text).Select(match => match.Value)];
        if (keys.FirstOrDefault(key => found.Contains(key.Value.Replace("SHA256:", "", StringComparison.Ordinal))) is { } same) return new(same, "");
        if (found.Length > 0) return new(null, T("The server has no such key. Don't go on."), IsAnother: true);
        return new(null, Older().IsMatch(text) ? T("This is an older form that we can't compare. Look for the one that begins with SHA256.") : T("This isn't a whole server key. It begins with SHA256 and has 43 signs after that."));
    }

    private static string Of(string publicKey)
    {
        try { return Convert.ToBase64String(SHA256.HashData(Convert.FromBase64String(publicKey))).TrimEnd('='); }
        catch (FormatException) { return ""; }
    }
}
