using System.Security.Cryptography;

namespace SshManager;

/// <summary>What lies beside a private key as its public half.</summary>
public enum PublicHalf
{
    Fits,
    Missing,
    /// <summary>It belongs to another key. Whoever puts it on a server wonders why the login fails.</summary>
    OfAnotherKey,
    /// <summary>The private file doesn't show its public half before somebody opens it, so nobody can tell yet.</summary>
    NotProven
}

/// <summary>A private key in a file outside the vault, as somebody sees it who only looks. It holds nothing secret.</summary>
/// <param name="Path">The full path, as the system in which it lies writes it.</param>
/// <param name="Digest">SHA-256 of the private file. Every later action refuses a file that is another one by then.</param>
public sealed record KeyThere(string Path, string Digest)
{
    // In a Linux a name may have a backslash.
    public string Name => Path[((Path.StartsWith('/') ? Path.LastIndexOf('/') : Path.LastIndexOfAny(['/', '\\'])) + 1)..];
    public KeyFormat Format { get; init; }
    public bool IsEncrypted { get; init; }
    /// <summary>The public key: from the private file, else from the file beside it, see <see cref="Half"/>.</summary>
    public PublicKey? Public { get; init; }
    public PublicHalf Half { get; init; }
    public string Comment { get; init; } = "";
    public long Size { get; init; }
    /// <summary>Another account of this system can reach it. ssh refuses such a file.</summary>
    public bool IsOpenToOthers { get; init; }
    /// <summary>Its lines end as in Windows, or the last one doesn't end at all. ssh then says that the file is no key.</summary>
    public bool HasBadLines { get; init; }
    /// <summary>The account to which it belongs, when that is another one. Otherwise empty. Then only that account can change it.</summary>
    public string Owner { get; init; } = "";
    /// <summary>It is only a link. What it leads to belongs to whoever made it, so it is never changed or deleted from here.</summary>
    public bool IsALink { get; init; }
    /// <summary>Whether the ssh of this login in a Linux can use it without asking, or null outside a Linux.</summary>
    public KeyOpen? Open { get; init; }

    /// <summary>There is a file beside it that goes with it.</summary>
    public bool HasHalfOfItsOwn => Format != KeyFormat.Putty && Half is PublicHalf.Fits or PublicHalf.NotProven;
    public bool CanBeRepaired => Owner.Length == 0 && !IsALink && (IsOpenToOthers || HasBadLines || Half is PublicHalf.Missing or PublicHalf.OfAnotherKey);

    // ssh gives these names a meaning of their own.
    private static readonly string[] Taken = ["config", "known_hosts", "known_hosts.old", "authorized_keys", "authorized_keys2", "environment", "rc", SshConfigWriter.Folder];

    /// <summary>The name can stand for a key in .ssh, in Windows and in a Linux.</summary>
    public static void CheckName(string name)
    {
        if (KeyExport.Safe(name) != name || name.EndsWith(".pub", StringComparison.OrdinalIgnoreCase) || Taken.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new Problem(Reason.NameNotAllowed, "file name");
    }

    internal static string DigestOf(ReadOnlySpan<byte> file) => Convert.ToHexStringLower(SHA256.HashData(file));
}

/// <summary>The key files of one account or folder.</summary>
/// <param name="LeftOut">Files that say they are a key and can't be read.</param>
public sealed record KeysThere(IReadOnlyList<KeyThere> Keys, IReadOnlyList<LeftOut> LeftOut);

/// <summary>How the lines of a key file have to end so that ssh reads it.</summary>
public static class KeyLines
{
    /// <summary>ssh reads an OpenSSH file only when it begins with its first line and every line ends with one letter. Files of the older kind may have the line ends of Windows, and PuTTY writes its own so.</summary>
    public static bool AreBad(KeyFormat format, ReadOnlySpan<byte> file) => format switch
    {
        KeyFormat.OpenSsh => file.IndexOf((byte)'\r') >= 0 || file.IndexOf((byte)0) >= 0 || !file.EndsWith("\n"u8) || !file.StartsWith("-----BEGIN "u8),
        KeyFormat.Pem => file.IndexOf((byte)0) >= 0 || !file.StartsWith("-----BEGIN "u8) && file.IndexOf("\n-----BEGIN "u8) < 0,
        _ => false
    };

    /// <summary>The same key as ssh reads it. It is read again before it counts.</summary>
    public static Secret Straight(ReadOnlySpan<byte> file)
    {
        // Two bytes for each letter, as Notepad of old Windows versions wrote it.
        bool isWide = file.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]);
        using var clean = new Secret(file.Length + 1);
        int length = 0;
        for (int i = isWide ? 2 : 0; i < file.Length; i += isWide ? 2 : 1) if (file[i] != '\r') clean.Bytes[length++] = file[i];
        var text = clean.Bytes[..length];
        int begin = text.IndexOf("-----BEGIN "u8);
        if (begin < 0) throw new Problem(Reason.NotAKey);
        text = text[begin..];
        if (text[^1] != '\n') { clean.Bytes[begin + text.Length] = (byte)'\n'; text = clean.Bytes[begin..(length + 1)]; }
        var straight = new Secret(text);
        try
        {
            KeyFile was = KeyFile.Read(file) ?? throw new Problem(Reason.NotAKey), now = KeyFile.Read(straight.Bytes) ?? throw new Problem(Reason.NotAKey);
            if (was.IsEncrypted != now.IsEncrypted || !Equals(was.Public, now.Public)) throw new Problem(Reason.KeyDoesNotMatch);
            return straight;
        }
        catch { straight.Dispose(); throw; }
    }
}
