using System.Collections.Immutable;

namespace SshManager.Window;

// Key files outside the vault: those of this account, of a login of a Linux, or of any folder. All of it works without a vault.

/// <summary>Where key files lie.</summary>
/// <param name="Linux">Empty for this PC.</param>
/// <param name="Login">A login of that Linux, or empty for its usual one.</param>
/// <param name="Folder">A folder of this PC, or empty for the usual one of the account.</param>
public sealed record FilePlace(string Linux = "", string Login = "", string Folder = "")
{
    public static FilePlace ThisPc { get; } = new();
    /// <param name="name">See <see cref="LinuxName"/>.</param>
    public static FilePlace In(string name) => new(LinuxName.Parts(name).Linux, LinuxName.Parts(name).Login);

    public bool IsLinux => Linux.Length > 0;
    /// <summary>The usual folder of an account, where ssh looks by itself.</summary>
    public bool IsAccount => Folder.Length == 0;
    public string Name => LinuxName.Of(Linux, Login);
    public string Shown => IsLinux ? Login.Length == 0 ? Linux : T("{0} in {1}", Login, Linux) : Folder.Length > 0 ? Folder : T("This PC");
}

/// <summary>What is wrong with a key file. All but the last two can be put right.</summary>
public enum FileTrouble
{
    /// <summary>Other accounts can read it, and then ssh refuses it.</summary>
    OpenToOthers,
    /// <summary>Its lines end as in Windows, or the last one has no end, and ssh refuses it.</summary>
    BadLines,
    /// <summary>The public half is missing.</summary>
    NoHalf,
    /// <summary>The public file beside it belongs to another key.</summary>
    OtherHalf,
    /// <summary>It belongs to another login.</summary>
    OtherOwner,
    /// <summary>It is a link to a file in another place. It is only shown.</summary>
    IsLink
}

/// <summary>One key file outside the vault.</summary>
/// <param name="Kind">For example "Ed25519".</param>
/// <param name="InVault">The name of the same key in the vault, empty when the vault doesn't have it, or null while no vault is open or the kind isn't known yet.</param>
public sealed record FileNow(FilePlace Place, string Path, string Name, string Kind, string? InVault = null)
{
    public string Fingerprint { get; init; } = "";
    public string Comment { get; init; } = "";
    public KeyFormat Format { get; init; }
    public long Size { get; init; }
    public bool HasPassphrase { get; init; }
    /// <summary>It is a public half alone. It opens nothing.</summary>
    public bool IsPublicOnly { get; init; }
    /// <summary>The person has typed the passphrase, so the two halves are known to belong together.</summary>
    public bool IsProven => Proven is not null;
    public ImmutableArray<FileTrouble> Trouble { get; init; } = [];
    public bool CanBeRepaired { get; init; }
    /// <summary>Whether ssh of a Linux can use it without asking, or null outside a Linux.</summary>
    public KeyReady? Ready { get; init; }
    /// <summary>What the engine knows about it. An invented file has none.</summary>
    internal KeyThere? There { get; init; }
    internal PublicKey? Proven { get; init; }
}

/// <summary>Whether a key file in a Linux is open, which means that ssh uses it without asking.</summary>
/// <param name="Until">When it closes by itself, or null when this Linux stops.</param>
/// <param name="AtStart">It opens by itself whenever this Linux starts.</param>
/// <param name="UpTo">ssh opened it itself, and it stays open at most so many minutes from then.</param>
/// <param name="IsOther">WSL Manager opened it, and its time is known only there.</param>
public sealed record KeyReady(bool IsOpen, DateTime? Until = null, bool AtStart = false, int UpTo = 0, bool IsOther = false);

/// <summary>What lies in one place.</summary>
/// <param name="Folder">As the person finds it there.</param>
/// <param name="LeftOut">Files that look like keys and can't be read as one, with the reason.</param>
public sealed record FilesNow(FilePlace Place, string Folder, ImmutableArray<FileNow> Files, ImmutableArray<(string Name, string Why)> LeftOut)
{
    /// <summary>Something that the person should know about what was just done, or empty.</summary>
    public string Word { get; init; } = "";
}

