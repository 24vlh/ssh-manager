namespace SshManager;

/// <summary>What a copy of a key did in the other vault.</summary>
/// <param name="Name">What the key is called there.</param>
/// <param name="WasThere">The other vault had the private half already. Only files that it did not have came along.</param>
/// <param name="Servers">The servers that came along, by their names there.</param>
/// <param name="Known">Servers that the other vault knows already. They stay there as they are.</param>
public sealed record KeyCopied(string Name, bool WasThere, IReadOnlyList<string> Servers, IReadOnlyList<string> Known);

/// <summary>One key goes into another vault and stays in this one. Its passphrases and all its files go along, and its servers when the person wants that.</summary>
public static class KeyCopy
{
    public static KeyCopied To(Vault from, Vault to, string key, bool withServers)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (from.Id == to.Id) throw new Problem(Reason.AlreadyThere, to.Name);
        var all = from.Entries.ToArray();
        if (all.FirstOrDefault(entry => entry.Id == key)?.Current.Key is not { IsWhole: true } own) throw new Problem(Reason.Missing);
        var known = PublicKey.TryReadBase64(own.Public, out var read) ? read : null;
        KeyCopied? done = null;
        to.Change(draft =>
        {
            string FreeName(string wanted, string between, Func<EntryVersion, string?> nameOf)
            {
                var taken = draft.Entries.Select(entry => nameOf(entry.Current)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
                string name = wanted;
                for (int number = 2; taken.Contains(name); number++) name = FormattableString.Invariant($"{wanted}{between}{number}");
                return name;
            }

            var copy = Bring(from, draft, own);
            string id, name;
            bool wasThere = false;
            if (draft.Entries.Whole(known) is { Current.Key: { } there } same)
            {
                (id, name, wasThere) = (same.Id, there.Name, true);
                // It keeps how it opens there, and gets only files that it does not have.
                if (draft.Together(there, copy) is var more && more.Others.Length > there.Others.Length) draft.Change(same, more);
            }
            else if (draft.Entries.Half(known) is { Current.Key: { } half } waiting)
            {
                (id, name) = (waiting.Id, half.Name);
                draft.Change(waiting, copy with { Name = name, PublicFile = copy.PublicFile ?? half.PublicFile });
            }
            else
            {
                name = FreeName(own.Name, " ", state => state.Key?.Name);
                id = draft.Add(copy with { Name = name });
            }
            var came = new List<string>();
            var stayed = new List<string>();
            var places = new Dictionary<string, string>();
            if (withServers) foreach (var entry in all.Where(entry => entry.Current.Server?.Key == key)) Place(entry);
            done = new(name, wasThere, came, stayed);

            // A server behind another one is reached only through that one, so it comes along too, also when its key is not there.
            string Place(Entry entry)
            {
                if (places.TryGetValue(entry.Id, out string? at)) return at;
                var server = entry.Current.Server!;
                bool isOurs = server.Key == key;
                string? its = isOurs ? id : server.Key is { } other && from.Find(other)?.Current.Key is { } with && PublicKey.TryReadBase64(with.Public, out var shown) ? draft.Entries.Whole(shown)?.Id : null;
                // Two accounts at one site differ only in their key.
                var before = draft.Entries.FirstOrDefault(one => one.Current.Server is { } here && here.Port == server.Port && here.Login == server.Login && string.Equals(here.Address, server.Address, StringComparison.OrdinalIgnoreCase) && (!server.IsGit || here.Key == its));
                if (before is not null)
                {
                    stayed.Add(before.Current.Server!.Name);
                    return places[entry.Id] = before.Id;
                }
                // Should two ever lead to each other, this one is not waited for.
                string? through = server.Through is { } gate && from.Find(gate) is { Current.Server: not null } first && first.Id != entry.Id && first.Current.Server!.Through != entry.Id ? Place(first) : null;
                string called = FreeName(server.Name, "-", state => state.Server?.Name);
                bool isFirst = draft.Entries.All(one => !string.Equals(one.Current.Server?.Address, server.Address, StringComparison.OrdinalIgnoreCase));
                came.Add(called);
                return places[entry.Id] = draft.Add(server with { Name = called, Key = its, Through = through, IsForAddress = server.IsForAddress && isFirst });
            }
        });
        return done!;
    }

    /// <summary>The key with its files and passphrases as blobs of the other vault.</summary>
    internal static KeyEntry Bring(Vault from, Draft draft, KeyEntry key) => key with
    {
        PrivateFile = Bring(from, draft, key.PrivateFile), PublicFile = Bring(from, draft, key.PublicFile), Passphrase = Bring(from, draft, key.Passphrase),
        Others = [.. key.Others.Select(one => one with { File = Bring(from, draft, one.File)!, Passphrase = Bring(from, draft, one.Passphrase) })]
    };

    private static StoredFile? Bring(Vault from, Draft draft, StoredFile? file) => file is null ? null : file with { Blob = Bring(from, draft, file.Blob)! };

    private static string? Bring(Vault from, Draft draft, string? blob)
    {
        if (blob is null) return null;
        using var open = from.Read(blob);
        return draft.Store(open.Bytes);
    }
}
