namespace SshManager;

public enum Difference { OnlyThere, OnlyHere, Changed }

/// <summary>One entry that is not the same in two vaults.</summary>
public sealed record DifferenceLine(Difference Kind, EntryVersion? Here, EntryVersion? There, bool WasRemovedHere)
{
    /// <summary>The ID of the entry here, or in the other vault when this one doesn't have it.</summary>
    public string Id { get; init; } = "";
    public string Name => (There ?? Here)!.Key?.Name ?? (There ?? Here)!.Server?.Name ?? "";
    public bool IsKey => (There ?? Here)!.Key is not null;
}

/// <summary>
/// The open vault beside a backup or another vault. Nothing is taken over by itself. Entries of the same vault are found by their ID, others by what they are:
/// a key by its public key, a server by its login and address.
/// </summary>
public sealed class Comparison
{
    private readonly Vault here, there;
    public IReadOnlyList<DifferenceLine> Lines { get; }

    /// <summary>The other one is a copy of this vault, for example a backup.</summary>
    public bool IsSameVault { get; }

    public Comparison(Vault here, Vault there)
    {
        (this.here, this.there) = (here ?? throw new ArgumentNullException(nameof(here)), there ?? throw new ArgumentNullException(nameof(there)));
        IsSameVault = here.Id == there.Id;
        var mine = here.Entries.ToList();
        var lines = new List<DifferenceLine>();
        foreach (var other in there.Entries)
        {
            var own = mine.FirstOrDefault(entry => IsSameVault && entry.Id == other.Id) ?? mine.FirstOrDefault(entry => What(entry.Current) is { Length: > 0 } what && what == What(other.Current));
            if (own is null)
            {
                lines.Add(new(Difference.OnlyThere, null, other.Current, here.Data.Entries.Any(entry => entry.IsRemoved && entry.Id == other.Id)) { Id = other.Id });
                continue;
            }
            mine.Remove(own);
            if (!Same(own.Current, other.Current)) lines.Add(new(Difference.Changed, own.Current, other.Current, false) { Id = own.Id });
        }
        lines.AddRange(mine.Select(entry => new DifferenceLine(Difference.OnlyHere, entry.Current, null, false) { Id = entry.Id }));
        Lines = [.. lines.OrderBy(line => line.Kind).ThenByDescending(line => line.IsKey).ThenBy(line => line.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Take the state of the other vault for these lines. Files and passphrases come along, and a server finds its key again.</summary>
    public void Take(IEnumerable<DifferenceLine> lines) => Take(here, lines.Select(line => (this, line)));

    /// <summary>The same with lines from several copies. They come together or not at all.</summary>
    public static void Take(Vault here, IEnumerable<(Comparison From, DifferenceLine Line)> chosen)
    {
        ArgumentNullException.ThrowIfNull(here);
        // Keys first, then servers that others go through, so that each can be named.
        var wanted = chosen.Where(one => one.Line.There is not null).OrderByDescending(one => one.Line.IsKey).ThenBy(one => one.Line.There!.Server?.Through is null ? 0 : 1).ToArray();
        here.Change(draft =>
        {
            // By the copy: where an entry of it stands here now.
            var places = wanted.Select(one => one.From).Distinct().ToDictionary(from => from, _ => new Dictionary<string, string>());
            foreach (var (from, line) in wanted) from.Put(draft, places[from], line);
        });
    }

    private void Put(Draft draft, Dictionary<string, string> places, DifferenceLine line)
    {
        var state = line.There!;
        string id = IsSameVault || line.Kind == Difference.Changed ? line.Id : EntryVersion.NewId();
        foreach (var entry in there.Entries.Where(entry => entry.Current == state)) places[entry.Id] = id;
        if (state.Key is { } key) state = state with { Key = key with { PrivateFile = Bring(draft, key.PrivateFile), PublicFile = Bring(draft, key.PublicFile), Passphrase = Bring(draft, key.Passphrase), Others = [.. key.Others.Select(one => one with { File = Bring(draft, one.File)!, Passphrase = Bring(draft, one.Passphrase) })] } };
        else if (state.Server is { } server) state = state with { Server = server with { Key = Own(draft, places, server.Key), Through = Own(draft, places, server.Through) } };
        draft.BringBack(id, state);
    }

    // The same key or server here, by the entry that was just taken over, by the same ID or by what it is.
    private string? Own(Draft draft, Dictionary<string, string> places, string? id)
    {
        if (id is null) return null;
        if (places.TryGetValue(id, out string? place)) return place;
        string what = there.Find(id) is { } entry ? What(entry.Current) : "";
        // A server logs in with this key, and a public half can't.
        return draft.Entries.FirstOrDefault(own => own.Current.Key is not { IsWhole: false } && ((IsSameVault && own.Id == id) || (what.Length > 0 && What(own.Current) == what)))?.Id;
    }

    private StoredFile? Bring(Draft draft, StoredFile? file) => file is null ? null : file with { Blob = Bring(draft, file.Blob) };

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(blob))]
    private string? Bring(Draft draft, string? blob)
    {
        if (blob is null) return null;
        using var open = there.Read(blob);
        return draft.Store(open.Bytes);
    }

    private static string What(EntryVersion state) => state.Key is { } key ? key.Public : state.Server is { } server ? $"{server.Login}@{server.Address}:{server.Port}" : "";

    // The blobs of another vault have other names, so the content is compared.
    private bool Same(EntryVersion own, EntryVersion other)
    {
        if (own.Key is { } one && other.Key is { } two)
            return one with { PrivateFile = null, PublicFile = null, Passphrase = null, Others = [], Added = default, More = null } == two with { PrivateFile = null, PublicFile = null, Passphrase = null, Others = [], Added = default, More = null }
                && one.PrivateFile?.Name == two.PrivateFile?.Name && one.PublicFile?.Name == two.PublicFile?.Name
                && Same(one.PrivateFile?.Blob, two.PrivateFile?.Blob) && Same(one.PublicFile?.Blob, two.PublicFile?.Blob) && Same(one.Passphrase, two.Passphrase)
                && one.Others.Length == two.Others.Length && one.Others.Zip(two.Others).All(both => (both.First.File.Name, both.First.Folder) == (both.Second.File.Name, both.Second.Folder) && Same(both.First.File.Blob, both.Second.File.Blob) && Same(both.First.Passphrase, both.Second.Passphrase));
        if (own.Server is { } first && other.Server is { } second)
            return first with { Key = null, Through = null, HostKeys = [], Added = default, More = null } == second with { Key = null, Through = null, HostKeys = [], Added = default, More = null }
                && first.HostKeys.Select(host => host.Public).Order().SequenceEqual(second.HostKeys.Select(host => host.Public).Order())
                && Same(first.Key, second.Key, there) && Same(first.Through, second.Through, there);
        return false;
    }

    // Two entries that others name: the same one, or the same thing under another ID.
    private bool Same(string? own, string? other, Vault from) =>
        own is null || other is null ? own == other : (IsSameVault && own == other) || (here.Find(own) is { } mine && from.Find(other) is { } theirs && What(mine.Current) == What(theirs.Current));

    private bool Same(string? own, string? other)
    {
        if (own is null || other is null) return own == other;
        if (IsSameVault && own == other) return true;
        using var one = here.Read(own);
        using var two = there.Read(other);
        return one.Bytes.SequenceEqual(two.Bytes);
    }
}
