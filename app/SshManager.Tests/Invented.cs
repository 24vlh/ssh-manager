using Jsy.Desktop.Testing;
using System.Collections.Immutable;
using Jsy.Desktop;

namespace SshManager.Window.Tests;

/// <summary>Answers the window in the place of the engine. Every name, server, key, code and date in it is invented.</summary>
internal sealed partial class Invented : IDesk
{
    public const string Password = "gentle river on paper", Passphrase = "blue kettle", OldCode = "X76N1-F96BA-QBBPG-4BWYF-2ADHQ-C2D37-Q7MNQ", NextCode = "9E6MX-82KBM-Q711D-ANCB7-TXN4X-BKM4E-MCVFK";
    public const string PasteOfRsa = "SHA256:Ye5RkUw0zH3nQb8TsLx1VgPa7CdJm9oFi2KhNv4WqBt";
    private const string NewServer = "203.0.113.20", Silent = "198.51.100.99", Shut = "198.51.100.98", Behind = "198.51.100.97", OnWindows = "203.0.113.30", NoPasswords = "203.0.113.40", KnowsWork = "203.0.113.50";
    private static readonly ServerKey Before = new("Ed25519", "SHA256:Jd4sVb8NkXq2LmWt7RcYh0fPgZu5oEi3Ta9KxHv1QyC");
    private static readonly ServerKey Since = new("Ed25519", "SHA256:7KMZvJiF2wq9NcXb4RtLs0hYpGu3oEa8Dd1VxTn5WjQ"), First = new("Ed25519", "SHA256:nThbg6kXUpJWGl7E1IGOCspRomTxdCARLviKw6E5SY8");
    private static readonly ImmutableArray<ServerKey> Others = [new("RSA", PasteOfRsa), new("ECDSA", "SHA256:s3VhGm8YxPq1DkTw6LbNc0RjUe9ZaFo4KtIv7WyXr5M")];

    /// <summary>How long every answer takes.</summary>
    public TimeSpan Pace { get; set; } = TimeSpan.Zero;

    public Desk Now { get; private set; }
    public event Action? Changed;

    public Invented(Desk now) => Now = now;

    /// <summary>How often the window looked.</summary>
    public int LooksAtTunnels { get; private set; }
    /// <summary>What the next start says, or empty.</summary>
    public string NoTunnel { get; set; } = "";
    public Task LookAtTunnels() { LooksAtTunnels++; return Task.CompletedTask; }

    public async Task<Tunnel> Save(Tunnel tunnel)
    {
        await Work();
        MayRefuse();
        Done.Add($"save tunnel {tunnel.Name} {tunnel.Kind} {tunnel.Through} {tunnel.Port} {tunnel.Goal} {tunnel.Linux} {tunnel.StartsWithLinux}");
        var saved = tunnel with { Id = tunnel.Id.Length > 0 ? tunnel.Id : "t" + (Now.Tunnels.Length + 1), Since = null, Trouble = "" };
        Set(Now with { Tunnels = [.. Now.Tunnels.Where(one => one.Id != saved.Id), saved] });
        return saved;
    }

    public async Task Start(Tunnel tunnel)
    {
        await Work();
        MayRefuse();
        if (NoTunnel.Length > 0) throw new DeskProblem(NoTunnel);
        Done.Add("start tunnel " + tunnel.Name);
        Set(tunnel, one => one with { Since = DateTime.Now, Trouble = "" });
    }

    public async Task Stop(Tunnel tunnel)
    {
        await Work();
        Done.Add("stop tunnel " + tunnel.Name);
        Set(tunnel, one => one with { Since = null, Trouble = "" });
    }

    /// <summary>The connection goes, and the tunnel tries again.</summary>
    public void Breaks(Tunnel tunnel, string why) => Set(tunnel, one => one with { Since = null, Trouble = why });

    public async Task StartWithLinux(Tunnel tunnel, bool on)
    {
        await Work();
        Done.Add($"tunnel {tunnel.Name} starts by itself: {on}");
        Set(tunnel, one => one with { StartsWithLinux = on });
    }

    public async Task Remove(Tunnel tunnel)
    {
        await Work();
        Done.Add("remove tunnel " + tunnel.Name);
        Set(Now with { Tunnels = Now.Tunnels.RemoveAll(one => one.Id == tunnel.Id) });
    }

    private void Set(Tunnel tunnel, Func<Tunnel, Tunnel> change) => Set(Now with { Tunnels = [.. Now.Tunnels.Select(one => one.Id == tunnel.Id ? change(one) : one)] });

    private static readonly string Ssh = DiskFolder;
    private static PcNow Pc => new(true, true, "GitHub", [new("Ubuntu", true), new("Debian", false, Sentences.Of(LinuxNeeds.Systemd, "Debian"), LinuxNeeds.Systemd)], PcNow.UsualTime, true);

    private static string In(string program, string place) => T("{0} in {1}", program, place);

    private static KeyNow Key(string id, string name, string kind, ImmutableArray<string> opens, bool signs, Protection protection, DateTime? used, string fingerprint, int added, string liesAt = "") =>
        new(id, name, kind, opens, signs, protection, used, liesAt)
        {
            Fingerprint = "SHA256:" + fingerprint, Added = Day(added), Comment = name,
            Files = [new(name.ToLowerInvariant().Replace(' ', '_') + "_key", kind.StartsWith("RSA", StringComparison.Ordinal) ? 1823 : 419, KeyFormat.OpenSsh), new(name.ToLowerInvariant().Replace(' ', '_') + "_key.pub", 98)]
        };

