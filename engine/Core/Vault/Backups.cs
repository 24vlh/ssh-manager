using System.Globalization;

namespace SshManager;

/// <summary>A backup is a whole vault with a date in its name. It opens like a vault, with the password that counted on that day.</summary>
/// <param name="IsAutomatic">The app made it by itself after a change. Only such a one goes by itself again.</param>
public sealed record Backup(string Path, DateTime At, long Size, bool IsAutomatic = false);

public static class Backups
{
    private const string Pattern = "yyyy-MM-dd HH-mm-ss", End = ".sshvault", Automatic = " automatic";

    /// <summary>
    /// Copy the saved vault into a folder, and prove that the drive has it and that it opens. After an automatic backup the automatic ones that are no longer needed go. One that a person made
    /// stays until a person takes it away.
    /// </summary>
    /// <returns>The new backup.</returns>
    public static Backup Make(Vault vault, string folder, DateTime? now = null, bool isAutomatic = false)
    {
        ArgumentNullException.ThrowIfNull(vault);
        // Of an opened backup only the name of the vault counts. Its date is that of another day.
        string name = Read(vault.Path)?.Name ?? vault.Name;
        var at = now ?? DateTime.Now;
        at = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, at.Second);
        if (!Directory.Exists(folder)) throw new Problem(Reason.Missing, Path.GetFileName(folder));
        byte[] bytes = vault.Whole();
        try
        {
            for (int tries = 0; ; tries++)
            {
                string path = Path.Combine(folder, $"{name} {at.ToString(Pattern, CultureInfo.InvariantCulture)}{(isAutomatic ? Automatic : "")}{End}");
                if (File.Exists(path) && tries < 60) { at = at.AddSeconds(1); continue; }
                // Under this name it lies there only when it is whole.
                string part = path + VaultDisk.New;
                try
                {
                    VaultDisk.Write(part, bytes, replace: true);
                    if (!vault.Opens(VaultDisk.ReadFromDrive(part))) throw new Problem(Reason.NotTheSameAfterWriting, Path.GetFileName(path));
                    File.Move(part, path);
                }
                catch { File.Delete(part); throw; }
                if (isAutomatic)
                    try { Tidy(vault, folder, at); }
                    // The new one is there and good. The next one tidies up.
                    catch (Problem) { }
                return new(path, at, bytes.Length, isAutomatic);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, Path.GetFileName(folder), error); }
    }

    /// <summary>The name of the vault and the day in the name of a backup. Null for the file of a vault itself.</summary>
    public static (string Name, DateTime At, bool IsAutomatic)? Read(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        bool isAutomatic = name.EndsWith(Automatic, StringComparison.Ordinal);
        if (isAutomatic) name = name[..^Automatic.Length];
        return name.Length > Pattern.Length + 1 && name[^(Pattern.Length + 1)] == ' ' && DateTime.TryParseExact(name[^Pattern.Length..], Pattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? (name[..^(Pattern.Length + 1)], at, isAutomatic) : null;
    }

    /// <summary>
    /// Both places are on one drive as far as Windows tells, so a broken drive takes both. Two partitions of one disk look like two drives.
    /// </summary>
    public static bool IsOnDriveOf(Vault vault, string folder)
    {
        ArgumentNullException.ThrowIfNull(vault);
        return string.Equals(Path.GetPathRoot(Path.GetFullPath(folder)), Path.GetPathRoot(Path.GetFullPath(vault.Path)), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The backups of this vault in a folder, the newest first. Other files are left out, also vaults with the same name. A backup that was opened is the vault itself now, and nothing is its own backup.
    /// </summary>
    public static IReadOnlyList<Backup> List(Vault vault, string folder)
    {
        ArgumentNullException.ThrowIfNull(vault);
        return [.. List(vault.Id, folder).Where(backup => !IsFileOf(vault, backup.Path))];
    }

    /// <summary>The file in which this vault lives, also when another way leads to it: the letter of a drive and the name of its server, or a link to its folder.</summary>
    internal static bool IsFileOf(Vault vault, string path) =>
        string.Equals(Path.GetFullPath(path), Path.GetFullPath(vault.Path), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) || (FileMark.Of(path) is { } mark && mark == FileMark.Of(vault.Path));

    /// <summary>It throws <see cref="Reason.CannotRead"/> when the folder is there and doesn't show what it has.</summary>
    /// <param name="vault">The ID of the vault, for the time when it is gone and only its backups are left.</param>
    public static IReadOnlyList<Backup> List(string vault, string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var found = new List<Backup>();
        string[] files;
        try { files = Directory.GetFiles(folder, "*" + End); }
        // The drive went away just now.
        catch (DirectoryNotFoundException) { return []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotRead, Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), error); }
        foreach (string path in files)
        {
            if (Read(path) is not { } name) continue;
            try
            {
                using var file = File.OpenRead(path);
                byte[] start = new byte[VaultFormat.StartSize + VaultFormat.IdSize];
                file.ReadExactly(start);
                if (start.AsSpan().StartsWith("SSHVAULT"u8) && Convert.ToHexStringLower(start.AsSpan(VaultFormat.StartSize)) == vault) found.Add(new(path, name.At, file.Length, name.IsAutomatic));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return [.. found.OrderByDescending(backup => backup.At)];
    }

    /// <summary>
    /// The backups that the vault of now doesn't open: they are from before a new password or a new recovery code, and what counted then opens them.
    /// </summary>
    public static IReadOnlyList<Backup> WithOldKey(Vault vault, string folder) => [.. List(vault, folder).Where(backup => HasOldKey(vault, backup))];

    /// <summary>
    /// Delete the backups that something old still opens. It happens only when another one there opens now and has everything up to the last change, so the person never stands without a backup.
    /// Which ones go is known before the first one goes. From then on a lock changes nothing.
    /// </summary>
    /// <returns>The ones that are gone, and the ones that Windows didn't let go.</returns>
    public static (IReadOnlyList<Backup> Gone, IReadOnlyList<Backup> Left) DeleteOld(Vault vault, string folder)
    {
        ArgumentNullException.ThrowIfNull(vault);
        var all = List(vault, folder);
        if (!all.Any(backup => IsUpToDate(vault, backup))) throw new Problem(Reason.NotInBackup, vault.Name);
        List<Backup> gone = [], left = [];
        foreach (var backup in all.Where(backup => HasOldKey(vault, backup)).ToArray())
            try
            {
                File.Delete(backup.Path);
                gone.Add(backup);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { left.Add(backup); }
        return (gone, left);
    }

    private static bool HasOldKey(Vault vault, Backup backup)
    {
        try { return VaultDisk.Read(backup.Path) is { } file && vault.HasOtherKey(file); }
        catch (Problem) { return false; }
    }

    private static bool IsUpToDate(Vault vault, Backup backup)
    {
        try { return vault.IsUpToDate(VaultDisk.ReadFromDrive(backup.Path)); }
        catch (Problem) { return false; }
    }

    // A backup that can't be taken away disturbs nobody. The next one tries again.
    private static void Tidy(Vault vault, string folder, DateTime now)
    {
        Backup[] all = [.. List(vault, folder).Where(backup => backup.IsAutomatic)];
        foreach (var backup in all.Except(Keep(all, now)))
            try { File.Delete(backup.Path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The last ten, the last one of each of the last seven days and of each of the last twelve months that have one. Many backups of one afternoon can't push out the older ones.</summary>
    internal static IEnumerable<Backup> Keep(IEnumerable<Backup> all, DateTime now)
    {
        // A wrong clock can date a backup into the future. It stays, and it takes no place of another.
        var future = all.Where(backup => backup.At > now.AddDays(1)).ToArray();
        var rest = all.Except(future).OrderByDescending(backup => backup.At).ToArray();
        return
        [
            .. future.Concat(rest.Take(10))
                .Concat(rest.GroupBy(backup => backup.At.Date).Take(7).Select(day => day.First()))
                .Concat(rest.GroupBy(backup => (backup.At.Year, backup.At.Month)).Take(12).Select(month => month.First())).Distinct()
        ];
    }
}
