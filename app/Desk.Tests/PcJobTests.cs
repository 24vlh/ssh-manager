using System.Diagnostics;
using System.Text;

namespace SshManager.Window.Tests;

/// <summary>Where the keys work on this PC: ssh, Git and Linux, on and off again.</summary>
public sealed class PcJobTests : DeskTest
{
    private string OwnConfig => Path.Combine(Pc.SshFolder, "config");
    private string Ours => Path.Combine(Pc.SshFolder, "jsy-ssh-manager");
    private string? Git(string name) => Pc.Run(Pc.Git!, Folder, "config", "--global", "--get", name) is { Code: 0 } said ? said.Said.TrimEnd('\n') : null;

    private async Task<RealDesk> Opened(params string[] keys)
    {
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        foreach (string key in keys) await desk.MakeKey(key, KeyKind.Usual, null);
        return desk;
    }

    [Fact]
    public async Task What_was_turned_on_goes_off_again_without_a_trace()
    {
        byte[] own = "# mine\r\nHost old\r\n  User me\r\n"u8.ToArray();
        await File.WriteAllBytesAsync(OwnConfig, own);
        Pc.Run(Pc.Git!, Folder, "config", "--global", "user.name", "Mira North");
        Pc.Run(Pc.Git!, Folder, "config", "--global", "core.sshCommand", "my-own-ssh");
        byte[] git = await File.ReadAllBytesAsync(Path.Combine(Pc.Home, ".gitconfig"));
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true, Git = true, SignsWith = "Home", StartsWithWindows = true });
        Assert.StartsWith("Include jsy-ssh-manager/config", await File.ReadAllTextAsync(OwnConfig), StringComparison.Ordinal);
        Assert.Equal(("true", "ssh"), (Git("commit.gpgSign"), Git("gpg.format")));
        Assert.True(Pc.Starts);
        // Without a key for signatures Git signs nothing, and the rest stays on.
        await desk.Change(desk.Now.Pc with { SignsWith = "" });
        Assert.Null(Git("commit.gpgSign"));
        Assert.Contains("ssh", Git("core.sshCommand"), StringComparison.Ordinal);
        Assert.NotEqual("my-own-ssh", Git("core.sshCommand"));
        await desk.Change(desk.Now.Pc with { Windows = false, Git = false, StartsWithWindows = false });
        Assert.Equal(own, await File.ReadAllBytesAsync(OwnConfig));
        Assert.Equal(git, await File.ReadAllBytesAsync(Path.Combine(Pc.Home, ".gitconfig")));
        Assert.False(Directory.Exists(Ours));
        Assert.False(Pc.Starts);
        Assert.Empty(desk.Now.WorksIn);
    }

    /// <summary>While the app is closed, ssh-link starts it. So Git goes to ssh through that one, in every folder, and a switch brings back what was before.</summary>
    [Fact]
    public async Task What_starts_the_app_is_told_which_program_it_is_and_goes_with_the_switch()
    {
        string start = Path.Combine(Ours, "start");
        var desk = await Opened("Home");
        Assert.True(desk.Now.Pc.StartsWhenNeeded);
        await desk.Change(desk.Now.Pc with { Windows = true, Git = true, SignsWith = "Home" });
        Assert.Equal(Pc.Program + "\n", await File.ReadAllTextAsync(start));
        Assert.Equal($"\"{Path.Combine(Ours, "ssh-link.exe")}\" ssh", Git("core.sshCommand"));
        await desk.Change(desk.Now.Pc with { StartsWhenNeeded = false });
        Assert.False(File.Exists(start));
        Assert.Equal($"\"{Pc.Ssh}\"", Git("core.sshCommand"));
        await desk.DisposeAsync();
        desk = Start();
        await desk.Settled;
        Assert.False(desk.Now.Pc.StartsWhenNeeded);
        // The program moved while it was closed. The next start says where it is now.
        Assert.True(await desk.Open(Typed()));
        await desk.Change(desk.Now.Pc with { StartsWhenNeeded = true });
        await desk.DisposeAsync();
        Pc.Program = "/mnt/stick/SSH Manager";
        desk = Start();
        await desk.Settled;
        Assert.Equal("/mnt/stick/SSH Manager\n", await File.ReadAllTextAsync(start));
    }

    [Fact]
    public async Task A_folder_that_was_moved_is_told_to_Windows_at_the_next_start()
    {
        var desk = await Opened();
        await desk.Change(desk.Now.Pc with { StartsWithWindows = true });
        await desk.DisposeAsync();
        Pc.StartWithWindows(false);
        desk = Start();
        await desk.Settled;
        Assert.True(Pc.Starts);
        await desk.Change(desk.Now.Pc with { StartsWithWindows = false });
        await desk.DisposeAsync();
        await Start().Settled;
        Assert.False(Pc.Starts);
    }

    [Fact]
    public async Task Without_Git_nothing_is_changed_and_the_reason_is_said()
    {
        var desk = await Opened("Home");
        Pc.Git = null;
        Assert.Contains("Git isn't installed", await Refused(() => desk.Change(desk.Now.Pc with { Windows = true, Git = true })), StringComparison.Ordinal);
        Assert.Equal((false, false), (desk.Now.Pc.Windows, desk.Now.Pc.Git));
        Assert.False(File.Exists(OwnConfig));
        await desk.Change(desk.Now.Pc with { Windows = true });
        Assert.Equal((true, false), (desk.Now.Pc.Windows, desk.Now.Pc.HasGit));
    }

    [Fact]
    public async Task A_configuration_that_cannot_be_written_is_said_and_tried_again()
    {
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true });
        // Somebody's own file in a form that ssh can't read either.
        byte[] strange = System.Text.Encoding.Unicode.GetBytes("Host x\n");
        await File.WriteAllBytesAsync(OwnConfig, strange);
        await desk.MakeKey("Work", KeyKind.Usual, null);
        await desk.Settled;
        Assert.Contains("can't be read", desk.Now.Trouble, StringComparison.Ordinal);
        Assert.Equal(strange, await File.ReadAllBytesAsync(OwnConfig));
        await File.WriteAllTextAsync(OwnConfig, "");
        await desk.Change(desk.Now.Pc);
        Assert.Equal("", desk.Now.Trouble);
        Assert.StartsWith("Include", await File.ReadAllTextAsync(OwnConfig), StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_a_restart_a_program_can_ask_before_anybody_opened_the_vault()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        server.Let(desk.PublicLine("Home"));
        await desk.Change(desk.Now.Pc with { Windows = true });
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}")) await visit.Trust(((FirstTime)await visit.Go(default)).Key, default);
        await desk.Settled;
        string before = await File.ReadAllTextAsync(Path.Combine(Ours, "agent"));
        await desk.DisposeAsync();
        Assert.NotEqual(0, Pc.Run(Pc.Ssh!, Folder, "127.0.0.1", "echo", "HERE").Code);
        desk = Start();
        await desk.Settled;
        Assert.NotEqual(before, await File.ReadAllTextAsync(Path.Combine(Ours, "agent")));
        Person.WhenLocked = async () => Assert.True(await desk.Open(Typed()));
        Pc.Client = Pc.Client with { Program = "ssh · Windows Terminal" };
        Assert.Equal((0, "HERE\n"), Pc.Run(Pc.Ssh!, Folder, "127.0.0.1", "echo", "HERE"));
        Assert.Equal(["locked: ssh in Windows Terminal, 127.0.0.1, Home"], Person.Asked);
        // Nobody sits there while Windows is locked, so nobody can be asked and nothing is given.
        Pc.IsLocked = true;
        Assert.NotEqual(0, Pc.Run(Pc.Ssh!, Folder, "127.0.0.1", "echo", "HERE").Code);
        Assert.Single(Person.Asked);
    }

    [Fact]
    public async Task The_question_for_the_password_ends_by_itself_when_the_vault_opens_in_the_window()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        server.Let(desk.PublicLine("Home"));
        await desk.Change(desk.Now.Pc with { Windows = true });
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}")) await visit.Trust(((FirstTime)await visit.Go(default)).Key, default);
        await desk.Settled;
        desk.Lock();
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // Nobody ever answers.
        Person.Looks = until => { asked.TrySetResult(); return Task.Delay(Timeout.Infinite, until); };
        var ssh = Task.Run(() => Pc.Run(Pc.Ssh!, Folder, "127.0.0.1", "echo", "HERE"));
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(await desk.Open(Typed()));
        Assert.Equal((0, "HERE\n"), await ssh.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Single(Person.Asked);
    }

    [Fact]
    public async Task A_key_locked_by_itself_is_there_for_nobody_until_the_password_unlocks_it()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        server.Let(desk.PublicLine("Home"));
        await desk.Change(desk.Now.Pc with { Windows = true });
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}")) await visit.Trust(((FirstTime)await visit.Go(default)).Key, default);
        await desk.Settled;
        (int Code, string Said) Ssh() => Pc.Run(Pc.Ssh!, Folder, "127.0.0.1", "echo", "HERE");
        KeyNow Home() => desk.Now.Keys.Single(key => key.Name == "Home");
        Assert.Equal((0, "HERE\n"), Ssh());
        await desk.MakeKey("Other", KeyKind.Usual, null);
        desk.LockKey(Home().Id);
        Assert.Equal((true, false), (Home().IsLocked, desk.Now.Keys.Single(key => key.Name == "Other").IsLocked));
        Assert.NotEqual(0, Ssh().Code);
        Assert.Equal("locked key: Git, 127.0.0.1, Home", Assert.Single(Person.Asked));
        // The app itself gets it no more than another program does.
        Assert.Contains("You have locked the key Home", (await Assert.ThrowsAsync<DeskProblem>(() => desk.Try(Home(), null))).Message);
        // A new name leaves the lock alone, and so does closing the vault.
        desk.Change(Home() with { Comment = "mine" });
        desk.Lock();
        Assert.True(await desk.Open(Typed()));
        Assert.True(Home().IsLocked);
        Assert.False(await desk.UnlockKey(Home().Id, Typed("wrong words on paper")));
        Assert.True(Home().IsLocked);
        desk.AskAgain();
        Person.WhenKeyLocked = async id => Assert.True(await desk.UnlockKey(id, Typed()));
        Assert.Equal((0, "HERE\n"), Ssh());
        Assert.False(Home().IsLocked);
        int before = Person.Asked.Count;
        Assert.Equal((0, "HERE\n"), Ssh());
        Assert.Equal(before, Person.Asked.Count);
    }

    [Fact]
    public async Task A_no_counts_for_a_while_and_can_be_taken_back()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        server.Let(desk.PublicLine("Home"));
        desk.Change(desk.Now.Keys[0] with { AsksEachTime = true });
        await desk.Change(desk.Now.Pc with { Windows = true });
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}")) await visit.Trust(((FirstTime)await visit.Go(default)).Key, default);
        await desk.Settled;
        (int Code, string Said) Ssh() => Pc.Run(Pc.Ssh!, Folder, "127.0.0.1", "echo", "HERE");
        Assert.NotEqual(0, Ssh().Code);
        Assert.Equal("use: Git, 127.0.0.1, Home, EachTime, True", Assert.Single(Person.Asked));
        Assert.Equal("", desk.Now.Silenced);
        Assert.NotEqual(0, Ssh().Code);
        Assert.Single(Person.Asked);
        Assert.Equal("Git", desk.Now.Silenced);
        desk.AskAgain();
        Assert.Equal("", desk.Now.Silenced);
        Person.MayUse = Allowed.Once;
        Assert.Equal((0, "HERE\n"), Ssh());
        Assert.Equal((0, "HERE\n"), Ssh());
        Assert.Equal(3, Person.Asked.Count);
        Person.MayUse = Allowed.UntilLocked;
        Ssh();
        Ssh();
        Assert.Equal(4, Person.Asked.Count);
        Assert.Equal(2, desk.Uses.Count(use => use.Refused.Length > 0));
    }

    [Fact]
    public async Task In_a_folder_Git_is_somebody_else()
    {
        var site = Serve("git", "Hi there, mira! You are in.");
        Pc.Run("/usr/bin/git", site.Home, "init", "-q", "--bare", "-b", "main", "shop.git");
        var desk = await Opened("Private", "Client");
        await desk.Change(desk.Now.Pc with { Windows = true, Git = true, SignsWith = "Private" });
        File.SetUnixFileMode(Path.Combine(Ours, "ssh-link.exe"), UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
        Pc.Run(Pc.Git!, Folder, "config", "--global", "user.name", "Mira North");
        Pc.Run(Pc.Git!, Folder, "config", "--global", "user.email", "mira@example.com");
        site.Let(desk.PublicLine("Private"), desk.PublicLine("Client"));
        using (var visit = desk.Visit($"ssh://git@127.0.0.1:{site.Port}/shop.git"))
        {
            // The person says which of the two keys the site gets to see. It has no terminal, and it says whose key it is.
            Assert.Empty(Assert.IsType<NoKeyFits>(await visit.Trust(((FirstTime)await visit.Go(default)).Key, default)).Shown);
            var there = Assert.IsType<Arrived>(await visit.TryKey("Private", default)).Place;
            Assert.Equal((true, "mira"), (there.IsGit, there.Who));
        }
        Assert.Empty(Pc.Terminals);
        string client = Path.Combine(Folder, "code", "client"), other = Path.Combine(Folder, "code", "own");
        desk.Use(desk.Sites.First(known => known.Address == "127.0.0.1"), "Private", "mira");
        var place = Assert.Single(desk.Now.Places);
        Assert.Contains("email", Refused(() => desk.Change(place with { Folders = [new(client, "Mira at Client", "no address", "Client")] })), StringComparison.Ordinal);
        desk.Change(place with { Folders = [new(client, "Mira at Client", "mira@client.example", "Client")] });
        await desk.Settled;
        Assert.Equal("", desk.Now.Trouble);
        Assert.Single(desk.Now.Places);
        Assert.Equal([$"127.0.0.1 in {client}"], desk.Now.Keys.First(key => key.Name == "Client").Opens);
        Assert.All(desk.Now.Keys, key => Assert.True(key.Signs));

        Person.MaySign = Allowed.UntilLocked;
        string KeyOf(string name) => desk.Now.Keys.First(key => key.Name == name).Fingerprint;
        foreach (var (folder, name, key) in new[] { (client, "Mira at Client <mira@client.example>", "Client"), (other, "Mira North <mira@example.com>", "Private") })
        {
            int before = site.Log.Length;
            Directory.CreateDirectory(folder);
            var cloned = Pc.Run(Pc.Git!, folder, "clone", "-q", "git@127.0.0.1:shop.git", folder == client ? "." : "shop");
            Assert.True(cloned.Code == 0, cloned.Said);
            string at = folder == client ? folder : Path.Combine(folder, "shop");
            var committed = Pc.Run(Pc.Git!, at, "commit", "-q", "--allow-empty", "-m", "one");
            Assert.True(committed.Code == 0, committed.Said);
            string log = Pc.Run(Pc.Git!, at, "log", "-1", "--format=%an <%ae> %GF %G?").Said;
            Assert.Equal($"{name} {KeyOf(key)} G\n", log);
            var used = site.Log[before..].Split('\n').Where(line => line.Contains("Accepted publickey", StringComparison.Ordinal)).ToArray();
            Assert.NotEmpty(used);
            Assert.All(used, line => Assert.Contains(KeyOf(key), line, StringComparison.Ordinal));
        }

        // The account of the folder goes, comes back, and goes with its site.
        var with = desk.Now.Places[0];
        desk.Change(with with { Folders = [] });
        await desk.Settled;
        Assert.Equal("mira@example.com", Pc.Run(Pc.Git!, client, "config", "user.email").Said.Trim());
        desk.Change(with);
        await desk.Settled;
        Assert.Equal("mira@client.example", Pc.Run(Pc.Git!, client, "config", "user.email").Said.Trim());
        var back = desk.Remove(desk.Now.Places[0].Id);
        await desk.Settled;
        Assert.Empty(desk.Now.Places);
        Assert.Equal("mira@example.com", Pc.Run(Pc.Git!, client, "config", "user.email").Said.Trim());
        back();
        await desk.Settled;
        Assert.Equal(client, Assert.Single(desk.Now.Places[0].Folders).Folder);
        Assert.Equal("mira@client.example", Pc.Run(Pc.Git!, client, "config", "user.email").Said.Trim());
    }

    /// <summary>Nobody applies or withdraws a name by hand. The real ssh says what it would do with it.</summary>
    [Fact]
    public async Task The_name_of_a_server_and_its_public_file_come_and_go_with_it()
    {
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true });
        string[] Of(string name) => Pc.Run(Pc.Ssh!, Folder, "-G", name).Said.Split('\n');
        string[] Files() => [.. Directory.GetFiles(Path.Combine(Pc.SshFolder, "jsy-ssh-manager"), "*.pub").Select(File.ReadAllText)];
        Assert.DoesNotContain(Of("github.com"), line => line.StartsWith("identityagent", StringComparison.OrdinalIgnoreCase));
        desk.Use(desk.Sites.First(site => site.Address == "github.com"), "Home", "mira");
        await desk.Settled;
        Assert.Contains(Of("github.com"), line => line.StartsWith("identityagent", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("identitiesonly yes", Of("github.com"));
        string named = Assert.Single(Of("github.com"), line => line.StartsWith("identityfile ", StringComparison.Ordinal));
        // The file that ssh needs to find the key in the app lies there, and it is the public half.
        Assert.EndsWith(".pub", named, StringComparison.Ordinal);
        Assert.Equal(desk.PublicLine("Home").Split(' ')[1], Assert.Single(Files()).Split(' ')[1].Trim());

        var back = desk.Remove(desk.Now.Places[0].Id);
        await desk.Settled;
        Assert.DoesNotContain(Of("github.com"), line => line.StartsWith("identityagent", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(Files());
        back();
        await desk.Settled;
        Assert.Contains("identitiesonly yes", Of("github.com"));
        Assert.Single(Files());
    }

    /// <summary>The real ssh says each time what the name means to it, in Windows and in a Linux.</summary>
    [Fact]
    public async Task One_name_goes_out_of_one_place_and_stays_away_until_it_is_written_again()
    {
        HaveLinux("Ubuntu");
        string ssh = Path.Combine(Folder, "linux", "bin", "ssh");
        await File.WriteAllTextAsync(ssh, $"#!/bin/sh\n[ \"$1\" = -V ] && exec /usr/bin/ssh -V\nexec /usr/bin/unshare -rm /bin/sh -c '/usr/bin/mount --bind \"$0\" /root && /usr/bin/mount -t tmpfs none /etc/ssh && HOME=/root exec /usr/bin/ssh \"$@\"' '{LinuxHome}' \"$@\"\n");
        await File.WriteAllTextAsync(OwnConfig, "Host nas\n  HostName 198.51.100.4\n  User leo\n");
        var desk = await Opened("Home");
        foreach (var (who, name) in new[] { ("mira@203.0.113.20", "gate"), ("mira@203.0.113.21:2222", "nas"), ("mira@203.0.113.22", "behind") })
            using (var visit = desk.Visit(who)) visit.KeepForLater("Home", name);
        Place Of(string name) => desk.Now.Places.First(place => place.Name == name);
        desk.Change(Of("behind") with { Through = "gate" });
        await desk.Change(desk.Now.Pc with { Windows = true, Linux = [new("Ubuntu", true)] });
        await desk.Settled;
        string Asked(string name, string word) => Pc.Run(Pc.Ssh!, Folder, "-G", name).Said.Split('\n').First(line => line.StartsWith(word + " ", StringComparison.Ordinal))[(word.Length + 1)..];
        async Task<NameState> State(string name, string linux) => (await desk.LookAtName(Of(name), linux, default)).State;
        foreach (string linux in new[] { "", "Ubuntu" }) Assert.Equal("Written, and ssh finds mira@203.0.113.21:2222 with it", (await desk.LookAtName(Of("nas"), linux, default)).Words);

        // Without ours the name means what the person's own lines say. The address goes on working, and so does everything else.
        Assert.Equal(NameState.TakenBack, (await desk.SetName(Of("nas"), "", false)).State);
        Assert.Equal(("198.51.100.4", "leo"), (Asked("nas", "hostname"), Asked("nas", "user")));
        Assert.Equal("2222", Asked("203.0.113.21", "port"));
        Assert.Equal("203.0.113.20", Asked("gate", "hostname"));
        Assert.Equal(NameState.Written, await State("nas", "Ubuntu"));
        // A server behind this one still finds its way.
        await desk.SetName(Of("gate"), "", false);
        Assert.Equal("gate", Asked("gate", "hostname"));
        Assert.Equal("203.0.113.20", Asked(Asked("behind", "proxyjump"), "hostname"));

        // It stays away through other changes and the next start.
        desk.Change(Of("nas") with { Port = 2223 });
        await desk.Settled;
        await desk.DisposeAsync();
        desk = Start();
        Assert.True(await desk.Open(Typed()));
        await desk.Settled;
        Assert.Equal("leo", Asked("nas", "user"));
        Assert.Equal(NameState.TakenBack, await State("nas", ""));
        await desk.SetName(Of("nas"), "", true);
        Assert.Equal(("203.0.113.21", "2223"), (Asked("nas", "hostname"), Asked("nas", "port")));

        // Another program took our line out of the Linux. Nothing in the vault changed, and the name comes back all the same.
        string config = Path.Combine(LinuxHome, ".ssh", "config");
        await File.WriteAllTextAsync(config, "Host nas\n  HostName 198.51.100.4\n");
        Assert.Equal(NameState.Other, await State("nas", "Ubuntu"));
        Assert.Equal(NameState.Missing, await State("behind", "Ubuntu"));
        Assert.Equal(NameState.Written, (await desk.SetName(Of("nas"), "Ubuntu", true)).State);
        Assert.Equal(NameState.Written, await State("behind", "Ubuntu"));
        Assert.EndsWith("Host nas\n  HostName 198.51.100.4\n", await File.ReadAllTextAsync(config), StringComparison.Ordinal);
        Assert.Equal(NameState.TakenBack, (await desk.SetName(Of("nas"), "Ubuntu", false)).State);
        Assert.Equal(NameState.Written, await State("nas", ""));
    }

    /// <summary>The real Git makes the commit and says itself who signed it.</summary>
    [Fact]
    public async Task A_trial_shows_how_Git_signs_and_a_folder_decides_for_itself()
    {
        var desk = await Opened("Private", "Client");
        string client = Path.Combine(Folder, "code", "client"), other = Path.Combine(Folder, "code", "own");
        foreach (string folder in new[] { client, other }) Directory.CreateDirectory(folder);
        Assert.Contains("Switch it on", await Refused(() => desk.TrySigning("", default)), StringComparison.Ordinal);
        await desk.Change(desk.Now.Pc with { Windows = true, Git = true });
        File.SetUnixFileMode(Path.Combine(Ours, "ssh-link.exe"), UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
        Assert.Contains("Choose a key", await Refused(() => desk.TrySigning("", default)), StringComparison.Ordinal);
        desk.Use(desk.Sites.First(site => site.Address == "github.com"), "Private", "mira");
        var place = Assert.Single(desk.Now.Places);

        // Only the folder signs.
        desk.Change(place with { Folders = [new(client, "Mira at Client", "mira@client.example", "Client") { Signs = true }] });
        Assert.True(Assert.Single(desk.Now.Places).Folders[0].Signs);
        Assert.Equal(["Client"], desk.Now.Keys.Where(key => key.Signs).Select(key => key.Name));
        // A person who says no gets no signature, and nothing counts as proved.
        Assert.Contains("Git couldn't do it", await Refused(() => desk.TrySigning(client, default)), StringComparison.Ordinal);
        desk.AskAgain();
        Person.MaySign = Allowed.UntilLocked;
        Assert.Equal(new("Mira at Client", "mira@client.example", "Client"), await desk.TrySigning(client, default));
        Assert.Empty(Directory.GetFileSystemEntries(client));
        Assert.Contains("no account of its own", await Refused(() => desk.TrySigning(other, default)), StringComparison.Ordinal);
        Pc.Run(Pc.Git!, Folder, "config", "--global", "user.name", "Mira North");
        // Not every Git makes up an email address from the name of the PC, so this commit brings one.
        Assert.Equal("N", Signature(other, "-c", "user.email=mira@example.com"));

        // Everything signs except the folder.
        await desk.Change(desk.Now.Pc with { SignsWith = "Private" });
        Assert.Contains("your email address", await Refused(() => desk.TrySigning("", default)), StringComparison.Ordinal);
        Pc.Run(Pc.Git!, Folder, "config", "--global", "user.email", "mira@example.com");
        Assert.Equal("Private", (await desk.TrySigning("", default)).Key);
        desk.Change(desk.Now.Places[0] with { Folders = [new(client, "Mira at Client", "mira@client.example", "Client") { Signs = false }] });
        Assert.Equal(["Private"], desk.Now.Keys.Where(key => key.Signs).Select(key => key.Name));
        Assert.Contains("without a signature", await Refused(() => desk.TrySigning(client, default)), StringComparison.Ordinal);
        Assert.Equal(("N", "G"), (Signature(client), Signature(other)));
        // Without a word of its own it follows the rest.
        desk.Change(desk.Now.Places[0] with { Folders = [new(client, "Mira at Client", "mira@client.example", "Client")] });
        Assert.Equal("Client", (await desk.TrySigning(client, default)).Key);

        // A setting of the person can stand in the way, and only the trial shows it.
        Pc.Run(Pc.Git!, Folder, "config", "--global", "commit.gpgSign", "false");
        Assert.Contains("without a signature", await Refused(() => desk.TrySigning("", default)), StringComparison.Ordinal);
        Directory.Delete(client, true);
        Assert.Contains("isn't there", await Refused(() => desk.TrySigning(client, default)), StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(Path.GetTempPath(), "ssh-manager-trial-*"));

        // The choice is written down for this PC, and the next start knows it.
        desk.Change(desk.Now.Places[0] with { Folders = [new(client, "Mira at Client", "mira@client.example", "Client") { Signs = false }] });
        await desk.DisposeAsync();
        var next = Start();
        using (var typed = Typed()) Assert.True(await next.Open(typed));
        Assert.False(Assert.Single(next.Now.Places).Folders[0].Signs);

        string Signature(string folder, params string[] more)
        {
            string at = Path.Combine(folder, "shop" + Guid.NewGuid().ToString("N"));
            Pc.Run(Pc.Git!, at, "init", "-q");
            var made = Pc.Run(Pc.Git!, at, [.. more, "commit", "-q", "--allow-empty", "-m", "one"]);
            Assert.True(made.Code == 0, made.Said);
            return Pc.Run(Pc.Git!, at, "log", "-1", "--format=%G?").Said.Trim();
        }
    }

    [Fact]
    public async Task What_the_switches_write_is_said_before_anybody_presses_one()
    {
        HaveLinux("Ubuntu");
        var desk = await Opened("Private");
        var all = desk.WhatChanges;
        Assert.Equal(["Git", "Linux", "Windows"], all.Select(one => one.For).Distinct().Order());
        await desk.Change(desk.Now.Pc with { Windows = true, Git = true, SignsWith = "Private" });
        // Every setting of Git that is there now was named before.
        string git = all.Single(one => one.For == "Git").Words;
        foreach (string line in File.ReadAllLines(Path.Combine(Pc.Home, ".gitconfig")).Where(line => line.StartsWith('\t')))
            Assert.Contains(line.Split('=')[0].Trim(), git, StringComparison.OrdinalIgnoreCase);
        var there = all.Where(one => one.For == "Windows").ToArray();
        Assert.Contains(File.ReadAllLines(there[0].File)[0], there[0].Words, StringComparison.Ordinal);
        Assert.True(Directory.Exists(there[1].File));
    }

    [Fact]
    public async Task The_starter_is_kept_only_while_the_app_starts_with_Windows()
    {
        var desk = await Opened();
        Assert.Null(await desk.DriveAtSignIn());
        Pc.AppDrive = ("E:", DriveKind.Removable);
        Assert.Equal(("E:", DriveKind.Removable), await desk.DriveAtSignIn());
        await desk.Change(desk.Now.Pc with { StartsWithWindows = true, WaitsForDrive = true });
        Assert.True(Pc.Starts && Pc.Waits);
        // The next start writes it anew, because the drive may have another letter.
        await desk.DisposeAsync();
        Pc.StartWithWindows(false);
        desk = Start();
        await desk.Settled;
        Assert.True(Pc.Starts && Pc.Waits);
        await desk.Change(desk.Now.Pc with { StartsWithWindows = false, WaitsForDrive = false });
        Assert.False(Pc.Starts || Pc.Waits);
    }

    [Fact]
    public async Task A_locked_vault_says_which_drive_is_away_and_goes_on_when_it_comes()
    {
        var desk = await Opened();
        string stick = Directory.CreateDirectory(Pc.Stick).FullName, there = Path.Combine(stick, "On a stick.jsyvault"), aside = stick + "-aside";
        desk.Lock();
        await desk.Settled;
        File.Copy(desk.Now.Vault!.Path, there);
        desk.Choose(there);
        await desk.Settled;
        Assert.Equal((VaultFile.Fine, ""), (desk.Now.Vault!.File, desk.Now.Vault.Away));
        Directory.Move(stick, aside);
        desk.Tick();
        Assert.Equal((VaultFile.Missing, "E:"), (desk.Now.Vault!.File, desk.Now.Vault.Away));
        Directory.Move(aside, stick);
        desk.Tick();
        Assert.Equal((VaultFile.Fine, ""), (desk.Now.Vault!.File, desk.Now.Vault.Away));
        Assert.True(await desk.Open(Typed()));
    }

    [Fact]
    public async Task A_folder_changes_between_SSH_and_HTTPS_and_nothing_else_in_it_does()
    {
        string At(string name, params (string Remote, string Address)[] remotes)
        {
            string at = Path.Combine(Folder, "code", name);
            Directory.CreateDirectory(at);
            Pc.Run(Pc.Git!, at, "init", "-q");
            foreach (var (remote, address) in remotes) Pc.Run(Pc.Git!, at, "remote", "add", remote, address);
            return at;
        }
        string Of(string at) => File.ReadAllText(Path.Combine(at, ".git", "config"));
        const string login = "mira:s3cret@";
        string notes = At("notes", ("origin", $"https://{login}github.com/mira/notes.git"), ("upstream", "https://github.com/other/notes.git"), ("mirror", "https://git.example/mira/notes.git"));
        string shop = At("shop", ("origin", "git@github.com:mira/shop.git")), client = At("client/site", ("origin", "https://github.com/client/site.git")), empty = At("empty");
        var desk = await Opened("Home", "Work");
        desk.Use(desk.Sites[0], "Home", "mira");
        await desk.Settled;
        Place Site() => desk.Now.Places.Single(place => place.IsGit);
        Assert.Empty(await desk.FoldersOf(Site()));
        // A folder inside leads to its repository.
        string inside = Path.Combine(notes, "docs");
        Directory.CreateDirectory(inside);
        var way = await desk.AddFolder(inside, Site());
        Assert.Equal((notes, false, "Home", true, ""), (way.Folder, way.IsSsh, way.Key, way.LosesLogin, way.WhyFixed));
        Assert.Equal(["remote.origin.url", "remote.upstream.url"], way.Addresses.Select(one => one.Name));
        Assert.DoesNotContain("s3cret", string.Join(' ', way.Addresses), StringComparison.Ordinal);
        await desk.AddFolder(shop, Site());
        Assert.Equal([notes, shop], (await desk.FoldersOf(Site())).Select(one => one.Folder));
        foreach (string wrong in new[] { empty, Folder, Path.Combine(Folder, "nowhere") }) await Assert.ThrowsAsync<DeskProblem>(() => desk.AddFolder(wrong, Site()));
        Assert.Equal(2, (await desk.FoldersOf(Site())).Length);

        string before = Of(notes);
        await desk.ChangeWay(Site(), way, true);
        Assert.Equal(before.Replace($"https://{login}github.com/", "git@github.com:", StringComparison.Ordinal).Replace("https://github.com/", "git@github.com:", StringComparison.Ordinal), Of(notes));
        // What the person saw is not there any more.
        await Assert.ThrowsAsync<DeskProblem>(() => desk.ChangeWay(Site(), way, true));
        way = (await desk.FoldersOf(Site())).Single(one => one.Folder == notes);
        Assert.Equal((true, false), (way.IsSsh, way.LosesLogin));
        await desk.ChangeWay(Site(), way, false);
        Assert.Equal(before.Replace(login, "", StringComparison.Ordinal), Of(notes));

        // With an account of its own our setting leads HTTPS to ssh, so a choice would do nothing.
        desk.Change(Site() with { Folders = [new(Path.Combine(Folder, "code", "client"), "Mira North", "mira@client.example", "Work")] });
        await desk.Change(desk.Now.Pc with { Git = true });
        way = await desk.AddFolder(client, Site());
        Assert.Equal((true, "Work"), (way.IsSsh, way.Key));
        Assert.NotEqual("", way.WhyFixed);
        await Assert.ThrowsAsync<DeskProblem>(() => desk.ChangeWay(Site(), way, false));
        // A drive that is away says nothing, and its folder comes back with it.
        Directory.Move(shop, shop + "-away");
        Assert.Equal(2, (await desk.FoldersOf(Site())).Length);
        Directory.Move(shop + "-away", shop);
        Assert.Equal(3, (await desk.FoldersOf(Site())).Length);
    }

    /// <summary>What the person agrees to is what stands in the files afterwards, and nothing is there before.</summary>
    [Fact]
    public async Task The_lines_that_are_shown_are_the_lines_that_are_written()
    {
        HaveLinux("Ubuntu");
        string git = Path.Combine(Pc.Home, ".gitconfig");
        Pc.Run(Pc.Git!, Folder, "config", "--global", "commit.gpgSign", "false");
        byte[] before = await File.ReadAllBytesAsync(git);
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { SignsWith = "Home" });
        var windows = await desk.LinesFor("Windows");
        var lines = await desk.LinesFor("Git");
        var linux = await desk.LinesFor("Ubuntu");
        Assert.Equal(before, await File.ReadAllBytesAsync(git));
        Assert.False(File.Exists(OwnConfig));
        Assert.Empty(Pc.Ran);
        Assert.Equal([("commit.gpgSign", "false")], lines.Replaced);
        Assert.Equal(git, Assert.Single(lines.Files).File);
        await desk.Change(desk.Now.Pc with { Git = true });
        Assert.Equal(lines.Files[0].Lines.Order(), Pc.Run(Pc.Git!, Folder, "config", "--global", "--list").Said.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => Assert.Single(lines.Files[0].Lines, one => one.Replace(" = ", "=", StringComparison.Ordinal).Equals(line, StringComparison.OrdinalIgnoreCase))).Order());
        // Our own values are nobody's loss.
        Assert.Empty((await desk.LinesFor("Git")).Replaced);
        await desk.Change(desk.Now.Pc with { Windows = true, Linux = [new("Ubuntu", true)] });
        Assert.Equal(Assert.Single(windows.Files[0].Lines), (await File.ReadAllLinesAsync(windows.Files[0].File))[0]);
        Assert.True(Directory.Exists(windows.Files[1].File));
        string In(string file) => Path.Combine(LinuxHome, file["~/".Length..]);
        Assert.Equal(Assert.Single(linux.Files[0].Lines), (await File.ReadAllLinesAsync(In(linux.Files[0].File)))[0]);
        Assert.True(Directory.Exists(In(linux.Files[1].File)) && Directory.Exists(In(linux.Files[3].File)));
        Assert.Equal(linux.Files[2].Lines, (await File.ReadAllLinesAsync(In(linux.Files[2].File))).TakeLast(2).Select(line => line.Trim().Replace(LinuxHome, "~", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Git_uses_the_keys_while_the_terminals_do_not()
    {
        var site = Serve("git", "Hi there, mira! You are in.");
        Pc.Run("/usr/bin/git", site.Home, "init", "-q", "--bare", "-b", "main", "shop.git");
        var desk = await Opened("Home");
        site.Let(desk.PublicLine("Home"));
        await desk.Change(desk.Now.Pc with { Git = true });
        using (var visit = desk.Visit($"ssh://git@127.0.0.1:{site.Port}/shop.git")) await visit.Trust(((FirstTime)await visit.Go(default)).Key, default);
        await desk.Settled;
        Assert.False(File.Exists(OwnConfig));
        // Linux needs the right to run it, and Windows knows none.
        File.SetUnixFileMode(Path.Combine(Ours, "ssh-link.exe"), UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
        var cloned = Pc.Run(Pc.Git!, Path.Combine(Folder, "w"), "clone", "-q", "git@127.0.0.1:shop.git");
        Assert.True(cloned.Code == 0, cloned.Said);
        // The usual ssh knows nothing of the site.
        Assert.NotEqual(0, Pc.Run(Pc.Ssh!, Folder, "-o", "BatchMode=yes", "git@127.0.0.1").Code);
    }

    // ---- Linux

    [Fact]
    public async Task A_Linux_gets_the_servers_follows_the_vault_and_is_left_as_it_was()
    {
        HaveLinux("Ubuntu");
        var desk = await Opened("Home");
        Assert.Equal([new LinuxNow("Ubuntu", false)], desk.Now.Pc.Linux);
        Assert.Empty(Pc.Ran);
        await desk.Change(desk.Now.Pc with { Linux = [new("Ubuntu", true)] });
        Assert.Equal(["Ubuntu"], desk.Now.WorksIn);
        string config = Path.Combine(LinuxHome, ".ssh", "jsy-ssh-manager", "config");
        Assert.True(File.Exists(config));
        // A change that a Linux doesn't need to know starts nothing there.
        int before = Pc.Ran.Count;
        desk.Change(desk.Now.Keys[0] with { AsksEachTime = false });
        await desk.Settled;
        Assert.Equal(before, Pc.Ran.Count);
        await desk.DisposeAsync();
        desk = Start();
        await desk.Settled;
        Assert.True(await desk.Open(Typed()));
        await desk.Settled;
        Assert.Equal(before, Pc.Ran.Count);
        await desk.Change(desk.Now.Pc with { Linux = [new("Ubuntu", false)] });
        Assert.False(File.Exists(config));
        Assert.Empty(desk.Now.WorksIn);
    }

    /// <summary>Windows needs no Git for this. Each answer of the Linux becomes the right words.</summary>
    [Fact]
    public async Task A_trial_in_a_Linux_says_how_its_own_Git_signs()
    {
        HaveLinux("Ubuntu");
        var desk = await Opened("Home", "Work");
        Assert.Contains("Switch it on first", await Refused(() => desk.TrySigning("", default, "Ubuntu")), StringComparison.Ordinal);
        await desk.Change(desk.Now.Pc with { Linux = [new("Ubuntu", true)] });
        Assert.Contains("Choose a key", await Refused(() => desk.TrySigning("", default, "Ubuntu")), StringComparison.Ordinal);
        await desk.Change(desk.Now.Pc with { SignsWith = "Home" });
        string Print(string name) => desk.Now.Keys.Single(key => key.Name == name).Fingerprint;
        string said = $"made\nG\n{Print("Home")}\nMira North\nmira@example.com\n";
        int code = 0;
        var works = Pc.Linux;
        Pc.Linux = (who, script) => Encoding.UTF8.GetString(script).Contains("A trial of SSH Manager", StringComparison.Ordinal) ? (code, Encoding.UTF8.GetBytes(said)) : works(who, script);
        Assert.Equal(new("Mira North", "mira@example.com", "Home"), await desk.TrySigning("", default, "Ubuntu"));
        foreach (var (answer, words) in new[] { ($"made\nG\n{Print("Work")}\nMira\nm@example.com\n", "another key: Work"), ("made\nN\n\nMira\nm@example.com\n", "without a signature"), ($"made\nU\n{Print("Home")}\nMira\nm@example.com\n", "count the signature as yours"),
            ("none\n", "isn't installed in Ubuntu"), ("nobody\n", "your email address"), ("old\n", "2.34"), ("failed\nerror: no key\n", "error: no key") })
        {
            said = answer;
            Assert.Contains(words, await Refused(() => desk.TrySigning("", default, "Ubuntu")), StringComparison.Ordinal);
        }
        code = 1;
        Assert.NotEmpty(await Refused(() => desk.TrySigning("", default, "Ubuntu")));
    }

    /// <summary>Whoever chooses the key for commits expects it everywhere at once, not only after some other change.</summary>
    [Fact]
    public async Task A_Linux_follows_when_another_key_or_none_signs_the_commits()
    {
        HaveLinux("Ubuntu");
        var desk = await Opened("Home", "Work");
        await desk.Change(desk.Now.Pc with { Windows = true, Linux = [new("Ubuntu", true)] });
        string git = Path.Combine(LinuxHome, ".ssh", "jsy-ssh-manager", "git"), allowed = Path.Combine(LinuxHome, ".ssh", "jsy-ssh-manager", "allowed_signers");
        string KeyOf(string name) => desk.PublicLine(name).Split(' ')[1];
        Assert.False(File.Exists(git));
        foreach (string name in new[] { "Home", "Work" })
        {
            await desk.Change(desk.Now.Pc with { SignsWith = name });
            await desk.Settled;
            Assert.Contains("gpgSign = true", await File.ReadAllTextAsync(git, TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.Contains(KeyOf(name), await File.ReadAllTextAsync(allowed, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }
        // What only this PC needs to know starts nothing there.
        int before = Pc.Ran.Count;
        await desk.Change(desk.Now.Pc with { LockAfter = 5 });
        await desk.Settled;
        Assert.Equal(before, Pc.Ran.Count);
        await desk.Change(desk.Now.Pc with { SignsWith = "" });
        await desk.Settled;
        Assert.False(File.Exists(git) && (await File.ReadAllTextAsync(git, TestContext.Current.CancellationToken)).Contains("gpgSign = true", StringComparison.Ordinal));
        Assert.Equal("", desk.Now.Trouble);
    }

    /// <summary>A real ssh-agent stands for the one of Windows. Both speak the same language.</summary>
    [Fact]
    public async Task Only_keys_of_the_vault_go_out_of_the_agent_of_Windows()
    {
        var desk = await Opened("Private", "Client");
        Assert.Equal(WindowsAgentNow.Empty, await desk.LookIntoWindowsAgent());
        Assert.Equal(WindowsAgentNow.Empty, await desk.TakeOutOfWindowsAgent(["Private"]));

        string address = Path.Combine(Folder, "windows.sock"), files = Directory.CreateDirectory(Path.Combine(Folder, "old")).FullName;
        using var agent = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ssh-agent", ["-D", "-a", address]) { RedirectStandardOutput = true })!;
        try
        {
            for (int i = 0; i < 100 && !File.Exists(address); i++) await Task.Delay(50, TestContext.Current.CancellationToken);
            void Give(string path, byte[]? content = null)
            {
                if (content is not null) File.WriteAllBytes(path, content);
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                var (code, said) = Pc.Run("env", files, "SSH_AUTH_SOCK=" + address, "ssh-add", path);
                Assert.True(code == 0, said);
            }
            foreach (var key in desk.Now.Keys)
                Give(Path.Combine(files, (await desk.WriteFiles(key, new(files, Name: key.Name), null, Typed()))!.Value[0]));
            using PrivateKey strange = PrivateKey.NewEd25519(), half = PrivateKey.NewEd25519();
            using (var file = KeyFile.Write(strange, "old laptop", null)) Give(Path.Combine(files, "strange"), file.Bytes.ToArray());
            using (var file = KeyFile.Write(half, "half", null)) Give(Path.Combine(files, "half"), file.Bytes.ToArray());
            // The vault knows only the public half of this one, so nothing could bring the key back.
            string name = Path.Combine(files, "Half.pub");
            await File.WriteAllTextAsync(name, half.Public.Line("Half"), TestContext.Current.CancellationToken);
            await desk.TakeIn([.. (await desk.Look([name])).Select(thing => thing.Id)], new Dictionary<string, Secret>());
            Assert.True(desk.Now.Keys.Single(key => key.Name == "Half").IsPublicOnly);

            Pc.AgentOfWindows = address;
            var holds = await desk.LookIntoWindowsAgent();
            Assert.Equal(["Client", "Private"], holds.Ours.Order(StringComparer.Ordinal));
            Assert.Equal(["half", "old laptop"], holds.Others.Order(StringComparer.Ordinal));
            // One wrong name, and nothing goes.
            Assert.Contains("only the public half", await Refused(() => desk.TakeOutOfWindowsAgent(["Private", "Half"])), StringComparison.Ordinal);
            Assert.Equal(2, (await desk.LookIntoWindowsAgent()).Ours.Length);

            holds = await desk.TakeOutOfWindowsAgent(["Private"]);
            Assert.Equal(["Client"], holds.Ours);
            Assert.Equal(2, holds.Others.Length);
            Assert.Equal(["Client", "Half", "Private"], desk.Now.Keys.Select(key => key.Name).Order(StringComparer.Ordinal));
            Assert.True(await desk.Try(desk.Now.Keys.Single(key => key.Name == "Private"), null));

            // While the vault is locked nobody learns here which of them it has.
            desk.Lock();
            holds = await desk.LookIntoWindowsAgent();
            Assert.Equal((0, 3), (holds.Ours.Length, holds.Others.Length));
        }
        finally
        {
            agent.Kill();
            await agent.WaitForExitAsync(CancellationToken.None);
        }
        // It hangs or is gone in the middle: no false word, and the vault is as it was.
        Assert.True(await desk.Open(Typed()));
        string silent = Path.Combine(Folder, "silent.sock");
        using var door = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
        door.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(silent));
        door.Listen();
        Pc.AgentOfWindows = silent;
        Assert.Contains("doesn't answer", await Refused(() => desk.TakeOutOfWindowsAgent(["Client"])), StringComparison.Ordinal);
        Assert.Equal(3, desk.Now.Keys.Length);
    }

    [Fact]
    public async Task Running_as_administrator_is_said_with_and_without_a_vault()
    {
        Pc.IsRaised = true;
        Assert.True(Start().Now.IsRaised);
        var desk = await Opened("Home");
        Assert.True(desk.Now.IsRaised);
        desk.Lock();
        Assert.True(desk.Now.IsRaised);
    }

    [Theory]
    [InlineData(false, true, LinuxNeeds.Systemd)]
    [InlineData(true, false, LinuxNeeds.Ssh)]
    public async Task A_Linux_that_lacks_something_says_what_and_is_looked_at_again(bool hasSystemd, bool hasSsh, LinuxNeeds needs)
    {
        HaveLinux("Debian", hasSystemd, hasSsh);
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true, Linux = [new("Debian", true)] });
        var there = Assert.Single(desk.Now.Pc.Linux);
        Assert.Equal((false, needs, true), (there.IsOn, there.Needs, desk.Now.Pc.Windows));
        Assert.NotEqual("", there.WhyNot);
        int before = Pc.Ran.Count;
        await desk.Change(desk.Now.Pc with { LockAfter = 60 });
        Assert.Equal(before, Pc.Ran.Count);
        await desk.LookAt("Debian");
        Assert.Equal(needs, desk.Now.Pc.Linux[0].Needs);
        HaveLinux("Debian");
        await desk.LookAt("Debian");
        Assert.Equal(new LinuxNow("Debian", false), desk.Now.Pc.Linux[0]);
    }
}
