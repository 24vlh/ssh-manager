namespace SshManager;

/// <summary>A private file on this PC whose key is in the vault as well.</summary>
/// <param name="Entry">The key in the vault.</param>
/// <param name="IsSame">The vault has exactly this file. Otherwise it has the same key in another file, for example with another passphrase.</param>
public sealed record KeyOnPc(string Path, string Entry, bool HasPassphrase, bool IsSame);

/// <summary>Files of keys that still lie on this PC, where every program of the person can read them.</summary>
public static class KeysOnPc
{
    /// <summary>Compare the key files in these folders with the vault. Nothing is changed.</summary>
    public static IReadOnlyList<KeyOnPc> Look(Vault vault, IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(vault);
        using var found = KeyImport.Look(paths, vault);
        return [.. from file in found.Keys
                   let entry = file.Entry ?? vault.Entries.Whole(file.Public)?.Id
                   where entry is not null
                   select new KeyOnPc(file.Path, entry, file.Key.IsEncrypted, file.IsInVault)];
    }

    /// <summary>
    /// Delete the private file, so that only the vault and its backups have the key. Its public file stays or is made, because ssh finds the key in the agent through it.
    /// <see cref="KeyExport.Write"/> brings the file back. When this throws, the private file is still there. A deleted file is not wiped, so this is no help for a key that
    /// somebody else may have seen.
    /// </summary>
    /// <param name="backup">The path of a backup. It is read again from its drive and has to give the key back.</param>
    /// <param name="passphrase">The passphrase of the key, when the vault doesn't keep it. A key that nobody can open is not put away.</param>
    public static void PutAway(Vault vault, KeyOnPc file, string backup, Secret? passphrase = null)
    {
        using var proven = Prove(vault, file, backup, passphrase);
        proven.Delete();
    }

    /// <summary>Everything that <see cref="PutAway"/> asks for, without deleting the file. With several files the person gets all of them put away or none, so each is proven before the first one goes.</summary>
    public static ProvenFile Prove(Vault vault, KeyOnPc file, string backup, Secret? passphrase = null)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(file);
        string name = Path.GetFileName(file.Path);
        // The vault will be the only place. So it has to be on its drive now, and not only in memory.
        if (vault.Refresh() is not (OnDrive.Same or OnDrive.Changed)) throw new Problem(Reason.CannotRead, vault.Name);
        if (vault.Find(file.Entry)?.Current.Key is not { PrivateFile: { } original } key) throw new Problem(Reason.Missing, name);
        // The file can be another one of this key. Then that one has to be kept, while the login goes on with the one that works.
        if (key.Others.Length > 0 && File.Exists(file.Path))
        {
            using var there = KeyImport.Load(file.Path);
            original = key.Originals.FirstOrDefault(one => one.File.Size == there.Length && KeyImport.Same(vault, one.File.Blob, there))?.File ?? original;
        }
        var kept = vault.Read(original.Blob);
        try
        {
            if (Backups.IsFileOf(vault, backup) || !vault.Holds(VaultDisk.ReadFromDrive(backup), original)) throw new Problem(Reason.NotInBackup, key.Name);
            // Logins that use this file go on only when the agent can take over.
            using var works = vault.Read(key.PrivateFile.Blob);
            if (KeyFile.Read(works.Bytes) is not { IsUsable: true } read) throw new Problem(Reason.KeyNotSupported, key.Name);
            return new(file.Path, kept, KeyProof.Sign(vault, key, read, passphrase).Line(key.Comment) + "\n");
        }
        catch { kept.Dispose(); throw; }
    }
}

/// <summary>A private file that may go, because the vault and a backup have it. It holds what the file has to have, so it needs no open vault. Dispose it at once after use.</summary>
public sealed class ProvenFile : IDisposable
{
    private readonly Secret kept;
    private readonly string shown;

    internal ProvenFile(string path, Secret kept, string shown)
    {
        (Path, this.kept, this.shown) = (path, kept, shown);
        Compare(thenDelete: false);
    }

    public string Path { get; }

    /// <summary>Compare it once more and delete it. Its public file stays or is made.</summary>
    public void Delete() => Compare(thenDelete: true);

    private void Compare(bool thenDelete)
    {
        string name = System.IO.Path.GetFileName(Path);
        try
        {
            // The real file belongs to whoever made the link.
            if (new FileInfo(Path).LinkTarget is not null) throw new Problem(Reason.IsALink, name);
            // Nobody can write to it from the comparison until it is gone.
            using (var there = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1))
            {
                if (!IsSame(there)) throw new Problem(Reason.NotTheSame, name);
                if (!thenDelete) return;
                if (!File.Exists(Path + ".pub")) File.WriteAllText(Path + ".pub", shown);
                File.Delete(Path);
            }
            // On some drives the name goes only with the last program that has the file open.
            if (File.Exists(Path)) throw new Problem(Reason.InUse, name);
        }
        catch (FileNotFoundException error) { throw new Problem(Reason.Missing, name, error); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, name, error); }
    }

    private bool IsSame(FileStream there)
    {
        if (there.Length != kept.Length) return false;
        using var bytes = new Secret(kept.Length);
        there.ReadExactly(bytes.Bytes);
        return bytes.Bytes.SequenceEqual(kept.Bytes);
    }

    public void Dispose() => kept.Dispose();
}
