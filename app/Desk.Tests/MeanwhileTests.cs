using System.Diagnostics;

namespace SshManager.Window.Tests;

/// <summary>What the tests share in which something comes in between.</summary>
public abstract class MeanwhileTest : DeskTest
{
    private protected static readonly TimeSpan Soon = TimeSpan.FromSeconds(20);
    private protected string Ours => Path.Combine(Pc.SshFolder, "jsy-ssh-manager");
    private protected string Stick => Directory.CreateDirectory(Pc.Stick).FullName;
    private protected string LinuxConfig => Path.Combine(LinuxHome, ".ssh", "jsy-ssh-manager", "config");
    private protected string? Git(string name) => Pc.Run(Pc.Git!, Folder, "config", "--global", "--get", name) is { Code: 0 } said ? said.Said.TrimEnd('\n') : null;

    private protected async Task<RealDesk> Opened(params string[] keys)
    {
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        foreach (string key in keys) await desk.MakeKey(key, KeyKind.Usual, null);
        return desk;
    }

    private protected static GitSite Site(RealDesk desk, string name) => desk.Sites.First(site => site.Name == name);

    /// <summary>What ssh knows, without the name of the pipe, which is another one at each start.</summary>
    private protected static string Pipe(string config) => File.ReadAllLines(config).First(line => line.Contains("IdentityAgent", StringComparison.Ordinal));
    private protected static string Hosts(string config) => string.Join('\n', File.ReadAllLines(config).Where(line => !line.Contains("IdentityAgent", StringComparison.Ordinal)));
}

