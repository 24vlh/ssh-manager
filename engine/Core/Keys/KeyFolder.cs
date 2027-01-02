using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace SshManager;

/// <summary>The key files in a folder that this account reaches itself: .ssh in Windows, a stick, or any other folder. For a login of a Linux there is <see cref="LinuxKeys"/>.</summary>
public static class KeyFolder
{
    /// <summary>Look at files and folders, without going into subfolders. Nothing is changed.</summary>
    public static KeysThere Look(params IEnumerable<string> paths)
    {
        using var found = KeyImport.Look(paths);
        return new([.. found.Keys.Select(Of)], found.LeftOut);
    }

    /// <summary>What this key file is, also when it came from a Linux.</summary>
    public static KeyThere Of(FoundKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        bool isLink = new FileInfo(key.Path).LinkTarget is not null;
        return new(key.Path, KeyThere.DigestOf(key.Bytes.Bytes))
        {
            Format = key.Key.Format, IsEncrypted = key.Key.IsEncrypted, Public = key.Public, Comment = key.Comment, Size = key.Bytes.Length, IsALink = isLink,
            // A file of PuTTY has both halves in one.
            Half = key.Key.Format == KeyFormat.Putty ? PublicHalf.Fits : key.HasOtherHalf ? PublicHalf.OfAnotherKey : key.PublicPath is null ? PublicHalf.Missing : key.Key.Public is null ? PublicHalf.NotProven : PublicHalf.Fits,
            HasBadLines = KeyLines.AreBad(key.Key.Format, key.Bytes.Bytes), IsOpenToOthers = IsOpenToOthers(key.Path)
        };
    }

    /// <summary>The content of a key file, for the time that somebody works with it.</summary>
    public static Secret Read(KeyThere key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Secret bytes;
        try { bytes = KeyImport.Load(key.Path); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { throw new Problem(Reason.Missing, key.Name, error); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotRead, key.Name, error); }
        if (KeyThere.DigestOf(bytes.Bytes) == key.Digest) return bytes;
        bytes.Dispose();
        throw new Problem(Reason.FileChanged, key.Name);
    }

    /// <summary>Put a key there. A file that has the name already is never touched, unless it is the same.</summary>
    /// <param name="line">The public half as one line, or null for a file of PuTTY, which has both halves.</param>
    /// <param name="evenOpen">Also where every account can read it, because the person said so.</param>
    public static KeyThere Put(string folder, string name, Secret file, string? line, bool evenOpen = false)
    {
        ArgumentNullException.ThrowIfNull(file);
        KeyThere.CheckName(name);
        try { Directory.CreateDirectory(folder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, Path.GetFileName(folder), error); }
        string path = Path.Combine(folder, name);
        using var shown = new Secret(Encoding.UTF8.GetBytes(line + "\n"));
        KeyExport.Put(line is null ? [(path, file, true)] : [(path, file, true), (path + ".pub", shown, false)], name, evenOpen);
        return Look(path).Keys.Single();
    }

    /// <summary>
    /// Give the file the rights and the lines that ssh wants, and the public half that belongs to it. A public half of another key keeps its content under another name.
    /// </summary>
    /// <param name="proven">The public half, when the private file shows it only after somebody opened it.</param>
    public static void Repair(KeyThere key, PublicKey? proven = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.IsALink) throw new Problem(Reason.IsALink, key.Name);
        using var bytes = Read(key);
        try
        {
            // The rights come first. From then on nobody else reads what follows.
            if (key.IsOpenToOthers) OnlyMine(key.Path);
            if (IsOpenToOthers(key.Path)) throw new Problem(Reason.NoRightsThere, key.Name);
            if (key.HasBadLines)
            {
                using var straight = KeyLines.Straight(bytes.Bytes);
                string fresh = key.Path + ".ssh-manager-new";
                File.Delete(fresh);
                KeyExport.Create(fresh, straight, true);
                // In one step, so a stop in between leaves the old file or the new one.
                File.Move(fresh, key.Path, true);
            }
            if (key.Half is not (PublicHalf.Missing or PublicHalf.OfAnotherKey)) return;
            var mine = (key.Half == PublicHalf.Missing ? key.Public : null) ?? KeyFile.Read(bytes.Bytes)?.Public ?? proven ?? throw new Problem(Reason.KeyNeedsPassphrase, key.Name);
            string beside = key.Path + ".pub";
            if (File.Exists(beside)) File.Move(beside, Enumerable.Range(1, 1000).Select(number => $"{beside}.before{(number == 1 ? "" : "-" + number)}").First(path => !File.Exists(path)));
            File.WriteAllText(beside, mine.Line(key.Comment) + "\n");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, key.Name, error); }
    }

    /// <summary>
    /// Delete the private file and the public half that belongs to it. The private one goes first: whatever stops this in between, no half of a key stays that still opens something.
    /// </summary>
    /// <returns>The public half is gone too, or there was none.</returns>
    public static bool Delete(KeyThere key)
    {
        ArgumentNullException.ThrowIfNull(key);
        try
        {
            if (new FileInfo(key.Path).LinkTarget is not null) throw new Problem(Reason.IsALink, key.Name);
            // Nobody can write to it from the comparison until it is gone.
            using (var there = new FileStream(key.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1))
            {
                using var bytes = new Secret((int)Math.Min(there.Length, KeyFile.Most));
                there.ReadExactly(bytes.Bytes);
                if (KeyThere.DigestOf(bytes.Bytes) != key.Digest) throw new Problem(Reason.FileChanged, key.Name);
                File.Delete(key.Path);
            }
            if (File.Exists(key.Path)) throw new Problem(Reason.InUse, key.Name);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { throw new Problem(Reason.Missing, key.Name, error); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, key.Name, error); }
        if (!key.HasHalfOfItsOwn) return true;
        try { File.Delete(key.Path + ".pub"); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>For tests: a folder that behaves like a drive without rights, such as a USB stick with FAT32.</summary>
    internal static readonly AsyncLocal<string?> WithoutRights = new();

    internal static bool IsOpenToOthers(string path)
    {
        if (WithoutRights.Value is { } stick && path.StartsWith(stick, StringComparison.Ordinal)) return true;
        if (!OperatingSystem.IsWindows()) return (File.GetUnixFileMode(path) & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute)) != 0;
        try { return OthersHaveRights(path); }
        // A drive that knows no rights gives the file to everyone.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException) { return true; }
    }

    // The ssh of Windows takes a file only when nobody else than the account, the administrators and Windows itself has any right to it.
    [SupportedOSPlatform("windows")]
    private static bool OthersHaveRights(string path)
    {
        using var account = WindowsIdentity.GetCurrent();
        var rights = new FileInfo(path).GetAccessControl(AccessControlSections.Access);
        SecurityIdentifier[] good = [account.User!, new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null)];
        // Without a list everybody has every right.
        return rights.GetSecurityDescriptorBinaryForm() is { Length: <= 20 } || rights.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(rule => rule.AccessControlType == AccessControlType.Allow && !good.Contains((SecurityIdentifier)rule.IdentityReference));
    }

    private static void OnlyMine(string path)
    {
        if (OperatingSystem.IsWindows()) new FileInfo(path).SetAccessControl(KeyExport.OnlyMine());
        else File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
