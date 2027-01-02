using System.Text;

namespace SshManager;

/// <summary>
/// Lets the ssh of this account use the app: one line in the person's own configuration and one folder beside it. Turning off takes both back.
/// </summary>
/// <param name="ssh">The .ssh folder.</param>
/// <param name="agent">The address of the app's pipe, with slashes.</param>
public sealed class SshSetup(string ssh, string agent)
{
    // One letter for each byte. The person's file can have any encoding, and every byte of it has to stay.
    private static readonly Encoding Bytes = Encoding.Latin1;
    private string Config => Path.Combine(ssh, "config");
    private string Folder => Path.Combine(ssh, SshConfigWriter.Folder);

    /// <summary>The first configuration of the person, from before the app wrote its line. It is never replaced.</summary>
    public string Kept => Config + ".before-ssh-manager";

    /// <summary>The ssh-link that came with the app. A copy lies beside the files for ssh, because the app can move and the settings of Git and Linux can't follow it.</summary>
    public string? Link { get; init; }

    /// <summary>The program that ssh-link starts when a key is needed and nobody listens. Null when it is to start nothing.</summary>
    public string? Starts { get; init; }

    /// <summary>Where the copy lies.</summary>
    public string LinkCopy => Path.Combine(Folder, LinkName);

    private const string LinkName = "ssh-link.exe", Old = ".old", GitName = "git.ssh", Signers = "allowed_signers", Start = "start";

    /// <summary>The configuration for a Git that uses the app while the ssh in a terminal doesn't.</summary>
    public string ForGit => Path.Combine(Folder, GitName);

    /// <summary>Whose signatures Git shows as good.</summary>
    public string AllowedSigners => Path.Combine(Folder, Signers);

    /// <summary>The configuration of a Git account that counts in single folders.</summary>
    public string ForFolder(string entry) => Path.Combine(Folder, SshConfigWriter.ForFolder(entry));

    /// <summary>Where ssh reads the servers of the app.</summary>
    public string Servers => Path.Combine(Folder, "config");