    /// <summary>All is well.</summary>
    public static Desk Usual => new(
        new VaultNow("Mira's keys", @"D:\Vaults\Mira's keys.sshvault", Day(-210), (2, Day(-41)), ["Work", "GitHub"], new(@"E:\Backups", At(0, 7, 30))) { Others = [@"D:\Vaults\Studio North.sshvault"] },
        true, Pc,
        [
            new("home", "home-server", "mira@192.168.1.20", "Home", PlaceState.Works, At(-1, 18, 20), "ssh home-server") { Trusted = (new("Ed25519", "SHA256:4UoXy1MvBn7QeRt9KsWd3ZcGh6JfLp8TaYi2VmNb0Ek"), Day(-209)) },
            new("web1", "web-1", "deploy@web-1.example", "Work", PlaceState.Works, At(-3, 11, 5), "ssh web-1") { Port = 2222, Trusted = (new("Ed25519", "SHA256:c8PwFz5TgYh2JmNq6RbXv1KdSe4LaUo9WiGt7CyBn3Q"), Day(-88)) },
            new("github", "GitHub", "mira-north", "GitHub", PlaceState.Works, At(0, 8, 5), "git clone git@github.com:mira-north/notes.git", IsGit: true)
            {
                SiteAddress = "github.com", Folders = [new(@"D:\Code\Client", "Mira North", "mira@client.example", "Work")]
            },
            new("backup", "backup", "root@198.51.100.7", "Home", PlaceState.Works, At(-9, 14, 20), "ssh backup") { Trusted = (Before, Day(-120)) }
        ],
        [
            Key("k1", "Home", "Ed25519", ["home-server", "backup"], false, Protection.None, At(-1, 18, 20), "Qw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8Mm3NqWe5RtY", -209),
            Key("k2", "Work", "Ed25519", ["web-1", In("GitHub", @"D:\Code\Client")], false, Protection.Kept, At(-1, 9, 12), "Lk5JhGf8DsAq1WeRt4YuIo7PzXc2VbNm9QaZw6SxEdC", -88),
            Key("k3", "GitHub", "Ed25519", ["GitHub"], true, Protection.Kept, At(0, 8, 5), "Rf3VtGb6YhNu9JmIk2OlPq5AzWs8XeDc1RfVt4GbYhN", -190),
            Key("k4", "Old laptop", "RSA 2048", [], false, Protection.None, null, "Tg7BhYn4UjMi1KoLp8QaZw5SxEd2CrFv9TgBy6HnUjM", -209)
        ], []);

    /// <summary>The keys lie in files as well, as after the first start. That is no fault, but the person should know.</summary>
    public static Desk Hint => Usual with { Keys = [Usual.Keys[0] with { LiesAt = Ssh + @"\id_ed25519" }, Usual.Keys[1] with { LiesAt = Ssh + @"\work_key" }, Usual.Keys[2], Usual.Keys[3] with { LiesAt = Ssh + @"\id_rsa" }] };

    /// <summary>The vault knows a key that lies somewhere else.</summary>
    public static Desk WithHalf => Hint with { Keys = Hint.Keys.Add(Half) };
    private static KeyNow Half => Key("k5", "Studio PC", "Ed25519", [], false, Protection.None, null, "Zx4CvBn7MqWe2RtYu8IoPa1SdFg6HjKl3ZxCvBnM5Qw", -30) with { IsPublicOnly = true, Comment = "mira@studio", Files = [new("studio.pub", 93)] };

    /// <summary>One server shows another key than before.</summary>
    public static Desk Stopped => Usual with { Places = Usual.Places.SetItem(3, Usual.Places[3] with { State = PlaceState.Stopped }) };

    /// <summary>Somebody who looks after many servers, some with long names.</summary>
    public static Desk Many
    {
        get
        {
            string[] names = ["archive", "build-01", "build-02", "client-north-reporting-and-invoices", "client-north-web", "client-south-web", "database-primary", "database-replica", "docs", "gateway-berlin", "gateway-oslo", "home-server", "mail", "media", "monitoring", "nas", "office-printer-room", "staging-of-the-new-booking-system", "tools", "web-1", "web-2"];
            var all = names.Select((name, i) => new Place("m" + i, name, name == "client-north-reporting-and-invoices" ? "reports-readonly@reporting-and-invoices.internal.client-north.example" : $"deploy@{(i % 3 == 0 ? $"10.20.{i}.14" : name + ".example")}", i % 4 == 0 ? "Home" : "Work", i == 6 ? PlaceState.Stopped : i == 13 ? PlaceState.NotTried : PlaceState.Works, i == 13 ? null : At(-i, 9 + i % 8, 5 + 2 * i), "ssh " + name));
            return Usual with { Places = [.. all, Usual.Places[2]], Keys = Usual.Keys.RemoveAt(3) };
        }
    }

