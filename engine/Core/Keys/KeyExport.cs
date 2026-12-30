using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace SshManager;

/// <summary>Gives the original files back, byte for byte.</summary>
public static partial class KeyExport
{
    [GeneratedRegex(@"\A(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(\..*)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Device();

    /// <summary>
    /// Write the files of a key into a folder. A file with the same content that is already there counts as done, one with other content is never touched. Only this
    /// Windows account can read the private file, because OpenSSH refuses it otherwise.
    /// </summary>
    /// <param name="withPublic">Also the public file. If the vault has none, it is made from the public key.</param>
    /// <param name="called">Another name for the file. Its public half gets the same with ".pub". Null for the names that the files had.</param>
    /// <param name="evenOpen">Also onto a drive that protects no file, such as most USB sticks, because the person said so. Every account and every PC can read it there.</param>
    /// <returns>The paths.</returns>
    public static IReadOnlyList<string> Write(Vault vault, KeyEntry key, string folder, bool withPublic = true, bool evenOpen = false, string? called = null)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(key);
        if (key.PrivateFile is not { } file) throw new Problem(Reason.Missing, key.Name);
        if (!Directory.Exists(folder)) throw new Problem(Reason.Missing, Path.GetFileName(folder));
        string name = called is null ? Safe(file.Name) : Good(called);
        using var secret = vault.Read(file.Blob);
        var files = new List<(string Path, Secret Bytes, bool Private)> { (Path.Combine(folder, name), secret, true) };
        using var shown = !withPublic ? null : Half(vault, key);
        if (shown is not null) files.Add((Path.Combine(folder, called is null && key.PublicFile is { } own ? Safe(own.Name) : name + ".pub"), shown, false));
        return Put(files, name, evenOpen);
    }

    /// <summary>Write only the public half. It is no secret, so it goes anywhere. A file that is there already is never touched, except when it has the same content.</summary>
    /// <param name="called">Another name for the file, without ".pub". Null for the one that it had.</param>
    /// <returns>The path.</returns>
    public static string WriteHalf(Vault vault, KeyEntry key, string folder, string? called = null)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(key);
        using var shown = Half(vault, key) ?? throw new Problem(Reason.KeyNeedsPassphrase, key.Name);
        if (!Directory.Exists(folder)) throw new Problem(Reason.Missing, Path.GetFileName(folder));
        string name = called is not null ? Good(called) + ".pub" : Safe(key.PublicFile?.Name ?? key.PrivateFile?.Name + ".pub");
        return Put([(Path.Combine(folder, name), shown, false)], name, true)[0];
    }

    private static Secret? Half(Vault vault, KeyEntry key) => key.PublicFile is { } kept ? vault.Read(kept.Blob) : PublicKey.TryReadBase64(key.Public, out var known) ? new Secret(Encoding.UTF8.GetBytes(known.Line(key.Comment) + "\n")) : null;

    /// <summary>A name that the person typed. It counts as it is or not at all.</summary>
    private static string Good(string called)
    {
        KeyThere.CheckName(called);
        return called;
    }

