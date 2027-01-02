namespace SshManager;

/// <summary>A private key on this PC with the public file beside it. The bytes are held until it is disposed.</summary>
public sealed class FoundKey : IDisposable
{
    internal FoundKey(Secret bytes) => Bytes = bytes;
    public required string Path { get; init; }
    public required KeyFile Key { get; init; }
    internal Secret Bytes { get; }
    public string? PublicPath { get; init; }
    /// <summary>It can be a path of a Linux, so it is cut by hand.</summary>
    private string Folder => Path.LastIndexOfAny(['/', '\\']) is > 0 and var end ? Path[..end] : "";
    internal byte[] PublicBytes { get; init; } = [];
    /// <summary>The .pub beside it belongs to another key, so it stays out.</summary>
    public bool HasOtherHalf { get; internal init; }

    /// <summary>The public key: from the file itself, else from the .pub beside it, which is only proven once the key was opened.</summary>
    public PublicKey? Public { get; internal set; }
    public string Comment { get; internal set; } = "";

    /// <summary>The key in the vault that has exactly this file, or null.</summary>
    public string? Entry { get; init; }
    public bool IsInVault => Entry is not null;
    private Secret? passphrase;

    public bool NeedsPassphrase => Key.IsEncrypted && passphrase is null;

    /// <summary>Try the passphrase of the file. If it fits, it is kept in the vault together with the key.</summary>
    public bool Unlock(Secret typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        try
        {
            using var open = Key.Open(typed);
            if (Public is not null && !Public.Equals(open.Public)) throw new Problem(Reason.KeyDoesNotMatch, System.IO.Path.GetFileName(PublicPath) ?? "");
            Public = open.Public;
            // A protected file shows its comment only now.
            if (Comment.Length == 0) Comment = open.Comment;
        }
        catch (Problem problem) when (problem.Reason == Reason.WrongPassphrase) { return false; }
        passphrase?.Dispose();
        passphrase = new Secret(typed.Bytes);
        return true;
    }

    /// <summary>The two files have the same content.</summary>
    public bool IsSameFile(FoundKey other) => Bytes.Bytes.SequenceEqual((other ?? throw new ArgumentNullException(nameof(other))).Bytes.Bytes);

    /// <summary>Keep this file beside those that the vault has of the same key. The key goes on working with the one that it has.</summary>
    /// <returns>False when the vault has exactly this file already.</returns>
    public bool AddFileTo(Draft draft, string entry)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var seen = draft.Entries.First(one => one.Id == entry);
        var key = seen.Current.Key!;
        if (key.Originals.Any(one => draft.IsSame(one.File, Bytes.Bytes))) return false;
        draft.Change(seen, key with { Others = key.Others.Add(new(new(System.IO.Path.GetFileName(Path), draft.Store(Bytes.Bytes), Bytes.Length)) { Folder = Folder, Passphrase = passphrase is null ? null : draft.Store(passphrase.Bytes) }) });
        return true;
    }

    /// <summary>Copy the files into the vault, byte for byte. The files on the PC stay as they are.</summary>
    /// <param name="half">The entry that has the public half of this key already. It gets the private one and keeps its name.</param>
    public string AddTo(Draft draft, string name, Entry? half = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        StoredFile own = new(System.IO.Path.GetFileName(Path), draft.Store(Bytes.Bytes), Bytes.Length);
        StoredFile? shown = PublicPath is null ? null : new(System.IO.Path.GetFileName(PublicPath), draft.Store(PublicBytes), PublicBytes.Length);
        string? phrase = passphrase is null ? null : draft.Store(passphrase.Bytes);
        if (half is { Current.Key: { } known })
        {
            draft.Change(half, known with { PrivateFile = own, Folder = Folder, PublicFile = shown ?? known.PublicFile, Passphrase = phrase });
            return half.Id;
        }
        return draft.Add(new KeyEntry { Name = name, Public = Public?.Base64 ?? "", Comment = Comment, Added = DateTimeOffset.UtcNow, PrivateFile = own, Folder = Folder, PublicFile = shown, Passphrase = phrase });
    }

    public void Dispose() { Bytes.Dispose(); passphrase?.Dispose(); }
}

/// <summary>A public half whose private file isn't beside it. It opens nothing. Somebody keeps it to know the key again, for example one on a hardware key or on another PC.</summary>
public sealed record FoundHalf(string Path, PublicKey Public, string Comment)
{
    internal byte[] Bytes { get; init; } = [];

