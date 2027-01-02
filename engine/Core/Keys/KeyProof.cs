namespace SshManager;

public enum Proof
{
    /// <summary>It was opened, it signed, and the signature fits the public key.</summary>
    Good,
    PublicOnly,
    /// <summary>It is whole. Only the person knows its passphrase, so nobody signed.</summary>
    NeedsPassphrase,
    /// <summary>The vault keeps the file as it is, and the app can't sign with it.</summary>
    NotUsable,
    Broken
}

/// <summary>What one key of a vault or a backup is worth: not that its file is there, but that it signs.</summary>
/// <param name="Why">The reason when it is broken.</param>
public sealed record KeyProof(string Id, string Name, Proof Proof, Problem? Why = null)
{
    public static IReadOnlyList<KeyProof> Of(Vault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        return [.. vault.Entries.Where(entry => entry.Current.Key is not null).Select(entry =>
        {
            var key = entry.Current.Key!;
            try { return new KeyProof(entry.Id, key.Name, Look(vault, key)); }
            catch (Problem problem) { return new KeyProof(entry.Id, key.Name, Proof.Broken, problem); }
        })];
    }

    private static Proof Look(Vault vault, KeyEntry key)
    {
        if (key.PublicFile is { } half) vault.Read(half.Blob).Dispose();
        foreach (var other in key.Others) vault.Read(other.File.Blob).Dispose();
        if (key.PrivateFile is not { } own) return Proof.PublicOnly;
        using var bytes = vault.Read(own.Blob);
        var read = KeyFile.Read(bytes.Bytes) ?? throw new Problem(Reason.NotAKey, key.Name);
        if (!read.IsUsable) return Proof.NotUsable;
        if (read.IsEncrypted && key.Passphrase is null) return Proof.NeedsPassphrase;
        Sign(vault, key, read, null);
        return Proof.Good;
    }

    /// <summary>Open the key and sign with it.</summary>
    /// <param name="passphrase">For a key whose passphrase isn't in the vault.</param>
    internal static PublicKey Sign(Vault vault, KeyEntry key, KeyFile read, Secret? passphrase)
    {
        using var kept = !read.IsEncrypted ? null : key.Passphrase is { } id ? vault.Read(id) : passphrase is not null ? new Secret(passphrase.Bytes) : throw new Problem(Reason.KeyNeedsPassphrase, key.Name);
        using var open = read.Open(kept);
        byte[] proof = "proof"u8.ToArray();
        return open.Public.Verify(proof, open.Sign(proof)) && (key.Public.Length == 0 || key.Public == open.Public.Base64) ? open.Public : throw new Problem(Reason.KeyDoesNotMatch, key.Name);
    }
}