    /// <summary>One of each kind, and one that stopped by itself.</summary>
    public static Desk WithTunnels => Usual with
    {
        Tunnels =
        [
            new("t1", "Shop database", TunnelKind.ToThere, "web-1", 5433, "db.internal:5432", "Ubuntu", true, At(0, 7, 38)),
            new("t2", "Client site", TunnelKind.FromHere, "web-1", 8080, "localhost:3000", "Ubuntu", false, null),
            new("t3", "Browse from home", TunnelKind.Browse, "home-server", 1080, "", "Ubuntu", true, null) { Trouble = T("{0} didn't answer in time.", "home-server") }
        ]
    };
    /// <summary>Nothing of Git is switched on yet.</summary>
    public static Desk GitOff => Usual with { Pc = Pc with { Git = false, SignsWith = "", Linux = [new("Ubuntu", false), Pc.Linux[1]] } };
    public static Desk Locked => Usual with { IsOpen = false };
    public static Desk NoCode => Locked with { Vault = Usual.Vault! with { Code = null } };
    public static Desk Fresh => Usual with { Keys = [], Places = [], Pc = Pc with { SignsWith = "", Linux = [new("Ubuntu", false), Pc.Linux[1]] }, Vault = Usual.Vault! with { Code = null, KeptPassphrases = [], Backup = null, PasswordSince = DateTime.Today, Others = [] } };
    public static Desk OtherPc => Usual with { IsOpen = false, Vault = Usual.Vault! with { Path = $@"E:\Backups\Mira's keys {At(0, 7, 30):yyyy-MM-dd HH-mm-ss}.sshvault", IsBackup = true, Backup = null }, Pc = new(false, false, "", [new("Ubuntu", false)], PcNow.UsualTime, false), Keys = Usual.Keys.RemoveAt(3) };
    /// <summary>Nobody has made a vault yet. This PC and its Linux systems are there.</summary>
    /// <summary>The vault lies where it should, and nothing on this PC uses it. Key files in a Linux may be all that the person wants.</summary>
    public static Desk NotHere => Locked with { Pc = Pc with { Windows = false, Git = false, SignsWith = "", Linux = [new("Ubuntu", true) { Way = LinuxWay.EachTime }] } };
    public static Desk NoVault => Desk.Empty with { Pc = Pc with { Windows = false, Git = false, SignsWith = "", Linux = [new("Ubuntu", false), Pc.Linux[1]] } };
    public static Desk Of(VaultFile file) => Usual with { IsOpen = file == VaultFile.GoneWhileOpen, Vault = Usual.Vault! with { File = file } };
    public static Desk NoBackup => Hint with { Keys = Hint.Keys.SetItem(1, Hint.Keys[1] with { IsInBackup = false }), Vault = Usual.Vault! with { Backup = new(@"E:\Backups", At(-4, 7, 30), true, Sentences.Of(new Problem(Reason.CannotWrite, @"E:\Backups")).Message) } };
    public static Desk Away => NoBackup with { Vault = NoBackup.Vault! with { Backup = new(@"E:\Backups", At(-4, 7, 30)) { IsAway = true } } };
    /// <summary>The password is new, a backup was made after it, and the older ones still know the old one.</summary>
    public static Desk NewWords => Usual with { Vault = Usual.Vault! with { PasswordSince = At(0, 9, 10), Backup = new(@"E:\Backups", At(0, 9, 11)), Code = (3, DateTime.Today), OldBackups = Older, OnlyInOldBackups = Removed } };
    public static Desk SaidNo => Usual with { Silenced = In("Git", @"D:\Code\shop") };
    /// <summary>Something that ssh reads can't be written, in the words of the real program.</summary>
    public static Desk Forgetful => Usual with { IsForgetful = true };
    /// <summary>Another program holds the settings of this PC.</summary>
    public static Desk Unread => Desk.Empty with { Unread = @"D:\Tools\SSH Manager\Data\pc-MIRA-PC.json" };
    public static Desk Trouble => Usual with { Trouble = Sentences.Of(new Problem(Reason.CannotRead, "config")).Message };
    public static Desk FromBefore => Usual with { Vault = Usual.Vault! with { IsFromBefore = true } };
    /// <summary>Somebody opened a backup and works in it.</summary>
    public static Desk InBackup => Usual with { Vault = OtherPc.Vault! with { Backup = Usual.Vault!.Backup } };
    /// <summary>A cloud program left a second file, because two PCs saved at the same time.</summary>
    public static Desk SecondCopy => Usual with { Vault = Usual.Vault! with { Copies = [new(@"D:\Vaults\My keys-STUDIO-PC.sshvault", "one")] } };
    public static Desk SameDrive => Usual with { Vault = Usual.Vault! with { Backup = new(@"D:\Backups", At(0, 7, 30)) { IsOnDriveOfVault = true } } };
    public static Desk PasswordChanged => Locked with { Vault = Usual.Vault! with { WhyLocked = T("Its password or its recovery code was changed on another PC, so we locked it here. Use the password of now.") } };
    public static LinuxNow Not(LinuxNeeds needs) => new("Debian", false, Sentences.Of(needs, "Debian"), needs);
    public static Desk Twice => Usual with { Vault = Usual.Vault! with { Conflicts = [new("web1", "web-1", At(-1, 9, 40), "STUDIO-PC", At(-1, 17, 15), [(T("Address"), "web-1.example", "web-1.example"), (T("Port"), "2222", "22022"), (T("Login"), "deploy", "mira")])] } };

    private static readonly ImmutableArray<(string Name, bool IsKey)> Removed = [("Studio", true), ("printer-room", false)];
    private static DateTime Day(int days) => DateTime.Today.AddDays(days);
    // What happens in front of the person happens at this minute. With the real one no two pictures of a screen would be the same.
    private static DateTime Moment => At(0, 10, 30);
    /// <summary>One server asks each time, although its key doesn't.</summary>
    public static Desk OwnRule => Usual with { Places = [.. Usual.Places.Select(place => place.Name == "backup" ? place with { AsksEachTime = true } : place)] };

    private static DateTime At(int days, int hour, int minute) => Day(days).AddHours(hour).AddMinutes(minute);

    /// <summary>The fields for a folder ask this computer and never the one on which the checks run. So they say the same everywhere.</summary>
    public static void Ground()
    {
        var computer = new InventedDrives().Drive("C:", 61L << 30).Drive("D:", 410L << 30).Drive("E:", 118L << 30).Drive("F:", 12L << 30);
        foreach (string there in new[] { DiskFolder, Profile + @"\Documents", @"D:\Vaults", @"D:\Backups", @"D:\Keys", @"D:\Code\Client", @"D:\Code\shop", @"D:\Code\studio", @"E:\Backups", StickFolder }) computer.Folder(there);
        computer.File(@"D:\Vaults\Studio.sshvault", 40_000);
    }

    /// <summary>Another state, for a picture.</summary>
    public void Show(Desk desk) => Set(desk);

    private void Set(Desk now)
    {
        Now = now;
        Changed?.Invoke();
    }

    private Task Work(CancellationToken stop = default) => Pace == TimeSpan.Zero ? Task.CompletedTask : Task.Delay(Pace, stop);

    public void AskAgain() => Set(Now with { Silenced = "" });
    public void Leave(string hint) => Set(Now with { Left = Now.Left.Add(hint) });

    // ---- Servers and Git

    public Typed? Read(string text) => TypedServer.Read(text) is { } typed
        ? new Typed((typed.Login.Length > 0 ? typed.Login + "@" : "") + typed.Address + (typed.Port == 22 ? "" : ":" + typed.Port), typed.Address, typed.NotUsed) : null;