    public string AddTo(Draft draft, string name)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return draft.Add(new KeyEntry { Name = name, Public = Public.Base64, Comment = Comment, Added = DateTimeOffset.UtcNow, PublicFile = new(System.IO.Path.GetFileName(Path), draft.Store(Bytes), Bytes.Length) });
    }
}

/// <summary>A file that looked like a key and could not be taken.</summary>
public sealed record LeftOut(string Path, Reason Reason);

public sealed record FoundKeys(IReadOnlyList<FoundKey> Keys, IReadOnlyList<LeftOut> LeftOut) : IDisposable
{
    public IReadOnlyList<FoundHalf> Halves { get; init; } = [];
    /// <summary>Files that are no key at all. Only <see cref="KeyImport.LookInside"/> names them.</summary>
    public IReadOnlyList<string> NoKeys { get; init; } = [];
    public void Dispose() { foreach (var key in Keys) key.Dispose(); }
}

public static class KeyImport
{
    private const int MostFiles = 5000;
    /// <summary>Whoever chooses a whole drive waits for minutes, and hears that it is too much instead.</summary>
    public const int MostInside = 50_000;
    // Files that only lie in a cloud. Reading them would start a download.
    private const FileAttributes OnlyOnline = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    /// <summary>Find the private keys among files and in folders, without going into subfolders. Nothing on the PC is changed.</summary>
    public static FoundKeys Look(IEnumerable<string> paths, Vault? vault = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Look([.. paths.SelectMany(Files).Take(MostFiles).Distinct()], [], vault);
    }