    /// <summary>The address that ssh and the ways from Linux were told last. Empty when nobody told them one. Another program that serves the same account writes its own here.</summary>
    public string Told
    {
        get
        {
            try { return File.ReadAllText(Path.Combine(Folder, "agent")).Trim(); }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return ""; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotRead, SshConfigWriter.Folder, error); }
        }
    }

    /// <summary>ssh reads the files of the app.</summary>
    public bool IsOn => SshConfigWriter.HasInclude(Own()) && File.Exists(Path.Combine(Folder, "config"));

    /// <summary>Write the names of the servers and the public keys. Only files that changed are written, and those of removed keys go.</summary>
    /// <param name="forFolders">The entries of the Git accounts that count in single folders.</param>
    /// <param name="hidden">The servers whose names the person took out of this account.</param>
    public void Update(IEnumerable<Entry> entries, IEnumerable<string>? forFolders = null, IReadOnlySet<string>? hidden = null)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            BringLink();
            var files = SshConfigWriter.Build(entries, agent, "~/.ssh/" + SshConfigWriter.Folder, forFolders, OfComputer, hidden: hidden);
            // The configuration comes last, so that it never names a file that isn't there yet.
            foreach (var (name, text) in files.Where(file => file.Key != "agent").OrderBy(file => file.Key == "config")) Replace(Path.Combine(Folder, name), Bytes.GetString(Encoding.UTF8.GetBytes(text)));
            Replace(ForGit, Bytes.GetString(Encoding.UTF8.GetBytes(SshConfigWriter.ForGit(OfComputer))));
            if (Starts is null) File.Delete(Path.Combine(Folder, Start));
            else Replace(Path.Combine(Folder, Start), Bytes.GetString(Encoding.UTF8.GetBytes(Starts + "\n")));
            // The last one. ssh-link waits for this address, and then ssh reads the rest.
            if (files.TryGetValue("agent", out string? address)) Replace(Path.Combine(Folder, "agent"), Bytes.GetString(Encoding.UTF8.GetBytes(address)));
            foreach (string path in Directory.EnumerateFiles(Folder).Where(path => !files.ContainsKey(Path.GetFileName(path)) && BelongsToEntry(Path.GetFileName(path)))) File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, SshConfigWriter.Folder, error); }
    }

    public void TurnOn(IEnumerable<Entry> entries, IEnumerable<string>? forFolders = null, IReadOnlySet<string>? hidden = null)
    {
        Update(entries, forFolders, hidden);
        try
        {
            string text = Own();
            if (SshConfigWriter.HasInclude(text)) return;
            if (text.Length > 0 && !File.Exists(Kept)) VaultDisk.Write(Kept, Bytes.GetBytes(text));
            // A line further down does nothing, so it goes when the right one comes.
            Replace(Config, SshConfigWriter.WithInclude(SshConfigWriter.WithoutInclude(text)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, "config", error); }
    }

    /// <summary>Say whose signatures Git shows as good.</summary>
    /// <param name="usual">The key that signs, or null when the app signs nothing.</param>
    /// <param name="others">The addresses and keys of the accounts in single folders.</param>
    public void Allow(PublicKey? usual, IEnumerable<(string Address, PublicKey Key)> others)
    {
        try
        {
            if (usual is null && !others.Any()) File.Delete(AllowedSigners);
            else Replace(AllowedSigners, Bytes.GetString(Encoding.UTF8.GetBytes(SshConfigWriter.AllowedSigners(others, usual))));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, Signers, error); }
    }

    /// <summary>Take the line out of the person's configuration. The files stay for Git and Linux.</summary>
    public void RemoveLine()
    {
        try
        {
            if (!File.Exists(Config)) return;
            string text = Own(), without = SshConfigWriter.WithoutInclude(text);
            if (without.Length == 0 && !File.Exists(Kept)) File.Delete(Config);
            else if (without != text) Replace(Config, without);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, "config", error); }
    }

    /// <summary>Take the line and the folder away. Files that the app didn't write stay.</summary>
    public void TurnOff()
    {
        RemoveLine();
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (string path in Directory.EnumerateFiles(Folder).Where(path => Path.GetFileName(path) is "agent" or "config" or "known_hosts" or Signers or Start or GitName or LinkName or LinkName + Old || BelongsToEntry(Path.GetFileName(path)))) File.Delete(path);
            if (!Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, "config", error); }
    }

    private void BringLink()
    {
        if (Link is null) return;
        byte[] ours = File.ReadAllBytes(Link);
        if (File.Exists(LinkCopy) && File.ReadAllBytes(LinkCopy).AsSpan().SequenceEqual(ours)) return;
        File.WriteAllBytes(LinkCopy + ".new", ours);
        // A Linux may be using it at this moment. Windows lets a running program be renamed, but not replaced.
        if (File.Exists(LinkCopy)) File.Move(LinkCopy, LinkCopy + Old, true);
        File.Move(LinkCopy + ".new", LinkCopy);
        try { File.Delete(LinkCopy + Old); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private string Own()
    {
        if (!File.Exists(Config)) return "";
        string text = Bytes.GetString(File.ReadAllBytes(Config));
        // Two bytes for each letter: ssh can't read such a file, and a line of ours would not make it better.
        return text.Contains('\0', StringComparison.Ordinal) ? throw new Problem(Reason.CannotRead, "config") : text;
    }

    private static string OfComputer => OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ssh", "ssh_config").Replace('\\', '/') : "/etc/ssh/ssh_config";

    // "4f0c….pub" and "git-4f0c….ssh", with the ID of an entry.
    private static bool BelongsToEntry(string file) =>
        (file.EndsWith(".pub", StringComparison.Ordinal) ? file[..^4] : file.StartsWith("git-", StringComparison.Ordinal) && file.EndsWith(".ssh", StringComparison.Ordinal) ? file[4..^4] : "") is { Length: 24 } id && id.All(char.IsAsciiHexDigitLower);

    // In one step, so that a program that reads at this moment gets the old file or the new one. A link stays a link, because its target is replaced.
    private static void Replace(string path, string text)
    {
        if (File.Exists(path))
        {
            if (File.ReadAllText(path, Bytes) == text) return;
            path = File.ResolveLinkTarget(path, true)?.FullName ?? path;
        }
        string fresh = path + ".ssh-manager-new";
        // On the drive before it takes the place. After a power cut the person's own configuration would otherwise be empty.
        VaultDisk.Write(fresh, Bytes.GetBytes(text), replace: true);
        OneStep.Replace(fresh, path);
    }
}
