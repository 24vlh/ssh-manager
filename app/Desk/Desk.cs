using System.Collections.Immutable;

namespace SshManager.Window;

// What the window knows about the engine. It shows a Desk, asks for something, and gets a new Desk. It never sees a key, a file or a passphrase.

/// <summary>Something that the person can put right. The message says what happened, how things are now and what to do.</summary>
public class DeskProblem(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>This place protects no file, so everybody who reaches it could take the key. Nothing was written. The person can decide to do it all the same.</summary>
public sealed class NoRightsProblem(string message, Exception? inner = null) : DeskProblem(message, inner);

/// <summary>What a new key is made of.</summary>
public enum KeyKind
{
    /// <summary>Ed25519: short, and every server since 2014 knows it.</summary>
    Usual,
    /// <summary>RSA with 4096 bits, for old servers and devices.</summary>
    Rsa,
    /// <summary>ECDSA with 256 bits, where a rule asks for it.</summary>
    Ecdsa,
    Rsa3072,
    Ecdsa384,
    Ecdsa521
}

// ---- Servers and Git

public enum PlaceState { Works, NotTried, Stopped }

/// <summary>A server, or a site where Git logs in.</summary>
/// <param name="Who">For example "mira@192.168.1.20", or the name of the account on a Git site.</param>
/// <param name="Key">The name of the key that opens it.</param>
/// <param name="Command">What a person types in a terminal to get there.</param>
public sealed record Place(string Id, string Name, string Who, string Key, PlaceState State, DateTime? Used, string Command, bool IsGit = false)
{
    /// <summary>Not null for the row of a tunnel, which stands in the same list.</summary>
    public Tunnel? Tunnel { get; init; }
    public ImmutableArray<FolderAccount> Folders { get; init; } = [];
    public int Port { get; init; } = 22;
    /// <summary>The name of the server on the way there, or empty.</summary>
    public string Through { get; init; } = "";
    /// <summary>Programs on this server may ask for the keys.</summary>
    public bool MayHandOn { get; init; }
    /// <summary>Whether its key asks each time here. Null follows the key, as long as the person made no rule.</summary>
    public bool? AsksEachTime { get; init; }
    /// <summary>The key that the person trusts, and since when.</summary>
    public (ServerKey Key, DateTime Since)? Trusted { get; init; }
    /// <summary>For a site where Git logs in: its address, for example "github.com". <see cref="Who"/> has the account there.</summary>
    public string SiteAddress { get; init; } = "";
    public string Login => Who.Contains('@', StringComparison.Ordinal) ? Who[..Who.IndexOf('@', StringComparison.Ordinal)] : "";
    public string Address => Who[(Who.IndexOf('@', StringComparison.Ordinal) + 1)..];
}

/// <summary>A way through a server that stays open for other programs. It runs in a Linux.</summary>
/// <param name="Through">The name of the server.</param>
/// <param name="Port">Where it begins: here, or on the server when it shows something of this PC.</param>
/// <param name="Goal">Where it ends, for example "db.internal:5432". Empty for <see cref="TunnelKind.Browse"/>.</param>
/// <param name="Since">Since when it runs, or null.</param>
public sealed record Tunnel(string Id, string Name, TunnelKind Kind, string Through, int Port, string Goal, string Linux, bool StartsWithLinux, DateTime? Since)
{
    /// <summary>Why it has no connection although it is on, or empty.</summary>
    public string Trouble { get; init; } = "";
    /// <summary>It runs, or it has no connection and tries again.</summary>
    public bool IsOn => Since is not null || Trouble.Length > 0;
    /// <summary>What another program gets as its address.</summary>
    public string Address => Kind == TunnelKind.FromHere ? $"{Through}:{Port}" : $"localhost:{Port}";
}

/// <summary>How a repository on this PC connects to its Git site.</summary>
/// <param name="IsSsh">What Git really does, also when a setting turns one way into the other.</param>
/// <param name="Key">The name of the key that it uses with SSH.</param>
public sealed record FolderWay(string Folder, bool IsSsh, string Key, ImmutableArray<FolderAddress> Addresses)
{
    /// <summary>An address holds a login, which goes when the address changes.</summary>
    public bool LosesLogin { get; init; }
    /// <summary>Why the way can't be changed here, or empty.</summary>
    public string WhyFixed { get; init; } = "";
}

/// <summary>An address in a repository. None of them shows a password.</summary>
/// <param name="Name">The name of the setting, for example "remote.origin.url".</param>
public sealed record FolderAddress(string Name, string Now, string Ssh, string Https);

/// <summary>In this folder Git knows the person by another name.</summary>
/// <param name="Folder">Empty when the vault comes from another PC and nobody said yet where this account counts here.</param>
public sealed record FolderAccount(string Folder, string Name, string Address, string Key)
{
    /// <summary>Whether Git signs the commits there. Null does what everything else does.</summary>
    public bool? Signs { get; init; }
}

/// <summary>How Git signed a commit on this PC just now.</summary>
/// <param name="Name">Who the person is in Git there.</param>
/// <param name="Key">The name of the key that signed.</param>
public sealed record SignedNow(string Name, string Address, string Key);

/// <summary>What the switches for this PC write, for whoever wants to know it before.</summary>
/// <param name="For">What it is for, for example "Git".</param>
/// <param name="File">The file or the folder.</param>
/// <param name="Words">What stands there afterwards, and what comes back.</param>
public sealed record PcChange(string For, string File, string Words);

/// <summary>Exactly what one switch is about to write.</summary>
/// <param name="Replaced">The person's own values that count no more until the switch is off again.</param>
/// <param name="IsWhole">False while nobody has opened the vault. Then nothing is known yet about the key for signatures and the folders with an account of their own.</param>
public sealed record PcLines(ImmutableArray<FileLines> Files, ImmutableArray<(string Name, string Value)> Replaced, bool IsWhole = true);

/// <param name="File">The file or the folder.</param>
/// <param name="Where">Where in the file, or what lies in the folder.</param>
/// <param name="Lines">The lines. Empty for a folder.</param>
public sealed record FileLines(string File, string Where, ImmutableArray<string> Lines)
{
    /// <summary>The folder belongs to somebody else, and only these files in it are ours. Otherwise empty.</summary>
    public string Files { get; init; } = "";
}

/// <param name="Kind">For example "Ed25519". A server often has several, and the page of a provider lists them all.</param>
public sealed record ServerKey(string Kind, string Value);

/// <summary>What a typed or pasted text means.</summary>
/// <param name="NotUsed">The options of the line that the app leaves out.</param>
public sealed record Typed(string Who, string Address, ImmutableArray<string> NotUsed);

/// <summary>A site for Git.</summary>
public sealed record GitSite(string Name, string Address)
{
    /// <summary>The server key that the person trusts. Null for the big sites, whose real keys the app knows.</summary>
    public ServerKey? Trusted { get; init; }
}

/// <summary>Whether the ssh of one account knows a server by its name.</summary>
public enum NameState { Written, Missing, TakenBack, Other }

/// <param name="Linux">A Linux or a login of it, or empty for Windows.</param>
/// <param name="Words">The same for the person.</param>
public sealed record NameNow(string Linux, NameState State, string Words);

// ---- Keys

public enum Protection { Kept, Asked, None }

/// <param name="Opens">The names of the places, and an account in a folder such as "GitHub in D:\Code\Client".</param>
/// <param name="LiesAt">Where its file lies on this PC too, or empty.</param>
public sealed record KeyNow(string Id, string Name, string Kind, ImmutableArray<string> Opens, bool Signs, Protection Protection, DateTime? Used, string LiesAt = "")
{
    public string Fingerprint { get; init; } = "";
    /// <summary>What stands behind the public key. Whoever gets that reads it.</summary>
    public string Comment { get; init; } = "";
    public DateTime Added { get; init; }
    public bool AsksEachTime { get; init; }
    /// <summary>The person locked this one by itself. No program gets it, also while the vault is open.</summary>
    public bool IsLocked { get; init; }
    public bool IsInBackup { get; init; } = true;
    /// <summary>The vault has only the public half. It is good for knowing the key again and opens nothing.</summary>
    public bool IsPublicOnly { get; init; }
    /// <summary>The files that the vault keeps, the private one first.</summary>
    public ImmutableArray<KeptFile> Files { get; init; } = [];
}

/// <summary>One file of a key in the vault. It comes out again as it came in.</summary>
/// <param name="Format">Null for a public half.</param>
public sealed record KeptFile(string Name, long Size, KeyFormat? Format = null)
{
    /// <summary>It names the file among those of the key.</summary>
    public string Id { get; init; } = "";
    /// <summary>The folder that it came from, or empty.</summary>
    public string Folder { get; init; } = "";
    /// <summary>Two files of one key can have two passphrases.</summary>
    public Protection Protection { get; init; }
}

/// <summary>What leaves the vault as a file.</summary>
public enum KeyForm
{
    /// <summary>The file as it came into the vault, for ssh, Git and most programs.</summary>
    Original,
    /// <summary>A new file for PuTTY and what belongs to it.</summary>
    Putty,
    /// <summary>Only the public half. It is no secret, so it needs no password.</summary>
    Half
}

/// <param name="Name">Another name for the file, or empty for the one that it had.</param>
/// <param name="WithHalf">The public half goes beside the original.</param>
public sealed record KeyFilesWanted(string Folder, KeyForm Form = KeyForm.Original, string Name = "", bool WithHalf = true)
{
    /// <summary>One of several original files, by its <see cref="KeptFile.Id"/>. Empty for the one that the key works with.</summary>
    public string File { get; init; } = "";
}

/// <summary>Which password was wrong, if one was. Otherwise what the copy did.</summary>
/// <param name="Vault">The name of the other vault.</param>
public sealed record KeyCopyAnswer(bool IsPasswordWrong, bool IsItsPasswordWrong, string Vault = "", KeyCopied? Copied = null);

public enum FoundState { New, NeedsPassphrase, Known, NotAKey }

/// <summary>A key file or a server that lies on this PC and could go into the vault.</summary>
public sealed record FoundThing(string Id, string Name, string Detail, FoundState State, bool IsServer = false)
{
    /// <summary>Nothing protects the file.</summary>
    public bool IsOpen { get; init; }
    /// <summary>Only the public half of a key.</summary>
    public bool IsHalf { get; init; }
    /// <summary>A line can stand for many files that are no key.</summary>
    public int Files { get; init; } = 1;
}

// ---- The vault

public enum VaultFile { Fine, Missing, Damaged, GoneWhileOpen }

/// <param name="Problem">Why the last try didn't work, or empty. The date is that of the last good one.</param>
public sealed record BackupNow(string Folder, DateTime At, bool ByItself = true, string Problem = "")
{
    /// <summary>Its drive isn't connected now. That is usual for a stick and no fault. The next backup is made as soon as it is there.</summary>
    public bool IsAway { get; init; }
    /// <summary>It lies on the same drive as the vault, so a broken drive takes both.</summary>
    public bool IsOnDriveOfVault { get; init; }
}

/// <summary>One backup that is there. An older one can still have what was removed since.</summary>
public sealed record BackupFile(string Path, DateTime At, bool ByItself);

/// <summary>The same entry was changed here and on another PC.</summary>
public sealed record Conflict(string Id, string Name, DateTime Here, string OtherPc, DateTime There, ImmutableArray<(string What, string Here, string There)> Lines);

/// <param name="Name">The name of the vault. A backup has the one of its vault, without the date.</param>
/// <summary>The way into an account at GitHub.</summary>
public interface IGitHubWay : IDisposable
{
    /// <summary>A new code for the page of GitHub. The one before doesn't count any more.</summary>
    Task<string> Ask(bool login, bool sign, CancellationToken stop);
    /// <summary>Wait until the person allowed it, put the key there and forget the sign-in. The answer is the name of the account.</summary>
    Task<string> Put(string key, bool login, bool sign, CancellationToken stop);
}

/// <summary>What a vault of version 4 brings into a new one.</summary>
/// <param name="AsksPassphrases">Some keys have a passphrase. The old vault never kept one.</param>
/// <param name="Fingerprints">So many servers had only a fingerprint, so they are compared once more.</param>
/// <param name="KeepsPassword">Its password is good enough for the new one.</param>
/// <param name="LeftOut">Files that can't come along, and why.</param>
public sealed record OldVaultNow(int Keys, int Servers, bool AsksPassphrases, int Fingerprints, bool KeepsPassword, ImmutableArray<(string Name, string Why)> LeftOut)
{
    /// <summary>The name of the file that the servers would be in, when it isn't there.</summary>
    public string NoServerFile { get; init; } = "";
    /// <summary>Its name when it is there and can't be read.</summary>
    public string UnreadServerFile { get; init; } = "";
}

/// <param name="Code">Number and day of the recovery code, or null when there is none.</param>
/// <param name="KeptPassphrases">The names of the keys whose passphrase the vault keeps.</param>
public sealed record VaultNow(string Name, string Path, DateTime PasswordSince, (int Number, DateTime At)? Code, ImmutableArray<string> KeptPassphrases, BackupNow? Backup)
{
    public VaultFile File { get; init; }
    /// <summary>The drive of a missing vault when that is away or locked, for example "E:". Otherwise empty.</summary>
    public string Away { get; init; } = "";
    /// <summary>The file was gone or damaged when it was opened, so this is what the last save had replaced. The last change can be missing.</summary>
    public bool IsFromBefore { get; init; }
    /// <summary>Why the app locked it by itself when that needs a word, for example after a new password on another PC. Otherwise empty.</summary>
    public string WhyLocked { get; init; } = "";
    public ImmutableArray<Conflict> Conflicts { get; init; } = [];
    /// <summary>Files beside the vault that hold it too and have changes that it doesn't have.</summary>
    public ImmutableArray<VaultCopy> Copies { get; init; } = [];
    /// <summary>It was opened from a backup or from a drive that goes away again. Whoever goes on with it needs it on this PC, see <see cref="IDesk.MoveIn"/>.</summary>
    public bool IsBackup { get; init; }
    /// <summary>The backups that still open with an earlier password or recovery code.</summary>
    public ImmutableArray<BackupFile> OldBackups { get; init; } = [];
    /// <summary>What was removed from the vault, and of which only those backups can still have a copy.</summary>
    public ImmutableArray<(string Name, bool IsKey)> OnlyInOldBackups { get; init; } = [];
    /// <summary>Other vaults that were open on this PC.</summary>
    public ImmutableArray<string> Others { get; init; } = [];
}

/// <summary>A second file with the same vault. A cloud program makes one when two PCs save at the same time.</summary>
/// <param name="State">Names what this copy has. After another save there it is another one.</param>
public sealed record VaultCopy(string Path, string State);

public enum DifferenceKind { OnlyThere, Changed }

/// <summary>What another copy of the vault has that this one hasn't, or has in another way.</summary>
public sealed record Difference(string Id, DifferenceKind Kind, string Name, string Detail, bool IsKey)
{
    /// <summary>When all backups are looked at together: the day of the one that it comes from.</summary>
    public DateTime? From { get; init; }
}

/// <summary>What a backup is worth: every key in it was opened and signed.</summary>
/// <param name="Good">The names of the keys that signed.</param>
/// <param name="Unsure">Whole, and only the person knows the passphrase.</param>
/// <param name="Halves">Public halves. They open nothing, here as there.</param>
/// <param name="Newer">What was added or changed here since, so this backup doesn't have it as it is now.</param>
public sealed record BackupTest(ImmutableArray<string> Good, ImmutableArray<string> Unsure, ImmutableArray<string> Halves, ImmutableArray<(string Key, string Why)> Broken, int Servers, ImmutableArray<(string Name, bool IsKey)> Newer);

/// <param name="By">The program and where it runs, for example "Git in D:\Code\shop", or "You, with Connect" for this window.</param>
/// <param name="Refused">Why not, or empty.</param>
public sealed record UseNow(DateTime At, string Key, string Where, string By, string Refused = "", bool IsSignature = false);

/// <summary>How every recovery code looks. A group carries a sign that checks the others, so a mistake is named while somebody types.</summary>
/// <param name="Size">How many signs a group has.</param>
/// <param name="Signs">The signs that a code can have, as they stand on the paper.</param>
/// <param name="CanBe">Can this group stand at this place? Groups are counted from 1.</param>
public sealed record CodeShape(int Groups, int Size, string Signs, Func<int, string, bool> CanBe);

/// <summary>A recovery code that was just made. The person sees it once, and it opens nothing before <see cref="IDesk.KeepCode"/>.</summary>
/// <param name="Letters">The code with a hyphen between its groups. Each call gives a new copy, which whoever asked for it clears.</param>
/// <param name="IsGroup">The person read this group back from the paper. Groups are counted from 1.</param>
public sealed record NewCode(int Number, Func<Secret> Letters, Func<int, string, bool> IsGroup);

// ---- This PC

/// <summary>What a Linux lacks before it can use the keys.</summary>
public enum LinuxNeeds { Nothing, Systemd, Ssh, Way, Answer }

/// <param name="Name">The Linux, or a login of it that isn't the usual one, see <see cref="LinuxName"/>.</param>
/// <param name="WhyNot">Why it could not be connected the last time, or empty.</param>
public sealed record LinuxNow(string Name, bool IsOn, string WhyNot = "", LinuxNeeds Needs = LinuxNeeds.Nothing)
{
    /// <summary>Who opens the keys there.</summary>
    public LinuxWay Way { get; init; }
    /// <summary>With <see cref="LinuxWay.UntilItStops"/> so many minutes a key stays open, or 0 until this Linux stops.</summary>
    public int Minutes { get; init; }
    /// <summary>So many keys of the vault also lie there as files, as far as it was looked at.</summary>
    public int Files { get; init; }
    public string Linux => LinuxName.Parts(Name).Linux;
    /// <summary>Empty for the usual one.</summary>
    public string Login => LinuxName.Parts(Name).Login;
    /// <summary>For example "Ubuntu" or "root in Ubuntu".</summary>
    public string Shown => Login.Length == 0 ? Linux : T("{0} in {1}", Login, Linux);
}

/// <summary>Where the keys work, and when they stop.</summary>
/// <param name="SignsWith">The key that signs commits, or empty.</param>
/// <param name="LockAfter">So many minutes without the person lock the vault. With 0 no time does.</param>
public sealed record PcNow(bool Windows, bool Git, string SignsWith, ImmutableArray<LinuxNow> Linux, int LockAfter, bool StartsWithWindows)
{
    /// <summary>A program that needs a key starts SSH Manager when it is closed, and only the question comes.</summary>
    public bool StartsWhenNeeded { get; init; } = true;
    /// <summary>A starter on this PC waits for the drive on which SSH Manager lies, and starts it then.</summary>
    public bool WaitsForDrive { get; init; }
    /// <summary>The vault locks when Windows locks, and when the PC goes to sleep.</summary>
    public bool LocksWithWindows { get; init; } = true;
    /// <summary>Git is installed on this PC.</summary>
    public bool HasGit { get; init; } = true;
    /// <summary>What counts until the person chooses something else. Whoever opens the vault and goes to lunch leaves no open keys behind.</summary>
    public const int UsualTime = 30;
    /// <summary>Where the app opens the keys, for example "Windows", "Git" and "Ubuntu".</summary>
    public ImmutableArray<string> WorksIn => [.. Windows ? ["Windows"] : Array.Empty<string>(), .. Git ? ["Git"] : Array.Empty<string>(), .. Linux.Where(linux => linux.IsOn && linux.Way == LinuxWay.App).Select(linux => linux.Shown)];
}

/// <summary>Everything that the window shows at one moment.</summary>
/// <param name="Vault">Null at the very first start.</param>
/// <summary>What the agent of Windows holds. It works without the vault, also while that is locked.</summary>
/// <param name="Ours">The names of keys that the vault has whole. While it is locked nobody says which they are.</param>
/// <param name="Others">What is not in the vault, by its comment.</param>
public sealed record WindowsAgentNow(ImmutableArray<string> Ours, ImmutableArray<string> Others)
{
    public static WindowsAgentNow Empty { get; } = new([], []);
}

/// <param name="Left">Hints that the person has seen and left, by their name.</param>
public sealed record Desk(VaultNow? Vault, bool IsOpen, PcNow Pc, ImmutableArray<Place> Places, ImmutableArray<KeyNow> Keys, ImmutableArray<string> Left)
{
    public ImmutableArray<Tunnel> Tunnels { get; init; } = [];
    /// <summary>It runs as administrator, unlike the other programs of the person. See <see cref="IComputer.IsRaised"/>.</summary>
    public bool IsRaised { get; init; }
    /// <summary>The last one who asked again after the person had said no, or empty. For ten minutes it gets no key and no question, because some programs try every minute.</summary>
    public string Silenced { get; init; } = "";
    /// <summary>The settings of ssh, Git or a Linux could not be written after a change, so the keys may not work everywhere. The words say why. Otherwise empty.</summary>
    public string Trouble { get; init; } = "";
    /// <summary>The drive doesn't take what the app keeps about this PC, for example because it is full. The keys work, and after the end of the app this would be forgotten.</summary>
    public bool IsForgetful { get; init; }
    /// <summary>The file with the settings of this PC, while another program holds it. Until it can be read nobody knows which vault belongs to this PC. Otherwise empty.</summary>
    public string Unread { get; init; } = "";
    public static Desk Empty { get; } = new(null, false, new(false, false, "", [], PcNow.UsualTime, false), [], [], []);
    public ImmutableArray<string> WorksIn => IsOpen ? Pc.WorksIn : [];
    /// <summary>The keys that can open something or sign.</summary>
    public ImmutableArray<KeyNow> Usable => [.. Keys.Where(key => !key.IsPublicOnly)];
}

// ---- On the way to a server

public abstract record VisitStep;

/// <summary>The terminal is open and logged in.</summary>
public sealed record Arrived(Place Place) : VisitStep;

/// <summary>Nobody knows this server yet.</summary>
/// <param name="Key">The key that ssh would use. The server can have others, see <see cref="IVisit.OtherKeys"/>.</param>
public sealed record FirstTime(string Address, ServerKey Key, ImmutableArray<string> NotUsed) : VisitStep;

/// <summary>No key that the server saw opens it.</summary>
/// <param name="Shown">The names of the keys whose public half the server has seen on this way. With several keys that nobody used for a server yet it has seen none, because the person chooses.</param>
/// <param name="Name">A name for the server that is still free.</param>
public sealed record NoKeyFits(string Address, string Login, ImmutableArray<string> Shown, bool TakesPassword, string Name) : VisitStep;

/// <summary>The password was right. On this Windows server the key would open the account of every administrator, so it isn't there yet.</summary>
public sealed record OpensMore(string Address, string Login, string Key) : VisitStep;

public sealed record OtherServerKey(Place Place, ServerKey Before, DateTime Since, ServerKey Now) : VisitStep;

public sealed record NoAnswer(string Address, string Why, string Details) : VisitStep;

/// <summary>What a login shows that asks nobody.</summary>
public enum LoginTest
{
    Works,
    /// <summary>The server takes the key. Its passphrase is not in the vault, so the login ended there.</summary>
    KnowsKey,
    TakesNoKey, NoKey, NotCompared, OtherServerKey, NoAnswer, ClosedAtOnce
}

/// <param name="Words">What the server did and what helps.</param>
public sealed record LoginNow(LoginTest Kind, string Words)
{
    /// <summary>The key would open it.</summary>
    public bool IsGood => Kind is LoginTest.Works or LoginTest.KnowsKey;
}

/// <summary>Somebody took the connection and ended it before a word of ssh. Many servers do that for some minutes after a few failed logins.</summary>
public sealed record ClosedAtOnce(string Address, string Details) : VisitStep;

/// <summary>One way to one server. Each step says what comes next, and nothing is kept before the person agreed.</summary>
public interface IVisit : IDisposable
{
    string Address { get; }
    Task<VisitStep> Go(CancellationToken stop);
    /// <summary>
    /// The keys of other kinds that the server has. It takes a moment and some connections, so it is asked only when somebody compares with a key that isn't the first one.
    /// A <see cref="DeskProblem"/> says that the server didn't answer completely.
    /// </summary>
    Task<ImmutableArray<ServerKey>> OtherKeys(CancellationToken stop);
    /// <summary>The person has compared this key of the server. From now on the server has to prove itself with it.</summary>
    Task<VisitStep> Trust(ServerKey key, CancellationToken stop);
    /// <summary>The person chose this key. The server sees its public half, and when it knows it, the way is open.</summary>
    Task<VisitStep> TryKey(string key, CancellationToken stop);
    /// <summary>Log in with the password once and put the public key there. Null as the answer means that the password was wrong.</summary>
    Task<VisitStep?> PutKey(Secret password, string key, string name, CancellationToken stop);
    /// <summary>The person agreed to <see cref="OpensMore"/>. The way keeps the password for this one step and clears it when it is disposed.</summary>
    Task<VisitStep> PutKeyForAll(CancellationToken stop);
    /// <summary>A free name for this server, or empty when it is in the list already, or when it is a site for Git, which comes into the list with its key.</summary>
    string NewName { get; }
    /// <summary>The server stays in the list until it can be tried: somebody else puts the key there, or it doesn't answer now.</summary>
    /// <param name="key">Empty when nobody knows yet which key opens it.</param>
    void KeepForLater(string key, string name);
}

/// <summary>What the window asks the engine for. A thing that can be taken back returns how. A <see cref="DeskProblem"/> reaches the person where they are.</summary>
public interface IDesk : IKeyFiles
{
    Desk Now { get; }
    event Action? Changed;
    /// <summary>The person said no and wants to be asked again after all.</summary>
    void AskAgain();
    /// <summary>The person has seen a hint and wants no more of it.</summary>
    void Leave(string hint);

    // ---- Servers and Git
    Typed? Read(string text);
    /// <summary>A server that is in the list already is visited as that one.</summary>
    IVisit Visit(string text);
    IVisit Visit(Place place);
    /// <summary>
    /// Would a login there work now? No terminal opens and nobody is asked for anything. The server has to prove itself with the key that the person compared. A <see cref="DeskProblem"/> says why nobody could try.
    /// </summary>
    Task<LoginNow> TryLogin(Place place, CancellationToken stop);
    void Change(Place place);
    /// <summary>Does ssh know this server by its name there? ssh itself is asked, so this starts a Linux that stands still.</summary>
    /// <param name="linux">A Linux or a login of it in which the keys work, or empty for Windows.</param>
    Task<NameNow> LookAtName(Place place, string linux, CancellationToken stop);
    /// <summary>Write the name there, or take it out and leave it out. It stays away through every later change, until somebody writes it again.</summary>
    Task<NameNow> SetName(Place place, string linux, bool isThere);
    /// <summary>The line for the list of keys on a server, or for the page of a Git site.</summary>
    string PublicLine(string key);
    ImmutableArray<GitSite> Sites { get; }
    /// <summary>Open the page of the site where a person adds a key.</summary>
    void OpenKeysPage(GitSite site);
    /// <summary>SSH Manager can put a key into the account there, when the person signs in.</summary>
    bool CanSignInTo(GitSite site);
    /// <summary>The page of GitHub where the person types the code.</summary>
    void OpenSignIn();
    void OpenKeysAtGitHub();
    /// <summary>One sign-in for one key. It is forgotten when this is disposed.</summary>
    IGitHubWay SignInToGitHub();
    /// <summary>
    /// Log in there with this key. The answer is the name of the account, or null while the site doesn't know the key. Nothing is kept. Some sites, such as Bitbucket, know the key and
    /// name nobody. Then it is empty.
    /// </summary>
    Task<string?> AskSite(GitSite site, string key, CancellationToken stop);
    /// <summary>Git makes a commit in a small repository that goes away again, to see whether it really signs.</summary>
    /// <param name="folder">A folder with an account of its own. Empty for everywhere else.</param>
    /// <param name="linux">The Git of this Linux does it, see <see cref="LinuxNow.Name"/>. Empty for the Git of Windows.</param>
    Task<SignedNow> TrySigning(string folder, CancellationToken stop, string linux = "");
    /// <summary>The repositories on this PC that connect to this site, as far as they are known. Nobody searches the drives.</summary>
    Task<ImmutableArray<FolderWay>> FoldersOf(Place site);
    /// <summary>Show this folder with the others. It is refused when it doesn't connect to the site.</summary>
    Task<FolderWay> AddFolder(string folder, Place site);
    /// <summary>Write the other address into the repository. Nothing else there changes.</summary>
    Task ChangeWay(Place site, FolderWay way, bool isSsh);
    /// <summary>What the switches for this PC write into which files.</summary>
    ImmutableArray<PcChange> WhatChanges { get; }
    /// <summary>The lines that a switch is about to write. It writes nothing and starts no Linux.</summary>
    /// <param name="place">"Windows", "Git" or the name of a Linux.</param>
    Task<PcLines> LinesFor(string place);
    /// <summary>The drive of SSH Manager when it can be missing at the sign-in. Otherwise null.</summary>
    Task<(string Name, DriveKind Kind)?> DriveAtSignIn();
    /// <summary>From now on Git uses this key there, except in folders with an account of their own.</summary>
    void Use(GitSite site, string key, string account);
    /// <summary>The name that Git writes into commits now.</summary>
    string GitName { get; }

    // ---- Tunnels
    /// <summary>What the tunnels do now. A Linux that stands still is not started for it.</summary>
    Task LookAtTunnels();
    /// <summary>A new one, or a change. One that runs ends with it. The answer is the saved one.</summary>
    Task<Tunnel> Save(Tunnel tunnel);
    /// <summary>It runs when this ends. Otherwise a <see cref="DeskProblem"/> says why not.</summary>
    Task Start(Tunnel tunnel);
    Task Stop(Tunnel tunnel);
    Task StartWithLinux(Tunnel tunnel, bool on);
    Task Remove(Tunnel tunnel);

    // ---- The agent of Windows
    Task<WindowsAgentNow> LookIntoWindowsAgent();
    /// <summary>Take these keys out of it. Each stays in the vault. The answer is what is there then.</summary>
    Task<WindowsAgentNow> TakeOutOfWindowsAgent(IReadOnlyList<string> keys);

    // ---- Keys
    /// <summary>Look at these files, or without any at the usual place of this account. Nothing is changed or kept.</summary>
    Task<ImmutableArray<FoundThing>> Look(IReadOnlyList<string>? files);
    /// <summary>Look for keys in this folder and in every folder inside it. Links are not followed.</summary>
    Task<ImmutableArray<FoundThing>> LookInside(string folder);
    /// <param name="passphrases">The passphrases that the person typed, by the thing they belong to. Null as the answer is good, otherwise the thing whose passphrase is wrong.</param>
    Task<string?> TakeIn(IReadOnlyList<string> things, IReadOnlyDictionary<string, Secret> passphrases);
    /// <summary>The person doesn't choose from what <see cref="Look"/> found any more, so the content of those files goes from the memory.</summary>
    void DropFound();
    /// <param name="comment">What stands behind the public half. Null for the name of the key.</param>
    Task<KeyNow> MakeKey(string name, KeyKind kind, Secret? passphrase, string? comment = null);
    /// <summary>Its name, its comment and whether it asks each time.</summary>
    void Change(KeyNow key);
    /// <summary>From now on no program gets this key, until <see cref="UnlockKey"/>.</summary>
    void LockKey(string id);
    /// <summary>Programs get the key again. False when this isn't the password of the vault.</summary>
    Task<bool> UnlockKey(string id, Secret password);
    /// <summary>Open the key once and sign with it. That shows that the vault gives it back whole, and that both halves belong together. False when it needs a passphrase or this one is wrong.</summary>
    Task<bool> Try(KeyNow key, Secret? passphrase);
    /// <summary>Remove a key or a place. The answer takes it back.</summary>
    Action Remove(string id);
    /// <summary>Write the key as files. Null when the password of the vault is wrong. An open vault lets keys work, but nothing secret leaves it without the password.</summary>
    /// <param name="passphrase">For a file of PuTTY: what is to protect a key that has no passphrase, or the passphrase of the key when the vault doesn't keep it. Otherwise null.</param>
    /// <param name="password">Null only for the public half.</param>
    /// <param name="evenOpen">Also where everybody can read the file, because the person agreed to <see cref="NoRightsProblem"/>.</param>
    Task<ImmutableArray<string>?> WriteFiles(KeyNow key, KeyFilesWanted wanted, Secret? passphrase, Secret? password, bool evenOpen = false);
    /// <summary>Copy the key with its passphrases and all its files into another vault. It stays in this one. It leaves the vault, so that needs the password of this vault too.</summary>
    /// <param name="path">The file of the other vault.</param>
    /// <param name="withServers">The servers that it opens go along.</param>
    Task<KeyCopyAnswer> CopyToVault(KeyNow key, string path, Secret itsPassword, Secret password, bool withServers);
    /// <summary>The passphrase that the vault keeps for this key. Null when the password of the vault is wrong.</summary>
    /// <param name="file">One of its original files. Empty for the one that the key works with.</param>
    Task<Secret?> ReadPassphrase(string key, Secret password, string file = "");
    /// <summary>The person types the passphrase again from now on. The answer takes it back.</summary>
    Action ForgetPassphrase(string key, string file = "");
    /// <summary>Delete the file of this key on the PC. The vault and a backup have it. The key proves itself first, so the person is asked for a passphrase that the vault doesn't have.</summary>
    Task PutAway(KeyNow key);

    // ---- The vault
    CodeShape CodeShape { get; }
    /// <summary>Where a vault with this name lies on this PC when the person chooses nothing else. No file has this path yet.</summary>
    string FreePath(string name);
    Task Create(string path, Secret password);
    Task<bool> Open(Secret password);
    /// <summary>A file of version 4. It can't be used, only read.</summary>
    bool IsOldVault(string path);
    /// <summary>Read it, and keep what is in it until <see cref="MakeFromOld"/> or <see cref="DropOldVault"/>. Null when the password is wrong. The file stays as it is.</summary>
    Task<OldVaultNow?> ReadOldVault(string path, Secret password);
    /// <summary>Make a new vault with everything that the old one brings, and open it. The answer is a recovery code to write down.</summary>
    /// <param name="password">Null for the one of the old vault.</param>
    Task<NewCode?> MakeFromOld(string path, Secret? password);
    void DropOldVault();
    void Lock();
    /// <summary>Another vault, or a backup in its place.</summary>
    void Choose(string path);
    /// <summary>This PC forgets every vault except the present one: where it lies, its names and what was set here for it. The files stay.</summary>
    void ForgetOthers();
    /// <summary>The open vault gets a place on this PC and is used from there. The file that it came from stays, and its folder is the one for backups.</summary>
    Task MoveIn(string path);
    /// <summary>Set a new password with the recovery code. Null when the code is wrong, otherwise the next code. The used one is over, so until that is kept the vault has none.</summary>
    Task<NewCode?> OpenWithCode(Secret code, Secret password);
    /// <summary>Null when the password of now is wrong. The code in the answer is null when none was wanted.</summary>
    Task<(bool IsRight, NewCode? Code)> ChangePassword(Secret now, Secret next, bool withCode);
    /// <summary>The next code, or null when the password is wrong. The one from before stays good until this one is kept.</summary>
    Task<NewCode?> MakeCode(Secret password);
    /// <summary>The person has it on paper, so from now on it opens the vault.</summary>
    Task KeepCode(NewCode code);
    /// <summary>The person doesn't want it. It never opens anything.</summary>
    void DropCode(NewCode code);
    Task<bool> EndCode(Secret password);
    /// <summary>A backup that the person makes stays. The automatic ones remove only automatic ones.</summary>
    Task BackUp(string folder, bool byItself);
    /// <summary>Delete <see cref="VaultNow.OldBackups"/>. It works only when another backup there opens now and has everything.</summary>
    Task DeleteOldBackups();
    /// <summary>The backups in the folder of the last one, the newest first.</summary>
    ImmutableArray<BackupFile> Backups { get; }
    /// <summary>What one other copy has, or without a path all backups together. Then each thing comes from the newest one that still has it.</summary>
    /// <param name="password">For a copy that opens with another password than this vault, as an old backup does.</param>
    /// <returns>Null when this copy needs its own password, or when the one that was given is wrong.</returns>
    Task<ImmutableArray<Difference>?> Compare(string? path, Secret? password = null);

    /// <summary>Open a backup as after a loss and sign with every key in it. Nothing is changed. Null when the password of now doesn't open it, or the one that was typed.</summary>
    Task<BackupTest?> TestBackup(string path, Secret? password = null);
    Task Take(IReadOnlyList<string> differences);
    /// <summary>The person doesn't choose from what <see cref="Compare"/> found any more, so the other copies are closed.</summary>
    void DropCopies();
    void Settle(Conflict conflict, bool takeOther);
    /// <summary>Take over the changes of a copy that lies beside the vault. Where both changed the same thing, both stay until the person chooses.</summary>
    Task PutTogether(VaultCopy copy);
    Task SaveAgain(string path);
    ImmutableArray<UseNow> Uses { get; }

    // ---- This PC
    /// <summary>It writes into the settings of ssh, Git and Linux, so it can take some seconds.</summary>
    Task Change(PcNow pc);
    /// <summary>Look once more whether this Linux can be connected. That starts it.</summary>
    Task LookAt(string linux);
}

// ---- When another program waits

/// <summary>Who asks for a key.</summary>
/// <param name="Program">For example "Git". Null when nobody can say which one it is.</param>
/// <param name="Place">Where it runs: a folder, or a Linux.</param>
public sealed record Asker(string? Program, string Place)
{
    /// <summary>At the beginning of a sentence, where it is named first.</summary>
    public string First => Program ?? T("A program");

    /// <summary>Inside a sentence, once the reader knows who is meant.</summary>
    public string Then => Program ?? T("the program");

    public string Words => Place.Length == 0 ? First : T("{0} in {1}", First, Place);
}

public enum Allowed { No, Once, UntilLocked }

/// <summary>The questions that come to the front because another program waits. The desk asks one after the other, from any thread. Nobody there means no.</summary>
public interface IQuestions
{
    /// <summary>A program needs a key while the vault is locked. The window opens the vault with <see cref="IDesk.Open"/>.</summary>
    /// <param name="where">The name of the server or the site.</param>
    Task Locked(Asker asker, string where, string key, CancellationToken stop);
    /// <summary>A program needs a key that the person locked by itself. The window unlocks it with <see cref="IDesk.UnlockKey"/>.</summary>
    /// <param name="id">The entry of that key.</param>
    Task LockedKey(Asker asker, string where, string key, string id, CancellationToken stop);
    /// <summary>The key has a passphrase that the vault doesn't have.</summary>
    /// <param name="where">The server, empty for a signature, or null when the key only proves itself before its file on this PC goes.</param>
    /// <param name="isRight">Whether it opens the key. The second one says that the vault keeps it from now on.</param>
    Task Passphrase(Asker asker, string? where, string key, Func<Secret, bool, Task<bool>> isRight, CancellationToken stop);
    /// <summary>May this key be used there?</summary>
    /// <param name="proof">The fingerprint of the server key, when the server isn't in the list and nobody can name it. Otherwise empty.</param>
    /// <param name="why">Why the desk asks at all.</param>
    /// <param name="mayStay">The person can allow it until the vault locks.</param>
    Task<Allowed> Use(Asker asker, string where, string proof, string key, WhyAsked why, bool mayStay, CancellationToken stop);
    /// <summary>The first signature for Git after each unlock, for each place.</summary>
    /// <param name="person">The name in the commits.</param>
    /// <param name="why">It is the first one, or the person wants to be asked each time.</param>
    Task<Allowed> Sign(Asker asker, string key, string person, WhyAsked why, CancellationToken stop);
    /// <summary>Git wanted to log in, and the site knows none of the keys.</summary>
    void NoKey(Asker asker, GitSite site);
}

/// <summary>Why a key isn't simply used.</summary>
public enum WhyAsked
{
    /// <summary>The person wants to be asked each time.</summary>
    EachTime,
    /// <summary>It is the first signature with this key in this place since the vault was opened.</summary>
    FirstSignature,
    /// <summary>In the list this server has another key or another login.</summary>
    OtherKey,
    /// <summary>The server isn't in the list, or nobody can say which one it is.</summary>
    NotInList,
    /// <summary>A server where the person is logged in hands the request on.</summary>
    HandedOn,
    /// <summary>The program can't say whether it hands the key on, for example an old ssh.</summary>
    OldProgram
}