    public IVisit Visit(string text)
    {
        var typed = Read(text)!;
        return new Way(this, typed, Now.Places.FirstOrDefault(place => !place.IsGit && (place.Name.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase) || place.Who == typed.Who)));
    }

    public IVisit Visit(Place place) => new Way(this, Read(place.Who)!, place);
    /// <summary>So many logins were tried at the same time, at most.</summary>
    public int TriedAtOnce { get; private set; }
    private int tries;
    public bool EndedTrying { get; private set; }
    public async Task<LoginNow> TryLogin(Place place, CancellationToken stop)
    {
        TriedAtOnce = Math.Max(TriedAtOnce, ++tries);
        try { await Task.Delay(Pace + TimeSpan.FromMilliseconds(5), stop); }
        catch (OperationCanceledException) { EndedTrying = true; throw; }
        finally { tries--; }
        if (place.Name == "behind") throw new DeskProblem(T("The server on the way needs {0}, and we don't have its passphrase. Press Connect and type it.", "Guard"));
        var kind = place.State == PlaceState.Stopped ? LoginTest.OtherServerKey : place.Key.Length == 0 ? LoginTest.NotCompared : place.Name == "nas" ? LoginTest.NoAnswer : place.Key == "Old RSA" ? LoginTest.TakesNoKey : LoginTest.Works;
        return new(kind, Sentences.Of(kind, place.Name, place.Key, place.IsGit, place.IsGit ? place.Who : ""));
    }
    /// <summary>Where a name is missing or was taken back. Everywhere else ssh finds it.</summary>
    public Dictionary<string, NameState> Names { get; } = [];
    public async Task<NameNow> LookAtName(Place place, string linux, CancellationToken stop)
    {
        await Work(stop);
        var state = Names.GetValueOrDefault(linux);
        return new(linux, state, state switch { NameState.Written => T("Written, and ssh finds {0} with it", place.Who), NameState.Missing => T("Missing. Another program has changed the settings of ssh there"), NameState.TakenBack => T("You took it back here"), _ => T("Other settings of ssh there lead it to {0}", "mira@198.51.100.4") });
    }
    public async Task<NameNow> SetName(Place place, string linux, bool isThere)
    {
        await Work();
        MayRefuse();
        Done.Add($"name {place.Name} {linux} {isThere}");
        Names[linux] = isThere ? NameState.Written : NameState.TakenBack;
        return await LookAtName(place, linux, default);
    }
    public void Change(Place place) => Set(Now with { Places = [.. Now.Places.Select(own => own.Id == place.Id ? place : own)] });
    public string PublicLine(string key) => "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIInventedInventedInventedInventedInvented1 " + key;

    public ImmutableArray<GitSite> Sites { get; } = [new("GitHub", "github.com"), new("GitLab", "gitlab.com"), new("Bitbucket", "bitbucket.org"), new("Codeberg", "codeberg.org")];
    public string GitName => "Mira North";

    /// <summary>What the desk says to the next thing that somebody asks of it. Every refusal has to be seen.</summary>
    public string Refuses { get; set; } = "";
    private void MayRefuse()
    {
        if (Refuses.Length > 0) throw new DeskProblem(Refuses);
    }

    /// <summary>The servers answer only the first question.</summary>
    public bool IsShy { get; set; }

    /// <summary>The person has pasted the key and saved it.</summary>
    public bool IsKeySaved { get; set; }
    public int PagesOpened { get; private set; }
    public void OpenKeysPage(GitSite site) => PagesOpened++;

    /// <summary>SSH Manager is registered at GitHub. It isn't yet, so the usual pictures don't show this way.</summary>
    public bool IsRegistered { get; set; }
    public bool CanSignInTo(GitSite site) => IsRegistered && site.Name == "GitHub";
    public void OpenSignIn() => PagesOpened++;
    public void OpenKeysAtGitHub() => PagesOpened++;
    public IGitHubWay SignInToGitHub() => new InventedGitHub(this);
    /// <summary>How many sign-ins are open, what was asked for last, and the answer that the person gives at GitHub.</summary>
    public int SignIns { get; private set; }
    public string SignedInFor { get; private set; } = "";
    public TaskCompletionSource<string> AtGitHub { get; set; } = new();

    private sealed class InventedGitHub : IGitHubWay
    {
        private readonly Invented desk;
        public InventedGitHub(Invented desk) => (this.desk, desk.SignIns) = (desk, desk.SignIns + 1);
        public void Dispose() => desk.SignIns--;
        public async Task<string> Ask(bool login, bool sign, CancellationToken stop)
        {
            await desk.Work(stop);
            desk.SignedInFor = (login ? "login " : "") + (sign ? "sign" : "");
            return "7F3K-92QD";
        }
        public Task<string> Put(string key, bool login, bool sign, CancellationToken stop) => desk.AtGitHub.Task.WaitAsync(stop);
    }

    /// <summary>How the next trial of a signature ends. Null when Git signs.</summary>
    public string? Unsigned { get; set; }
    /// <summary>The vault is open already, and the desk still looks at the rest of this PC until this is over.</summary>
    public TaskCompletionSource? StillLooks { get; set; }
    public List<string> Tried { get; } = [];
    /// <summary>In this Linux Git can't sign.</summary>
    public string UnsignedIn { get; set; } = "";

    public async Task<SignedNow> TrySigning(string folder, CancellationToken stop, string linux = "")
    {
        Tried.Add(folder + linux);
        await Work(stop);
        if (Unsigned is { } why) throw new DeskProblem(why);
        if (linux.Length > 0 && UnsignedIn == linux) throw new DeskProblem(T("Git isn't installed in {0}.", new LinuxNow(linux, true).Shown));
        var own = Now.Places.SelectMany(place => place.Folders).FirstOrDefault(one => one.Folder == folder);
        return own is null ? new("Mira North", "mira@example.com", Now.Pc.SignsWith) : new(own.Name, own.Address, own.Key);
    }

    /// <summary>The names of the places whose lines were asked for.</summary>
    public List<string> Shown { get; } = [];
    /// <summary>The app lies on such a drive.</summary>
    public (string Name, DriveKind Kind)? Drive { get; set; }
    public Task<(string Name, DriveKind Kind)?> DriveAtSignIn() => Task.FromResult(Drive);

    public async Task<PcLines> LinesFor(string place)
    {
        await Work();
        Shown.Add(place);
        string home = System.IO.Path.GetDirectoryName(DiskFolder)!, slashes = home.Replace('\\', '/'), files = T("Your servers, their keys and the public halves of yours. No private key is among them."), above = T("At the top, before your own lines");
        return place switch
        {
            "Windows" => new([new(DiskFolder + @"\config", above, ["Include jsy-ssh-manager/config"]), new(DiskFolder + @"\jsy-ssh-manager", files, [])], []),
            "Git" => new([new(home + @"\.gitconfig", "", [$"core.sshCommand = \"{slashes}/.ssh/jsy-ssh-manager/ssh-link.exe\" ssh", "gpg.format = ssh", $"gpg.ssh.program = {slashes}/.ssh/jsy-ssh-manager/ssh-link.exe", $"gpg.ssh.allowedSignersFile = {slashes}/.ssh/jsy-ssh-manager/allowed_signers", "user.signingKey = key::ssh-ed25519 AAAAC3Nz… GitHub", "commit.gpgSign = true", "tag.gpgSign = true"])], [("commit.gpgSign", "false")]),
            _ => new([new("~/.ssh/config", above, ["Include jsy-ssh-manager/config"]), new("~/.ssh/jsy-ssh-manager", files, []), new("~/.gitconfig", T("At its end"), ["[includeIf \"gitdir:/\"]", "path = ~/.ssh/jsy-ssh-manager/git"]), new("~/.config/systemd/user", T("They connect this Linux with SSH Manager, and run only while something asks for a key."), []) { Files = T("Two small files of our own") }], [])
        };
    }
    public ImmutableArray<PcChange> WhatChanges =>
    [
        new("Windows", DiskFolder + @"\config", T("One line at the top: {0}", "Include jsy-ssh-manager/config") + "\n" + T("Everything else in it stays as it is, and without the switch the line goes again.")),
        new("Windows", DiskFolder + @"\jsy-ssh-manager", T("Files of our own: your servers, their keys and the public halves of yours. No private key is among them.")),
        new("Git", T("The settings of Git for your account"), T("Our values for {0}. What you had there before comes back without the switch.", "core.sshCommand, gpg.format, gpg.ssh.program, gpg.ssh.allowedSignersFile, user.signingKey, commit.gpgSign, tag.gpgSign")),
        new("Linux", "~/.ssh/config", T("One line at the top: {0}", "Include jsy-ssh-manager/config") + "\n" + T("Everything else in it stays as it is, and without the switch the line goes again.")),
        new("Linux", "~/.gitconfig", T("One line at its end leads to our settings for Git."))
    ];

    public async Task<string?> AskSite(GitSite site, string key, CancellationToken stop)
    {
        await Work(stop);
        MayRefuse();
        return Now.Places.FirstOrDefault(place => place.IsGit && place.Name == site.Name) is { } known && known.Key == key ? known.Who : IsKeySaved ? key switch { "Work" => "mira-client", "Home" => "mira-studio", _ => "mira-north" } : null;
    }

    /// <summary>The repositories on this PC. Each is at GitHub.</summary>
    public List<FolderWay> Ways { get; } = [WayAt(@"D:\Code\notes", false), WayAt(@"D:\Code\shop", true), WayAt(@"D:\Code\Client\site", true) with { Key = "Work", WhyFixed = T("This folder belongs to an account of its own. Git reaches it only with SSH and the key {0}.", "Work") }];
    private static FolderWay WayAt(string folder, bool isSsh)
    {
        string name = folder[(folder.LastIndexOf('\\') + 1)..], ssh = $"git@github.com:mira-north/{name}.git", https = $"https://github.com/mira-north/{name}.git";
        return new(folder, isSsh, "GitHub", [new("remote.origin.url", isSsh ? ssh : https, ssh, https)]);
    }
    public async Task<ImmutableArray<FolderWay>> FoldersOf(Place site) { await Work(); return site.SiteAddress == "github.com" ? [.. Ways.OrderBy(way => way.Folder)] : []; }
    public async Task<FolderWay> AddFolder(string folder, Place site)
    {
        await Work();
        if (folder.Contains("empty", StringComparison.Ordinal)) throw new DeskProblem(T("The repository in {0} doesn't connect to {1}.", folder, site.Name));
        Ways.Add(WayAt(folder, false) with { LosesLogin = true });
        return Ways[^1];
    }
    public async Task ChangeWay(Place site, FolderWay way, bool isSsh)
    {
        await Work();
        MayRefuse();
        int at = Ways.FindIndex(one => one.Folder == way.Folder);
        Ways[at] = way with { IsSsh = isSsh, LosesLogin = false, Addresses = [.. way.Addresses.Select(one => one with { Now = isSsh ? one.Ssh : one.Https })] };
    }

    public void Use(GitSite site, string key, string account) =>
        Set(Now with { Places = Now.Places.RemoveAll(place => place.Name == site.Name).Add(new(site.Name, site.Name, account, key, PlaceState.Works, Moment, $"git clone git@{site.Address}:{account}/notes.git", IsGit: true) { SiteAddress = site.Address }) });

    // ---- Keys

    public static ImmutableArray<FoundThing> OnThisPc =>
    [
        new("f1", "Home", "id_ed25519, Ed25519", FoundState.New) { IsOpen = true },
        new("f2", "Work", "work_key, Ed25519", FoundState.NeedsPassphrase),
        new("f3", "Old laptop", "id_rsa, RSA 2048", FoundState.New) { IsOpen = true },
        new("s1", "home-server", T("{0}, with the key {1}", "mira@192.168.1.20", "Home"), FoundState.New, true),
        new("s2", "web-1", T("{0}, with the key {1}", "deploy@web-1.example", "Work"), FoundState.New, true),
        new("x1", "notes.txt", T("Not a key"), FoundState.NotAKey)
    ];

    public static ImmutableArray<FoundThing> Dropped =>
    [
        new("f4", "studio", "studio.pem, Ed25519", FoundState.NeedsPassphrase),
        new("f5", "router", T("{0}, {1}, made with PuTTY", "router.ppk", "RSA 3072"), FoundState.New) { IsOpen = true },
        new("f6", "id_rsa", T("In your vault already, as {0}", "Old laptop"), FoundState.Known),
        new("h1", "Studio PC", T("{0}, {1}. Only the public half, so it opens nothing", "studio.pub", "Ed25519"), FoundState.New) { IsHalf = true },
        new("x2", "studio.crt", T("{0} is not a private key.", "studio.crt"), FoundState.NotAKey)
    ];

    /// <summary>What a panel asked for is still open.</summary>
    public bool HoldsFound { get; private set; }
    public bool HoldsCopies { get; private set; }
    public void DropFound() => HoldsFound = false;
    public void DropCopies() => HoldsCopies = false;

    public async Task<ImmutableArray<FoundThing>> Look(IReadOnlyList<string>? files)
    {
        await Work();
        MayRefuse();
        HoldsFound = true;
        return files is null ? OnThisPc : Dropped;
    }

    public string LookedInside { get; private set; } = "";
    public Task<ImmutableArray<FoundThing>> LookInside(string folder)
    {
        LookedInside = folder;
        return Look([folder]);
    }

    public async Task<string?> TakeIn(IReadOnlyList<string> things, IReadOnlyDictionary<string, Secret> passphrases)
    {
        await Work();
        if (passphrases.FirstOrDefault(one => Text(one.Value) != Passphrase).Key is { } wrong) return wrong;
        var chosen = OnThisPc.Concat(Dropped).Where(one => things.Contains(one.Id)).ToArray();
        Set(Now with
        {
            Keys = [.. Now.Keys, .. chosen.Where(one => !one.IsServer).Select(one => Key(one.Id, one.Name, one.Detail.Split(", ")[1].Split(". ")[0], [.. chosen.Where(server => server.IsServer && server.Detail.EndsWith(" " + one.Name, StringComparison.Ordinal)).Select(server => server.Name)], false, one.IsOpen ? Protection.None : passphrases.ContainsKey(one.Id) ? Protection.Kept : Protection.Asked, null, "Zx1CvBn8Mm3NqWe5RtYQw7eRt2YuIo9PaSd4FgHj6Kl", 0) with { IsInBackup = false })],
            Places = [.. Now.Places, .. chosen.Where(one => one.IsServer).Select(one => new Place(one.Id, one.Name, one.Detail.Split(',')[0], one.Detail.Split(' ')[^1], PlaceState.NotTried, null, "ssh " + one.Name))]
        });
        return null;
    }

    public async Task<KeyNow> MakeKey(string name, KeyKind kind, Secret? passphrase, string? comment = null)
    {
        await Work();
        var key = Key("made" + Now.Keys.Length, name, KindChoice.WordsOf(kind), [], false, passphrase is null ? Protection.None : Protection.Kept, null, "Mm3NqWe5RtYQw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8", 0) with { IsInBackup = false, Comment = comment ?? name };
        Set(Now with { Keys = Now.Keys.Add(key) });
        return key;
    }

    public async Task<bool> Try(KeyNow key, Secret? passphrase)
    {
        await Work();
        MayRefuse();
        return key.Protection != Protection.Asked || passphrase is not null && Text(passphrase) == Passphrase;
    }

    public void LockKey(string id) => Change(Now.Keys.First(key => key.Id == id) with { IsLocked = true });

    public async Task<bool> UnlockKey(string id, Secret password)
    {
        await Work();
        if (Text(password) != Password) return false;
        Change(Now.Keys.First(key => key.Id == id) with { IsLocked = false });
        return true;
    }

    public void Change(KeyNow key) => Set(Now with { Keys = [.. Now.Keys.Select(own => own.Id == key.Id ? key : own)] });

    public Action Remove(string id)
    {
        var before = Now;
        Set(Now with { Keys = Now.Keys.RemoveAll(key => key.Id == id), Places = Now.Places.RemoveAll(place => place.Id == id) });
        return () => Set(before);
    }

    /// <summary>What the last file was to be.</summary>
    public KeyFilesWanted? Wanted { get; private set; }

    public async Task<ImmutableArray<string>?> WriteFiles(KeyNow key, KeyFilesWanted wanted, Secret? passphrase, Secret? password, bool evenOpen = false)
    {
        await Work();
        Wanted = wanted;
        string name = wanted.Name.Length > 0 ? wanted.Name : key.Files.First(file => wanted.File.Length == 0 || file.Id == wanted.File).Name.Replace(".pub", "", StringComparison.Ordinal);
        if (wanted.Form == KeyForm.Half) return [name + ".pub"];
        if (password is null || Text(password) != Password) return null;
        MayWrite(evenOpen);
        return wanted.Form == KeyForm.Putty ? [wanted.Name.Length > 0 ? name : name + ".ppk"] : wanted.WithHalf ? [name, name + ".pub"] : [name];
    }

    /// <summary>The path of the other vault, and whether the servers go along.</summary>
    public (string Path, bool WithServers)? CopiedTo { get; private set; }
    public const string OtherPassword = "green lamp by the door";
    public async Task<KeyCopyAnswer> CopyToVault(KeyNow key, string path, Secret itsPassword, Secret password, bool withServers)
    {
        await Work();
        if (Text(password) != Password) return new(true, false);
        if (Text(itsPassword) != OtherPassword) return new(false, true);
        CopiedTo = (path, withServers);
        return new(false, false, "Studio", new(key.Name, false, withServers ? [.. key.Opens] : [], []));
    }

    /// <summary>Of which of its files the passphrase was read last.</summary>
    public string? ReadOf { get; private set; }
    public async Task<Secret?> ReadPassphrase(string key, Secret password, string file = "")
    {
        await Work();
        ReadOf = file;
        return Text(password) == Password ? Secret.FromText(Passphrase) : null;
    }

    public Action ForgetPassphrase(string key, string file = "")
    {
        var before = Now;
        var its = Now.Keys.First(one => one.Id == key);
        Set(Now with { Keys = Now.Keys.Replace(its, its with { Protection = Protection.Asked }), Vault = Now.Vault! with { KeptPassphrases = Now.Vault.KeptPassphrases.Remove(its.Name) } });
        return () => Set(before);
    }

    public async Task PutAway(KeyNow key)
    {
        await Work();
        Change(key with { LiesAt = "" });
    }

    // ---- The vault

    public async Task Create(string path, Secret password)
    {
        await Work();
        Set(Fresh with { Pc = Fresh.Pc with { Windows = false, Git = false, StartsWithWindows = false }, Vault = Fresh.Vault! with { Name = System.IO.Path.GetFileNameWithoutExtension(path), Path = path } });
    }

    public async Task<bool> Open(Secret password)
    {
        await Work();
        if (Text(password) != Password) return false;
        Set(Now with { IsOpen = true });
        if (StillLooks is { } until) await until.Task;
        return true;
    }

    public bool IsOldVault(string path) => path.Contains("Old PC", StringComparison.Ordinal);

    /// <summary>What a vault of version 4 brought, as long as it is kept.</summary>
    public OldVaultNow? Old { get; private set; }
    internal static OldVaultNow OldOne => new(6, 9, true, 7, true, [("old-router.key", T("{0} is not a private key.", "old-router.key"))]);

    public async Task<OldVaultNow?> ReadOldVault(string path, Secret password)
    {
        await Work();
        return Text(password) == Password ? Old = OldOne : null;
    }

    public void DropOldVault() => Old = null;

    public async Task<NewCode?> MakeFromOld(string path, Secret? password)
    {
        if (Old is null) throw new DeskProblem(T("The old vault isn't open any more. Choose it again."));
        using var own = password ?? Secret.FromText(Password);
        await Create(path, own);
        DropOldVault();
        return await MakeCode(own);
    }

    public void Lock() => Set(Now with { IsOpen = false });
    public void Choose(string path) => Set(Now with { IsOpen = false, Vault = (Now.Vault ?? Usual.Vault!) with { File = VaultFile.Fine } });

    public void ForgetOthers() => Set(Now with { Vault = Now.Vault! with { Others = [] } });

    public CodeShape CodeShape { get; } = new(RecoveryCode.Groups, RecoveryCode.Size, RecoveryCode.Letters, (group, typed) => RecoveryCode.CanBe(group, typed));

    public string FreePath(string name) => $@"D:\Vaults\{name}.sshvault";

    private static string Text(Secret secret) => System.Text.Encoding.UTF8.GetString(secret.Bytes);

    /// <summary>The next one, as the engine makes it.</summary>
    internal static NewCode CodeNumber(int number) => new(number, () => Secret.FromText(NextCode), (group, typed) => RecoveryCode.IsGroup(NextCode, group, typed));

    public async Task<NewCode?> OpenWithCode(Secret code, Secret password)
    {
        await Work();
        if (Text(code) != OldCode.Replace("-", "", StringComparison.Ordinal)) return null;
        Set(Now with { IsOpen = true, Vault = Now.Vault! with { Code = null, PasswordSince = DateTime.Today } });
        return CodeNumber(3);
    }

    public async Task<(bool IsRight, NewCode? Code)> ChangePassword(Secret now, Secret next, bool withCode)
    {
        await Work();
        if (Text(now) != Password) return (false, null);
        Set(Now with { Vault = Now.Vault! with { PasswordSince = Moment, Code = null, OldBackups = Now.Vault.Backup is null ? [] : Older, OnlyInOldBackups = Removed } });
        return (true, withCode ? CodeNumber(3) : null);
    }

    public async Task<NewCode?> MakeCode(Secret password)
    {
        await Work();
        if (Text(password) != Password) return null;
        return CodeNumber((Now.Vault!.Code?.Number ?? 0) + 1);
    }

    public async Task KeepCode(NewCode code)
    {
        await Work();
        Set(Now with { Vault = Now.Vault! with { Code = (code.Number, DateTime.Today) } });
    }

    public void DropCode(NewCode code) { }

    public async Task<bool> EndCode(Secret password)
    {
        await Work();
        if (Text(password) != Password) return false;
        Set(Now with { Vault = Now.Vault! with { Code = null } });
        return true;
    }

    public async Task BackUp(string folder, bool byItself)
    {
        await Work();
        if (Now.Vault!.Backup is { IsAway: true } away && away.Folder == folder) throw new DeskProblem(T("The drive of the backup isn't connected. Connect it, and back up again."));
        Set(Now with { Keys = [.. Now.Keys.Select(key => key with { IsInBackup = true })], Vault = Now.Vault! with { Backup = new(folder, Moment, byItself) } });
    }

    public async Task DeleteOldBackups()
    {
        await Work();
        MayRefuse();
        if (Now.Vault!.Backup is not { } last || last.At < Now.Vault.PasswordSince) throw new DeskProblem(T("No backup has everything that is in your vault now. Back up first. Nothing was deleted."));
        Set(Now with { Vault = Now.Vault with { OldBackups = [], OnlyInOldBackups = [] } });
    }

    public async Task MoveIn(string path)
    {
        await Work();
        string from = Now.Vault!.Path;
        Set(Now with { Vault = Now.Vault with { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path), IsBackup = false, Backup = new(System.IO.Path.GetDirectoryName(from)!, At(0, 7, 30)) } });
    }

    public ImmutableArray<BackupFile> Backups => Older;
    private static ImmutableArray<BackupFile> Older { get; } = [new(@"E:\Backups\1", At(0, 7, 30), true), new(@"E:\Backups\2", At(-2, 9, 12), true), new(@"E:\Backups\3", At(-20, 10, 0), false)];

    /// <summary>What the agent of Windows holds.</summary>
    public WindowsAgentNow InWindows { get; set; } = WindowsAgentNow.Empty;

    public async Task<WindowsAgentNow> LookIntoWindowsAgent()
    {
        await Work();
        return InWindows;
    }

    public async Task<WindowsAgentNow> TakeOutOfWindowsAgent(IReadOnlyList<string> keys)
    {
        await Work();
        MayRefuse();
        return InWindows = InWindows with { Ours = InWindows.Ours.RemoveAll(name => keys.Contains(name)) };
    }

    /// <summary>What the next test of a backup finds. Null is a good one.</summary>
    public BackupTest? Test { get; set; }

    public async Task<BackupTest?> TestBackup(string path, Secret? password = null)
    {
        await Work();
        if (Now.Vault!.OldBackups.Any(old => old.Path == path) && (password is null || Text(password) != Password)) return null;
        return Test ?? new([.. Now.Keys.Where(key => !key.IsPublicOnly && key.Protection != Protection.Asked).Select(key => key.Name)], [.. Now.Keys.Where(key => !key.IsPublicOnly && key.Protection == Protection.Asked).Select(key => key.Name)], [.. Now.Keys.Where(key => key.IsPublicOnly).Select(key => key.Name)], [], Now.Places.Length, []);
    }

    public async Task<ImmutableArray<Difference>?> Compare(string? path, Secret? password = null)
    {
        HoldsCopies = true;
        await Work();
        if (path is not null && Now.Vault!.OldBackups.Any(old => old.Path == path) && (password is null || Text(password) != Password)) return null;
        // The newest one was made after the last change, so nothing is missing in the vault.
        return path == Backups[0].Path ? [] :
        [
            new("d1", DifferenceKind.OnlyThere, "Studio", "Ed25519", true) { From = path is null ? Backups[1].At : null },
            new("d2", DifferenceKind.OnlyThere, "printer-room", "mira@192.168.1.44", false) { From = path is null ? Backups[2].At : null },
            new("d3", DifferenceKind.Changed, "web-1", T("{0} {1}, now {2}", T("Port"), "22", "2222"), false) { From = path is null ? Backups[2].At : null }
        ];
    }

    public IReadOnlyList<string> Taken { get; private set; } = [];

    public async Task Take(IReadOnlyList<string> differences)
    {
        await Work();
        Taken = differences;
    }

    public async Task PutTogether(VaultCopy copy)
    {
        await Work();
        Set(Now with { Vault = Now.Vault! with { Copies = Now.Vault.Copies.Remove(copy) } });
    }
    /// <summary>Which one of two versions the person took last.</summary>
    public bool? TookOther { get; private set; }
    public void Settle(Conflict conflict, bool takeOther)
    {
        TookOther = takeOther;
        Set(Now with { Vault = Now.Vault! with { Conflicts = Now.Vault.Conflicts.Remove(conflict) } });
    }

    public async Task SaveAgain(string path)
    {
        await Work();
        Set(Now with { Vault = Now.Vault! with { File = VaultFile.Fine, Path = path } });
    }

    public ImmutableArray<UseNow> Uses { get; } =
    [
        new(At(0, 8, 5), "GitHub", "GitHub", In("Git", @"D:\Code\shop")),
        new(At(0, 8, 3), "GitHub", T("Signed a commit"), In("Git", @"D:\Code\shop"), IsSignature: true),
        new(At(-1, 18, 20), "Home", "home-server", In("ssh", "Windows Terminal")),
        new(At(-1, 16, 42), "Home", "203.0.113.77", In(T("A program"), "Ubuntu"), T("You said no")),
        new(At(-1, 9, 12), "Work", "GitHub", In("Git", @"D:\Code\Client")),
        new(At(-3, 11, 5), "Work", "web-1", In("ssh", "Windows Terminal")),
        new(At(-9, 14, 20), "Home", "backup", T("You, with Connect")),
        new(At(-12, 23, 51), "GitHub", "gitlab.com", In("Git", @"D:\Code\shop"), T("You said no"))
    ];

    // ---- This PC

    public async Task Change(PcNow pc)
    {
        await Work();
        Set(Now with { Pc = pc });
    }

    public Task LookAt(string linux) => Work();

    private sealed class Way(Invented desk, Typed typed, Place? place) : IVisit
    {
        private string Login => typed.Who.Contains('@') ? typed.Who[..typed.Who.IndexOf('@')] : "mira";
        private Place? agreed;
        private ServerKey? renewed;
        public string Address => place?.Name ?? typed.Address;

        public async Task<VisitStep> Go(CancellationToken stop)
        {
            await Task.Delay(desk.Pace, stop);
            if (place is { State: PlaceState.Stopped }) return new OtherServerKey(place, Before, Day(-120), Since);
            if (place is not null) return new Arrived(Keep(place with { State = PlaceState.Works, Used = Moment }));
            if (typed.Address == Behind) throw new DeskProblem(T("The way goes through {0}, and nobody has compared its server key yet. Connect to {0} first.", "nas"));
            if (typed.Address == Shut) return new ClosedAtOnce(Shut, "The connection was closed before an SSH identification string was received.");
            return typed.Address == Silent ? new NoAnswer(Silent, T("No answer."), $"connect to {Silent} port 22: Connection timed out") : new FirstTime(typed.Address, First, typed.NotUsed);
        }

        public async Task<ImmutableArray<ServerKey>> OtherKeys(CancellationToken stop)
        {
            await Task.Delay(desk.Pace, stop);
            return desk.IsShy ? throw new DeskProblem(T("{0} ended the connection before it said anything. After a few failed logins many servers do that for some minutes.", typed.Address)) : Others;
        }

        public async Task<VisitStep> Trust(ServerKey key, CancellationToken stop)
        {
            await Task.Delay(desk.Pace, stop);
            if (place is null) return new NoKeyFits(typed.Address, Login, typed.Address == KnowsWork ? [] : [.. desk.Now.Keys.Where(own => !own.Signs).Take(2).Select(own => own.Name)], typed.Address != NoPasswords, typed.Address == NewServer ? "web-2" : typed.Address);
            renewed = key;
            return new NoKeyFits(place.Address, Login, [place.Key], true, place.Name);
        }

        public async Task<VisitStep> TryKey(string key, CancellationToken stop)
        {
            await Task.Delay(desk.Pace, stop);
            return typed.Address == KnowsWork && key == "Work" ? new Arrived(Keep(Made(key, typed.Address, PlaceState.Works, Moment))) : new NoKeyFits(typed.Address, Login, [key], typed.Address != NoPasswords, typed.Address);
        }

        private Place Made(string key, string name, PlaceState state, DateTime? used) => new(name, name, Login + "@" + typed.Address, key, state, used, "ssh " + name) { Trusted = (First, DateTime.Today) };

        public async Task<VisitStep?> PutKey(Secret password, string key, string name, CancellationToken stop)
        {
            await Task.Delay(desk.Pace, stop);
            if (Text(password) != Password) return null;
            agreed = place is null ? Made(key, name, PlaceState.Works, Moment) : place with { Key = key, Name = name, State = PlaceState.Works, Used = Moment, Trusted = (renewed!, DateTime.Today) };
            return typed.Address == OnWindows ? new OpensMore(typed.Address, Login, key) : new Arrived(Keep(agreed));
        }

        public async Task<VisitStep> PutKeyForAll(CancellationToken stop)
        {
            await Task.Delay(desk.Pace, stop);
            return new Arrived(Keep(agreed!));
        }

        public string NewName => place is null && typed.Address is Silent or Shut ? "web-3" : "";
        public void KeepForLater(string key, string name) => Keep(Made(key, name, PlaceState.NotTried, null) with { Trusted = key.Length == 0 ? null : (First, DateTime.Today) });

        public void Dispose() { }

        private Place Keep(Place now)
        {
            var places = desk.Now.Places.Any(other => other.Id == now.Id) ? desk.Now.Places.Select(other => other.Id == now.Id ? now : other) : desk.Now.Places.Append(now);
            desk.Set(desk.Now with { Places = [.. places], Keys = [.. desk.Now.Keys.Select(own => own.Name == now.Key && !own.Opens.Contains(now.Name) ? own with { Opens = own.Opens.Add(now.Name) } : own)] });
            return now;
        }
    }
}