    /// <summary>
    /// Write the key as a file for PuTTY. This is a new file, not the original, and it has the passphrase of the original. A key without one can get one for this file. One that is already there is never touched,
    /// also when it is the same key, because its bytes differ each time.
    /// </summary>
    /// <param name="passphrase">The passphrase of the key, when the vault doesn't keep it. For a key without one: what shall protect this file.</param>
    /// <returns>The path.</returns>
    public static string WritePutty(Vault vault, KeyEntry key, string folder, Secret? passphrase = null, bool evenOpen = false, string? called = null)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(key);
        if (key.PrivateFile is not { } file) throw new Problem(Reason.Missing, key.Name);
        if (!Directory.Exists(folder)) throw new Problem(Reason.Missing, Path.GetFileName(folder));
        using var bytes = vault.Read(file.Blob);
        var read = KeyFile.Read(bytes.Bytes) ?? throw new Problem(Reason.NotAKey, key.Name);
        if (!read.IsUsable) throw new Problem(Reason.KeyNotSupported, key.Name);
        using var kept = read.IsEncrypted && key.Passphrase is { } id ? vault.Read(id) : passphrase is not null ? new Secret(passphrase.Bytes) : read.IsEncrypted ? throw new Problem(Reason.KeyNeedsPassphrase, key.Name) : null;
        using var open = read.Open(read.IsEncrypted ? kept : null);
        using var made = KeyFile.WritePutty(open, key.Comment.Length > 0 ? key.Comment : open.Comment, kept);
        // Read it back before it counts: a file that only looks right would show when the person needs it.
        using (var again = KeyFile.Read(made.Bytes)!.Open(kept)) if (!again.Public.Equals(open.Public)) throw new Problem(Reason.KeyDoesNotMatch, key.Name);
        string name = called is null ? Path.GetFileNameWithoutExtension(Safe(file.Name)) + ".ppk" : Good(called.EndsWith(".ppk", StringComparison.OrdinalIgnoreCase) ? called : called + ".ppk");
        return Put([(Path.Combine(folder, name), made, true)], name, evenOpen)[0];
    }

    /// <summary>The key as a file that ssh reads, for an account that is to have it. Only a key of PuTTY, or one that gets its first passphrase, is written anew.</summary>
    /// <param name="passphrase">For a key without one: what is to protect this file. For a key of PuTTY: its own, when the vault doesn't keep it.</param>
    /// <returns>The file and the public half as one line.</returns>
    public static (Secret File, string Line) ForAccount(Vault vault, KeyEntry key, Secret? passphrase = null)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(key);
        if (key.PrivateFile is not { } file) throw new Problem(Reason.Missing, key.Name);
        var bytes = vault.Read(file.Blob);
        try
        {
            var read = KeyFile.Read(bytes.Bytes) ?? throw new Problem(Reason.NotAKey, key.Name);
            var shown = PublicKey.TryReadBase64(key.Public, out var known) ? known : read.Public;
            if (read.Format == KeyFormat.Putty || !read.IsEncrypted && passphrase is not null)
            {
                if (!read.IsUsable) throw new Problem(Reason.KeyNotSupported, key.Name);
                using var phrase = read.IsEncrypted && key.Passphrase is { } id ? vault.Read(id) : passphrase is not null ? new Secret(passphrase.Bytes) : read.IsEncrypted ? throw new Problem(Reason.KeyNeedsPassphrase, key.Name) : null;
                using var open = read.Open(read.IsEncrypted ? phrase : null);
                var made = KeyFile.Write(open, key.Comment, phrase);
                bytes.Dispose();
                (bytes, shown) = (made, open.Public);
                using var again = KeyFile.Read(made.Bytes)!.Open(phrase);
                if (!again.Public.Equals(shown)) throw new Problem(Reason.KeyDoesNotMatch, key.Name);
            }
            return (bytes, (shown ?? throw new Problem(Reason.KeyNeedsPassphrase, key.Name)).Line(key.Comment.Length > 0 ? key.Comment : key.Name));
        }
        catch
        {
            bytes.Dispose();
            throw;
        }
    }

    internal static string[] Put(List<(string Path, Secret Bytes, bool Private)> files, string name, bool evenOpen)
    {
        // Look first, so that nothing is written when one of them can't be.
        foreach (var (path, bytes, _) in files) if (File.Exists(path) && !IsSame(path, bytes)) throw new Problem(Reason.AlreadyThere, Path.GetFileName(path));
        var made = new List<string>();
        try
        {
            foreach (var (path, bytes, hidden) in files)
            {
                if (File.Exists(path)) continue;
                made.Add(path);
                Create(path, bytes, hidden);
                if (!IsSame(path, bytes)) throw new Problem(Reason.NotTheSameAfterWriting, Path.GetFileName(path));
                if (hidden && !evenOpen && KeyFolder.IsOpenToOthers(path)) throw new Problem(Reason.NoRightsThere, name);
            }
        }
        catch (Exception error)
        {
            foreach (string path in made) try { File.Delete(path); } catch (Exception second) when (second is IOException or UnauthorizedAccessException) { }
            if (error is IOException or UnauthorizedAccessException) throw new Problem(Reason.CannotWrite, name, error);
            throw;
        }
        return [.. files.Select(file => file.Path)];
    }

    /// <summary>A name that is only a name. A vault of someone else could carry a path or the name of a device.</summary>
    internal static string Safe(string name)
    {
        var letters = name.Select(letter => letter < ' ' || "\"<>|:*?\\/".Contains(letter, StringComparison.Ordinal) ? '_' : letter);
        string safe = string.Concat(letters).TrimStart();
        // Windows drops dots and spaces at the end, and the file would have another name than the one that was looked for.
        safe = safe[..Math.Min(safe.Length, 120)].TrimEnd('.', ' ');
        return safe.Length == 0 ? "key" : Device().IsMatch(safe) ? "_" + safe : safe;
    }

    private static bool IsSame(string path, Secret bytes)
    {
        if (new FileInfo(path).Length != bytes.Length) return false;
        using var there = new Secret(bytes.Length);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        file.ReadExactly(there.Bytes);
        return there.Bytes.SequenceEqual(bytes.Bytes);
    }

    internal static void Create(string path, Secret bytes, bool hidden)
    {
        using var file = !hidden ? new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1)
            : OperatingSystem.IsWindows() ? CreateForOne(path)
            : new FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
        file.Write(bytes.Bytes);
        file.Flush(true);
    }

    // The rights are there from the first moment. A drive without rights, such as a USB stick with FAT32, ignores them.
    [SupportedOSPlatform("windows")]
    private static FileStream CreateForOne(string path) => new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 1, FileOptions.None, OnlyMine());

    /// <summary>Only this account and Windows itself. The administrators are left out, because ssh doesn't need them there.</summary>
    [SupportedOSPlatform("windows")]
    internal static FileSecurity OnlyMine()
    {
        using var account = WindowsIdentity.GetCurrent();
        var rights = new FileSecurity();
        rights.SetOwner(account.User!);
        rights.SetAccessRuleProtection(true, false);
        rights.AddAccessRule(new(account.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        rights.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        return rights;
    }
}