/// <summary>Something comes in between: a lock, a switch, another vault, a drive or a Linux that doesn't answer. What the desk says then has to be true, and nothing of the person may get lost.</summary>
public sealed class MeanwhileTests : MeanwhileTest
{
    [Fact]
    public async Task Somebody_who_signs_in_another_way_keeps_their_settings_of_Git()
    {
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Git = true, SignsWith = "Home" });
        await desk.Change(desk.Now.Pc with { SignsWith = "" });
        Assert.Null(Git("commit.gpgSign"));
        Pc.Run(Pc.Git!, Folder, "config", "--global", "commit.gpgSign", "true");
        Pc.Run(Pc.Git!, Folder, "config", "--global", "gpg.format", "x509");
        await desk.DisposeAsync();
        desk = Start();
        await desk.Settled;
        await desk.Open(Typed());
        desk.Use(Site(desk, "GitHub"), "Home", "mira");
        await desk.Settled;
        Assert.Equal(("true", "x509"), (Git("commit.gpgSign"), Git("gpg.format")));
        await desk.Change(desk.Now.Pc with { Git = false });
        Assert.Equal(("true", "x509", null), (Git("commit.gpgSign"), Git("gpg.format"), Git("core.sshCommand")));
    }

    [Fact]
    public async Task A_backup_that_somebody_works_in_gets_backups_of_its_own()
    {
        var desk = await Opened("Home");
        await desk.BackUp(Stick, true);
        string opened = desk.Backups[0].Path;
        desk.Choose(opened);
        Assert.True(await desk.Open(Typed()));
        // The open file isn't one that could replace itself.
        Assert.Empty(desk.Backups);
        Assert.Null(desk.Now.Vault!.Backup);
        string path = Path.Combine(Pc.SshFolder, "id_own");
        using (var key = PrivateKey.NewEd25519())
        using (var file = KeyFile.Write(key, "", null)) await File.WriteAllBytesAsync(path, file.Bytes.ToArray());
        await desk.TakeIn([(await desk.Look(null))[0].Id], new Dictionary<string, Secret>());
        await Refused(() => desk.PutAway(desk.Now.Keys.First(key => key.LiesAt.Length > 0)));
        Assert.True(File.Exists(path));
        await Task.Delay(TimeSpan.FromSeconds(3.2), TestContext.Current.CancellationToken);
        desk.Tick();
        await desk.Settled;
        Assert.NotEqual(opened, Assert.Single(desk.Backups).Path);
        Assert.All(desk.Now.Keys, key => Assert.True(key.IsInBackup));
        await desk.PutAway(desk.Now.Keys.First(key => key.LiesAt.Length > 0));
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(opened));
    }

    /// <param name="during">What the Linux is doing when the person switches it off: 2 is the second look at it, 3 writes the files.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_Linux_that_is_switched_off_while_it_is_connected_keeps_nothing(int during)
    {
        HaveLinux("Ubuntu");
        var desk = await Opened("Home");
        var works = Pc.Linux;
        using ManualResetEventSlim begun = new(), goesOn = new();
        int runs = 0;
        Pc.Linux = (name, script) =>
        {
            if (Interlocked.Increment(ref runs) == during) { begun.Set(); goesOn.Wait(Soon); }
            return works(name, script);
        };
        var on = desk.Change(desk.Now.Pc with { Windows = true, Linux = [new("Ubuntu", true)] });
        Assert.True(await Task.Run(() => begun.Wait(Soon), TestContext.Current.CancellationToken));
        var off = desk.Change(desk.Now.Pc with { Linux = [new("Ubuntu", false)] });
        for (int i = 0; i < 100 && desk.Now.Pc.Linux[0].IsOn; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(desk.Now.Pc.Linux[0].IsOn);
        goesOn.Set();
        await Task.WhenAll(on, off).WaitAsync(Soon);
        await desk.Settled;
        Assert.False(File.Exists(LinuxConfig));
        Assert.Equal(["Windows"], desk.Now.WorksIn);
        Assert.Equal("", desk.Now.Trouble);
    }

    [Fact]
    public async Task A_Linux_that_does_not_answer_delays_no_login_and_is_asked_once()
    {
        HaveLinux("Ubuntu");
        var server = Serve("mira");
        var desk = await Opened("Home");
        server.Let(desk.PublicLine("Home"));
        await desk.Change(desk.Now.Pc with { Windows = true, Linux = [new("Ubuntu", true)] });
        Pc.LinuxHangs = true;
        int before = Pc.Ran.Count;
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}"))
        {
            var key = ((FirstTime)await visit.Go(default)).Key;
            Assert.IsType<Arrived>(await visit.Trust(key, default).WaitAsync(Soon));
        }
        Assert.Single(Pc.Terminals);
        foreach (string name in new[] { "one", "two", "three", "four" })
        {
            desk.Change(desk.Now.Places[0] with { Name = name });
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
        await desk.DisposeAsync().AsTask().WaitAsync(Soon);
        Assert.InRange(Pc.Ran.Count - before, 1, 2);
        Pc.LinuxHangs = false;
        desk = Start();
        await desk.Settled;
        Assert.Contains("Host four", await File.ReadAllTextAsync(LinuxConfig, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    /// <summary>One look is on its way, and only one more waits behind it. Ten changes would otherwise hold that Linux for ten minutes.</summary>
    [Fact]
    public async Task Many_changes_ask_a_Linux_that_does_not_answer_only_once_more()
    {
        HaveLinux("Ubuntu");
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true, Linux = [new("Ubuntu", true)] });
        (Pc.LinuxHangs, desk.LinuxPatience) = (true, TimeSpan.FromSeconds(2));
        int before = Pc.Ran.Count;
        foreach (string name in new[] { "GitHub", "GitLab", "Bitbucket", "Codeberg" })
        {
            desk.Use(Site(desk, name), "Home", "mira");
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
        await desk.Settled.WaitAsync(Soon);
        Assert.Equal(2, Pc.Ran.Count - before);
        Assert.NotEqual("", desk.Now.Trouble);
    }

    [Fact]
    public async Task A_vault_whose_file_is_gone_shows_nothing_of_another_one()
    {
        var desk = await Opened("Home");
        string first = desk.Now.Vault!.Path;
        await desk.Change(desk.Now.Pc with { Windows = true });
        desk.Use(Site(desk, "GitHub"), "Home", "mira");
        await desk.BackUp(Stick, true);
        string second = desk.FreePath("Second");
        await desk.Create(second, Typed());
        await desk.MakeKey("Other", KeyKind.Usual, null);
        desk.Use(Site(desk, "GitLab"), "Other", "mira");
        await desk.Settled;
        // Without the copy from before the last save, because the app opens that when the vault is gone.
        File.Delete(first + ".previous");
        File.Move(first, first + ".away");
        desk.Choose(first);
        await desk.Settled;
        Assert.Equal((VaultFile.Missing, Stick), (desk.Now.Vault!.File, desk.Now.Vault.Backup?.Folder));
        string config = await File.ReadAllTextAsync(Path.Combine(Ours, "config"), TestContext.Current.CancellationToken);
        Assert.Contains("github.com", config, StringComparison.Ordinal);
        Assert.DoesNotContain("gitlab.com", config, StringComparison.Ordinal);
        // The second one has no backup, and nobody may believe that it has the one of the first.
        File.Delete(second + ".previous");
        File.Move(second, second + ".away");
        desk.Choose(second);
        Assert.Equal((VaultFile.Missing, null), (desk.Now.Vault!.File, desk.Now.Vault.Backup));
        // A file that nobody has opened here belongs to no vault that is known.
        await desk.Settled;
        string last = Hosts(Path.Combine(Ours, "config"));
        desk.Choose(Path.Combine(Folder, "strange.sshvault"));
        await desk.Settled;
        // What nobody knows yet is no empty vault. ssh keeps what it has until somebody opens this one.
        Assert.Equal(last, Hosts(Path.Combine(Ours, "config")));
        Assert.Contains("gitlab.com", last, StringComparison.Ordinal);
        Assert.Equal((VaultFile.Missing, null), (desk.Now.Vault!.File, desk.Now.Vault.Backup));
        File.Move(first + ".away", first);
        desk.Choose(first);
        Assert.True(await desk.Open(Typed()));
        Assert.Equal(["Home"], desk.Now.Keys.Select(key => key.Name));
    }

    /// <summary>The lock comes at every moment of a new password. Whatever the person reads, one password opens the vault, and it is the one that they were told.</summary>
    [Fact]
    public async Task After_a_lock_the_words_about_a_new_password_are_true()
    {
        var desk = await Opened("Home");
        string now = Words;
        for (int round = 0; round < 10; round++)
        {
            string next = "another river on paper " + round;
            string said = "";
            bool withCode = round % 2 == 1;
            var change = Task.Run(async () =>
            {
                try
                {
                    var (isRight, code) = await desk.ChangePassword(Typed(now), Typed(next), withCode);
                    Assert.True(isRight);
                    if (code is not null) desk.DropCode(code);
                }
                catch (DeskProblem problem) { said = problem.Message; }
            }, TestContext.Current.CancellationToken);
            await Task.Delay(150 * round, TestContext.Current.CancellationToken);
            desk.Lock();
            await change.WaitAsync(Soon);
            bool counts = !said.Contains("Nothing was changed", StringComparison.Ordinal);
            Assert.True(await desk.Open(Typed(counts ? next : now)), $"Round {round}: {said}");
            if (said.Contains("no recovery code", StringComparison.Ordinal)) Assert.Null(desk.Now.Vault!.Code);
            if (counts) now = next;
        }
        Assert.Equal(["Home"], desk.Now.Keys.Select(key => key.Name));
    }

    [Fact]
    public async Task The_question_for_a_passphrase_ends_with_the_lock()
    {
        string path = Path.Combine(Pc.SshFolder, "id_work");
        using (var key = PrivateKey.NewEd25519())
        using (var phrase = Typed("a passphrase"))
        using (var file = KeyFile.Write(key, "", phrase)) await File.WriteAllBytesAsync(path, file.Bytes.ToArray());
        var desk = await Opened();
        await desk.TakeIn([(await desk.Look(null))[0].Id], new Dictionary<string, Secret>());
        await desk.BackUp(Stick, false);
        Person.Hesitates = new();
        var goes = desk.PutAway(desk.Now.Keys[0]);
        for (int i = 0; i < 100 && Person.Asked.IsEmpty; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        desk.Lock();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => goes.WaitAsync(Soon));
        Assert.True(File.Exists(path));
        // The next question isn't held up by one that nobody sees any more.
        (Person.Hesitates, Person.Phrase) = (null, ("a passphrase", false));
        Assert.True(await desk.Open(Typed()));
        await desk.PutAway(desk.Now.Keys[0]).WaitAsync(Soon);
        Assert.False(File.Exists(path));
    }

    /// <summary>Another program holds the settings of this PC at the start. Whatever the person does until they can be read, nothing of them gets lost, and ssh keeps its servers.</summary>
    /// <param name="does">What an impatient person does on the page that says it.</param>
    [Theory]
    [InlineData("waits")]
    [InlineData("chooses")]
    [InlineData("opens")]
    [InlineData("opens and locks")]
    [InlineData("removes a site")]
    [InlineData("removes a site and takes that back")]
    public async Task Settings_that_can_be_read_only_later_are_all_there_then(string does)
    {
        var desk = await Opened("Home", "Work");
        string path = desk.Now.Vault!.Path, settings = Directory.GetFiles(Pc.DataFolder, "pc-*.json").Single(), config = Path.Combine(Ours, "config"), clients = Path.Combine(Folder, "Clients");
        await desk.Change(desk.Now.Pc with { Windows = true, LockAfter = 60 });
        desk.Use(Site(desk, "GitHub"), "Home", "mira");
        desk.Use(Site(desk, "GitLab"), "Home", "mira");
        desk.Change(desk.Now.Places.Single(place => place.Name == "GitHub") with { Folders = [new(clients, "Mira", "mira@example.com", "Work")] });
        await desk.BackUp(Stick, false);
        await desk.Settled;
        await desk.DisposeAsync();
        string before = await File.ReadAllTextAsync(settings, TestContext.Current.CancellationToken), servers = Hosts(config);
        Assert.Contains("github.com", servers, StringComparison.Ordinal);
        Action back = () => { };
        File.SetUnixFileMode(settings, UnixFileMode.None);
        try
        {
            desk = Start();
            Assert.Equal((settings, true, false), (desk.Now.Unread, desk.Now.Vault is null, desk.Now.IsForgetful));
            await Refused(() => desk.Change(desk.Now.Pc with { LockAfter = 0 }));
            if (does != "waits") desk.Choose(path);
            if (does is not ("waits" or "chooses"))
            {
                Assert.True(await desk.Open(Typed()));
                var site = desk.Now.Places.Single(place => place.Name == "GitHub");
                // The app doesn't know the folders now, so nobody can say which accounts are to stay.
                Assert.Contains("Nothing was changed", Refused(() => desk.Change(site with { Folders = [] })), StringComparison.Ordinal);
                if (does == "opens and locks")
                {
                    desk.Use(Site(desk, "Codeberg"), "Home", "mira");
                    desk.Lock();
                }
                if (does.StartsWith("removes", StringComparison.Ordinal)) back = desk.Remove(site.Id);
                if (does.EndsWith("back", StringComparison.Ordinal)) back();
            }
            desk.Tick();
            Assert.Equal(settings, desk.Now.Unread);
            await desk.Settled;
        }
        finally { File.SetUnixFileMode(settings, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        Assert.Equal((before, servers), (await File.ReadAllTextAsync(settings, TestContext.Current.CancellationToken), Hosts(config)));
        string pipe = Pipe(config);
        desk.Tick();
        await desk.Settled;
        // ssh finds the app of this start, also when nobody has typed the password yet.
        Assert.NotEqual(pipe, Pipe(config));
        if (does == "opens and locks")
        {
            // The new one is known to the open vault only, and the lock came before anything could be written.
            Assert.Contains("codeberg.org", Hosts(config), StringComparison.Ordinal);
            Assert.True(await desk.Open(Typed()));
            desk.Remove(desk.Now.Places.Single(place => place.Name == "Codeberg").Id);
            await desk.Settled;
            desk.Lock();
        }
        Assert.Equal(("", path, does is not ("waits" or "chooses" or "opens and locks")), (desk.Now.Unread, desk.Now.Vault?.Path, desk.Now.IsOpen));
        Assert.Equal((60, true, Stick), (desk.Now.Pc.LockAfter, desk.Now.Pc.Windows, desk.Now.Vault!.Backup?.Folder));
        // The account in the folder goes with its site, also when only the file knew about it.
        Assert.Equal(does != "removes a site", (await File.ReadAllTextAsync(settings, TestContext.Current.CancellationToken)).Contains(clients, StringComparison.Ordinal));
        if (does == "removes a site") back();
        await desk.Settled;
        Assert.Equal(servers, Hosts(config));
        if (!desk.Now.IsOpen) Assert.True(await desk.Open(Typed()));
        // The page of the vault knows the backup at once, also when nobody makes backups by themselves.
        Assert.Single(desk.Backups);
        Assert.All(desk.Now.Keys, key => Assert.True(key.IsInBackup));
        Assert.Equal([clients], desk.Now.Places.Single(place => place.Name == "GitHub").Folders.Select(account => account.Folder));
        await desk.Settled;
        Assert.Equal(servers, Hosts(config));
    }
}