/// <summary>What stops working when a key file goes, and whether the key lives on somewhere.</summary>
/// <param name="InVault">As in <see cref="FileNow.InVault"/>.</param>
/// <param name="IsInBackup">A backup of the vault has it too.</param>
/// <param name="Places">The servers and sites in the vault that open with this key.</param>
/// <param name="Hosts">The names in the configuration of ssh there that name this file. "*" means every server.</param>
/// <param name="Git">The settings of Git there that name this file.</param>
/// <param name="IsUsual">ssh tries a file with this name at every server by itself, so more can depend on it than anybody can see.</param>
/// <param name="Others">Other files in the same place with the same key.</param>
public sealed record FileUse(string? InVault, bool IsInBackup, ImmutableArray<string> Places, ImmutableArray<string> Hosts, ImmutableArray<string> Git, bool IsUsual, ImmutableArray<string> Others)
{
    /// <summary>Nobody knows of another copy. Whoever deletes this one may lose the key for good.</summary>
    public bool IsLast => string.IsNullOrEmpty(InVault) && Others.IsEmpty;
}

/// <summary>What came of a login that nobody was asked for.</summary>
/// <param name="Words">What happened and what to do.</param>
/// <param name="Said">The words of ssh.</param>
public sealed record AccessNow(Access Kind, string Words, string Said)
{
    public bool IsIn => Kind == Access.Opens;
}

/// <summary>The jobs with key files outside the vault. Each names the file that was seen: one that changed in the meantime is left alone.</summary>
public interface IKeyFiles
{
    /// <summary>The logins of a Linux that a person can use. Asking starts it.</summary>
    Task<ImmutableArray<LinuxLogin>> Logins(string linux);
    /// <summary>The key files of one place. Nothing is changed or kept. Of a private key in a Linux only the public half comes here.</summary>
    Task<FilesNow> LookAt(FilePlace place);
    /// <summary>Files that somebody picked or dropped. A public half alone is shown too.</summary>
    Task<FilesNow> LookAt(IReadOnlyList<string> files);
    /// <summary>The line for a server or a site.</summary>
    string PublicLine(FileNow file);
    /// <summary>Open the key once and look whether its halves belong together.</summary>
    /// <returns>The file with what is known now, or null when the passphrase is wrong.</returns>
    Task<FileNow?> Try(FileNow file, Secret? passphrase);
    /// <summary>Take this one into the open vault. The file stays.</summary>
    /// <param name="passphrase">The vault keeps it. Without one the person is asked each time.</param>
    /// <returns>Null when the passphrase is wrong.</returns>
    Task<KeyNow?> TakeIn(FileNow file, Secret? passphrase);
    /// <summary>Put a key of the vault there as a file.</summary>
    /// <param name="passphrase">What is to protect the file of a key without a passphrase, or the passphrase of a key of PuTTY that the vault doesn't keep.</param>
    /// <param name="password">The password of the vault. Nothing secret leaves it without that.</param>
    /// <param name="evenOpen">The person agreed to <see cref="NoRightsProblem"/>.</param>
    /// <returns>What lies there now, or null when the password is wrong.</returns>
    Task<FilesNow?> PutThere(KeyNow key, FilePlace place, string name, Secret? passphrase, Secret password, bool evenOpen = false);
    /// <summary>Make a new key there.</summary>
    /// <param name="intoVault">The open vault gets it too, under this name. Null for the file alone.</param>
    /// <param name="forPutty">One file for PuTTY, WinSCP and FileZilla in place of the two for ssh.</param>
    Task<FilesNow> MakeThere(FilePlace place, string name, KeyKind kind, string comment, Secret? passphrase, string? intoVault, bool evenOpen = false, bool forPutty = false);
    /// <summary>Put right what ssh refuses about it. A public half of another key keeps its content under another name.</summary>
    Task<FilesNow> Repair(FileNow file);
    /// <summary>What a person has to know before this file goes.</summary>
    Task<FileUse> WhoUses(FileNow file);
    /// <summary>Delete both halves. The private one goes first.</summary>
    Task<FilesNow> Delete(FileNow file);
    /// <summary>Open a key file of a Linux, so that ssh and Git of that login use it without asking, or change how long it stays open.</summary>
    /// <param name="passphrase">Null for a key whose passphrase is kept there.</param>
    /// <param name="minutes">So long it stays open, or 0 until this Linux stops.</param>
    /// <param name="atStart">From now on it opens at every start. Then its passphrase stays there, encrypted.</param>
    /// <returns>What lies there now, or null when the passphrase is wrong.</returns>
    Task<FilesNow?> OpenThere(FileNow file, Secret? passphrase, int minutes, bool atStart);
    /// <summary>ssh asks for their passphrases again. What opens at every start does that again the next time.</summary>
    Task<FilesNow> CloseThere(IReadOnlyList<FileNow> files);
    /// <summary>Log in from there as ssh does it, without asking anything and without changing anything.</summary>
    /// <param name="server">A name from the list, or what a person types after ssh.</param>
    Task<AccessNow> TryAccess(FilePlace place, string server);
}