    /// <summary>Find the private keys in a folder and in all folders inside it. Nothing on the PC is changed.</summary>
    public static FoundKeys LookInside(string folder, Vault? vault = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!Directory.Exists(folder)) throw new Problem(Reason.CannotRead, Path.GetFileName(folder));
        var files = new List<string>();
        var left = new List<LeftOut>();
        var next = new Stack<string>([Path.GetFullPath(folder)]);
        while (next.TryPop(out string? at))
        {
            try
            {
                files.AddRange(Files(at));
                // A link leads out of the folder, or in a circle. A folder of OneDrive has the same attribute and is no link.
                foreach (var inside in new DirectoryInfo(at).EnumerateDirectories().OrderByDescending(one => one.Name, StringComparer.OrdinalIgnoreCase))
                    if ((inside.Attributes & FileAttributes.ReparsePoint) == 0 || inside.LinkTarget is null) next.Push(inside.FullName);
            }
            // The chosen folder has to open. One inside it that doesn't is named.
            catch (Exception error) when (error is Problem or IOException or UnauthorizedAccessException)
            {
                if (files.Count == 0 && next.Count == 0 && left.Count == 0 && at == Path.GetFullPath(folder)) throw error as Problem ?? new Problem(Reason.CannotRead, Path.GetFileName(at), error);
                left.Add(new(at, Reason.CannotRead));
            }
            if (files.Count > MostInside) throw new Problem(Reason.TooLarge, Path.GetFileName(folder));
        }
        var found = Look([.. files], left, vault);
        var named = found.Keys.SelectMany(key => new[] { key.Path, key.Path + ".pub" }).Concat(found.Halves.Select(half => half.Path)).Concat(found.LeftOut.Select(one => one.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return found with { NoKeys = [.. files.Where(file => !named.Contains(file))] };
    }

    private static FoundKeys Look(string[] all, List<LeftOut> left, Vault? vault)
    {
        var keys = new List<FoundKey>();
        var kept = vault?.Entries.Where(entry => entry.Current.Key is { PrivateFile: not null }).ToArray() ?? [];
        var halves = new List<FoundHalf>();
        foreach (string path in all)
        {
            if (path.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)) continue;
            Secret? bytes = null;
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length is 0 or > KeyFile.Most) continue;
                if ((file.Attributes & OnlyOnline) != 0) { left.Add(new(path, Reason.NotReady)); continue; }
                bytes = Load(path);
                if (KeyFile.Read(bytes.Bytes) is not { } key) { bytes.Dispose(); continue; }
                string beside = path + ".pub";
                byte[] shown = File.Exists(beside) && new FileInfo(beside).Length <= KeyFile.Most ? File.ReadAllBytes(beside) : [];
                keys.Add(With(path, key, bytes, shown, Known(kept, vault, key, bytes)));
            }
            catch (Problem problem) { bytes?.Dispose(); left.Add(new(path, problem.Reason)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { bytes?.Dispose(); left.Add(new(path, Reason.CannotRead)); }
        }
        foreach (string path in all.Where(path => path.EndsWith(".pub", StringComparison.OrdinalIgnoreCase) && !keys.Any(key => string.Equals(key.Path + ".pub", path, StringComparison.OrdinalIgnoreCase))))
            try { if (HalfOf(path) is { } half) halves.Add(half); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { left.Add(new(path, Reason.CannotRead)); }
        return new(keys, left) { Halves = halves };
    }

    /// <param name="shown">What stands in the .pub beside it, or nothing.</param>
    internal static FoundKey With(string path, KeyFile key, Secret bytes, byte[] shown, string? entry)
    {
        bool good = PublicKey.TryReadLine(System.Text.Encoding.UTF8.GetString(shown).TrimStart('\uFEFF').Split('\n')[0].Trim(), out var other, out string comment);
        // A .pub of another key stays out, or the person would put the wrong one on a server.
        bool isOther = good && key.Public is not null && !key.Public.Equals(other);
        if (isOther) (good, comment) = (false, "");
        return new(bytes)
        {
            Path = path, Key = key, Public = key.Public ?? other, PublicPath = good ? path + ".pub" : null, HasOtherHalf = isOther, PublicBytes = good ? shown : [],
            Comment = key.Comment.Length > 0 ? key.Comment : comment, Entry = entry
        };
    }

    private static FoundHalf? HalfOf(string path)
    {
        if (new FileInfo(path) is not { Exists: true, Length: > 0 and <= KeyFile.Most } file || (file.Attributes & OnlyOnline) != 0) return null;
        return Half(path, File.ReadAllBytes(path));
    }

    internal static FoundHalf? Half(string path, byte[] bytes) =>
        // A certificate stands in such a file too. It is signed by somebody and ends, so it is no key to keep.
        PublicKey.TryReadLine(System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split('\n')[0].Trim(), out var shown, out string comment) && !shown.Type.Contains("-cert-", StringComparison.Ordinal)
            ? new(path, shown, comment) { Bytes = bytes } : null;

    /// <summary>A key file that came from another place, such as a Linux, ready for the vault.</summary>
    /// <param name="file">Its content. It belongs to the answer from now on.</param>
    public static FoundKey From(KeyThere there, Secret file, Vault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(there);
        ArgumentNullException.ThrowIfNull(file);
        var key = KeyFile.Read(file.Bytes) ?? throw new Problem(Reason.NotAKey, there.Name);
        // The public half is made new from what is known. Beside a key of PuTTY there is none.
        bool shown = there.HasHalfOfItsOwn && there.Public is not null;
        return new(file)
        {
            Entry = Known(vault.Entries, vault, key, file),
            Path = there.Path, Key = key, Public = key.Public ?? there.Public, HasOtherHalf = there.Half == PublicHalf.OfAnotherKey, Comment = there.Comment,
            PublicPath = shown ? there.Path + ".pub" : null, PublicBytes = shown ? System.Text.Encoding.UTF8.GetBytes(there.Public!.Line(there.Comment) + "\n") : []
        };
    }

    private static string? Known(IEnumerable<Entry> kept, Vault? vault, KeyFile key, Secret file) =>
        kept.FirstOrDefault(entry => entry.Current.Key is { } known && (key.Public is null || known.Public == key.Public.Base64) && known.Originals.Any(one => one.File.Size == file.Length && Same(vault!, one.File.Blob, file)))?.Id;

    internal static bool Same(Vault vault, string blob, Secret file)
    {
        using var kept = vault.Read(blob);
        return kept.Bytes.SequenceEqual(file.Bytes);
    }

    internal static Secret Load(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var bytes = new Secret((int)Math.Min(file.Length, KeyFile.Most));
        file.ReadExactly(bytes.Bytes);
        return bytes;
    }

    private static IEnumerable<string> Files(string path)
    {
        if (!Directory.Exists(path)) return [Path.GetFullPath(path)];
        try { return [.. Directory.EnumerateFiles(Path.GetFullPath(path)).Order(StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotRead, Path.GetFileName(path), error); }
    }
}
