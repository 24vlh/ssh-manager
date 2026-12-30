using System.Collections.Immutable;

namespace SshManager;

/// <summary>
/// Which public keys a new server gets to see. A public key opens nothing, but it tells who somebody is: whoever runs the server could look the key of a Git site up
/// and find the account. So it sees only keys that the person uses for servers anyway, and never more than ssh allows in one go. When there is none yet and the vault has only one key, that
/// one goes, because a choice of one is no question. With more keys the person chooses.
/// </summary>
/// <param name="Keys">The entries of the keys, the likeliest first.</param>
/// <param name="Others">The keys that the person can still choose by hand.</param>
public sealed record KeyOffer(ImmutableArray<Entry> Keys, ImmutableArray<Entry> Others)
{
    /// <summary>OpenSSH ends a connection after six attempts. One is left for something else.</summary>
    public const int Most = 5;

    /// <param name="entries">Everything in the vault.</param>
    /// <param name="signs">The entries of the keys that sign for Git on this PC.</param>
    /// <param name="address">The new server. A key that opens another login there comes first.</param>
    /// <param name="named">The key that the person named in the line, if the vault has it. Then the server sees only this one.</param>
    public static KeyOffer For(IEnumerable<Entry> entries, IEnumerable<string> signs, string address, PublicKey? named = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(signs);
        var all = entries.ToArray();
        var usable = all.Where(entry => entry.Current.Key is { PrivateFile: not null } key && PublicKey.TryReadBase64(key.Public, out var shown) && shown.IsKnown).ToArray();
        ImmutableArray<Entry> keys;
        if (named is not null) keys = [.. usable.Where(entry => entry.Current.Key!.Public == named.Base64).Take(1)];
        else
        {
            var servers = all.Select(entry => entry.Current.Server).OfType<ServerEntry>().ToArray();
            var git = servers.Where(server => server.IsGit).Select(server => server.Key).Concat(signs).ToHashSet();
            // Two entries can hold the same key. If one of them is for Git, the other tells the same.
            var told = usable.Where(entry => git.Contains(entry.Id)).Select(entry => entry.Current.Key!.Public).ToHashSet();
            keys =
            [
                .. usable.Where(entry => !told.Contains(entry.Current.Key!.Public))
                    .Select(entry => (Entry: entry, Uses: servers.Where(server => server.Key == entry.Id).ToArray())).Where(key => key.Uses.Length > 0)
                    .OrderByDescending(key => key.Uses.Any(server => string.Equals(server.Address, address, StringComparison.OrdinalIgnoreCase))).ThenByDescending(key => key.Uses.Length)
                    .ThenBy(key => key.Entry.Current.Key!.Name, StringComparer.OrdinalIgnoreCase).ThenBy(key => key.Entry.Id, StringComparer.Ordinal)
                    .Select(key => key.Entry).DistinctBy(entry => entry.Current.Key!.Public).Take(Most)
            ];
            if (keys.IsEmpty && usable.DistinctBy(entry => entry.Current.Key!.Public).ToArray() is [var only] && !told.Contains(only.Current.Key!.Public)) keys = [only];
        }
        return new(keys, [.. usable.Except(keys)]);
    }
}
