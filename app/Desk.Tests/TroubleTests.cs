namespace SshManager.Window.Tests;

/// <summary>What the desk does while something around it fails: a full drive, a folder that shows nothing, a Linux that doesn't answer, a lock in the middle of a job.</summary>
public sealed class TroubleTests : DeskTest
{
    private const UnixFileMode All = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private string? Git(string name) => Pc.Run(Pc.Git!, Folder, "config", "--global", "--get", name) is { Code: 0 } said ? said.Said.TrimEnd('\n') : null;
    private string Ours => Path.Combine(Pc.SshFolder, "jsy-ssh-manager");
    private string Stick => Directory.CreateDirectory(Pc.Stick).FullName;

    private async Task<RealDesk> Opened(params string[] keys)
    {
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        foreach (string key in keys) await desk.MakeKey(key, KeyKind.Usual, null);
        return desk;
    }

    [Fact]
    public async Task A_drive_that_takes_nothing_stops_no_login_and_gets_it_later()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        server.Let(desk.PublicLine("Home"));
        await desk.Change(desk.Now.Pc with { Windows = true });
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}")) await visit.Trust(((FirstTime)await visit.Go(default)).Key, default);
        await desk.Settled;
        var used = desk.Now.Keys[0].Used;
        File.SetUnixFileMode(Pc.DataFolder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.Equal((0, "HERE\n"), Pc.Run(Pc.Ssh!, Folder, "127.0.0.1", "echo", "HERE"));
            Assert.True(desk.Now.Keys[0].Used > used);
            Assert.True(desk.Now.IsForgetful);
            Assert.Equal("", desk.Now.Trouble);
            // A choice is another thing. Whoever makes it learns that it doesn't count.
            Assert.Contains("Nothing was changed", await Refused(() => desk.Change(desk.Now.Pc with { LockAfter = 60, StartsWithWindows = true })), StringComparison.Ordinal);
            Assert.Equal((PcNow.UsualTime, false, false), (desk.Now.Pc.LockAfter, desk.Now.Pc.StartsWithWindows, Pc.Starts));
        }
        finally { File.SetUnixFileMode(Pc.DataFolder, All); }
        used = desk.Now.Keys[0].Used;
        desk.Tick();
        Assert.False(desk.Now.IsForgetful);
        await desk.DisposeAsync();
        desk = Start();
        await desk.Open(Typed());
        Assert.Equal(used, desk.Now.Keys[0].Used);
    }

    [Fact]
    public async Task A_backup_folder_that_shows_nothing_keeps_nobody_from_the_keys()
    {
        var desk = await Opened("Home");
        await desk.BackUp(Stick, true);
        desk.Lock();
        File.SetUnixFileMode(Stick, UnixFileMode.UserExecute);
        try
        {
            Assert.True(await desk.Open(Typed()));
            Assert.True(desk.Now.IsOpen);
            Assert.True(desk.Now.Vault!.Backup!.IsAway);
            Assert.Contains("can't be read", desk.Now.Vault.Backup.Problem, StringComparison.Ordinal);
            desk.Tick();
            Assert.True(desk.Now.IsOpen);
        }
        finally { File.SetUnixFileMode(Stick, All); }
        desk.Tick();
        Assert.False(desk.Now.Vault!.Backup!.IsAway);
        Assert.Equal("", desk.Now.Vault.Backup.Problem);
        Assert.True(desk.Now.Keys[0].IsInBackup);
    }

    [Fact]
    public async Task What_went_wrong_is_said_in_the_language_of_now()
    {
        var desk = await Opened("Home");
        await desk.BackUp(Stick, true);
        await File.WriteAllTextAsync(Path.Combine(Pc.Home, ".gitconfig.lock"), "");
        await desk.Change(desk.Now.Pc with { Git = true });
        File.SetUnixFileMode(Stick, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            await desk.MakeKey("Work", KeyKind.Usual, null);
            await Refused(() => desk.BackUp(Stick, true));
            await desk.Settled;
            string trouble = desk.Now.Trouble, problem = desk.Now.Vault!.Backup!.Problem;
            Assert.Equal("Another program is changing the settings of Git right now.", trouble);
            Assert.StartsWith("Nothing can be written to ", problem, StringComparison.Ordinal);
            // Another language, while everything is as it was.
            IsElsewhere = true;
            desk.SpeakAgain();
            Assert.Equal(("ELSEWHERE " + trouble, "ELSEWHERE " + problem), (desk.Now.Trouble, desk.Now.Vault.Backup!.Problem));
            // The next start reads it from the file, and there stands no sentence of the language from before.
            await desk.DisposeAsync();
            desk = Start();
            await desk.Open(Typed());
            Assert.StartsWith("ELSEWHERE ", desk.Now.Vault!.Backup!.Problem, StringComparison.Ordinal);
            IsElsewhere = false;
            desk.SpeakAgain();
            Assert.Equal(problem, desk.Now.Vault.Backup!.Problem);
        }
        finally { File.SetUnixFileMode(Stick, All); }
    }

    /// <summary>What fails in Windows has a name in words. That follows the language too, and not only the sentence around it.</summary>
    [Fact]
    public void The_name_of_what_failed_in_Windows_is_said_in_the_language_of_now()
    {
        foreach (var (reason, what, name) in new[] { (Reason.Missing, Sentences.SshOfWindows, "The ssh of Windows"), (Reason.CannotWrite, Sentences.StartList, "the list of programs that start with Windows"), (Reason.CannotRead, Sentences.ItsProgram, "The program for it") })
        {
            Problem kept = new(reason, what);
            IsElsewhere = false;
            Assert.Contains(name, Sentences.Of(kept).Message, StringComparison.Ordinal);
            IsElsewhere = true;
            Assert.Contains("ELSEWHERE " + name, Sentences.Of(kept).Message, StringComparison.Ordinal);
        }
        IsElsewhere = false;
    }

    [Fact]
    public async Task What_could_not_be_taken_back_is_said_and_goes_at_the_next_start()
    {
        Pc.Run(Pc.Git!, Folder, "config", "--global", "user.name", "Mira North");
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true, Git = true, SignsWith = "Home", StartsWithWindows = true });
        Assert.Equal("true", Git("commit.gpgSign"));
        // Another Git writes its settings at this moment.
        string held = Path.Combine(Pc.Home, ".gitconfig.lock");
        await File.WriteAllTextAsync(held, "");
        await desk.Change(desk.Now.Pc with { Windows = false, Git = false });
        Assert.Equal((false, false), (desk.Now.Pc.Windows, desk.Now.Pc.Git));
        Assert.NotEqual("", desk.Now.Trouble);
        // The rest went all the same, and what comes afterwards doesn't hide what is left.
        Assert.False(File.Exists(Path.Combine(Pc.SshFolder, "config")));
        await desk.MakeKey("Work", KeyKind.Usual, null);
        await desk.Settled;
        Assert.NotEqual("", desk.Now.Trouble);
        await desk.DisposeAsync();
        File.Delete(held);
        desk = Start();
        await desk.Settled;
        Assert.Equal("", desk.Now.Trouble);
        Assert.Null(Git("commit.gpgSign"));
        Assert.Null(Git("core.sshCommand"));
        Assert.Equal("Mira North", Git("user.name"));
        Assert.False(Directory.Exists(Ours));
    }

    [Fact]
    public async Task Git_goes_off_also_when_the_ssh_of_Windows_is_gone()
    {
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true, Git = true, SignsWith = "Home" });
        Pc.Ssh = null;
        await desk.Change(desk.Now.Pc with { Git = false });
        Assert.Null(Git("commit.gpgSign"));
        Assert.Equal("", desk.Now.Trouble);
    }

    [Fact]
    public async Task Trouble_with_the_settings_is_still_there_after_other_work_and_ends_by_itself()
    {
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true, StartsWithWindows = true });
        await desk.DisposeAsync();
        string config = Path.Combine(Pc.SshFolder, "config");
        await File.WriteAllBytesAsync(config, System.Text.Encoding.Unicode.GetBytes("Host x\n"));
        desk = Start();
        await desk.Settled;
        Assert.Contains("can't be read", desk.Now.Trouble, StringComparison.Ordinal);
        await desk.Open(Typed());
        await desk.BackUp(Stick, false);
        await desk.Settled;
        Assert.NotEqual("", desk.Now.Trouble);
        await File.WriteAllTextAsync(config, "");
        for (int i = 0; i < 12; i++) desk.Tick();
        await desk.Settled;
        Assert.Equal("", desk.Now.Trouble);
    }

    [Fact]
    public async Task Whoever_locks_Windows_while_the_password_is_checked_gets_a_locked_vault()
    {
        var desk = await Opened("Home");
        Pc.LockWindows();
        Assert.False(desk.Now.IsOpen);
        Pc.IsLocked = true;
        Assert.Contains("Windows was locked", await Refused(() => desk.Open(Typed())), StringComparison.Ordinal);
        Assert.False(desk.Now.IsOpen);
        // A new vault is there afterwards, and only locked.
        string second = desk.FreePath("Second");
        await Refused(() => desk.Create(second, Typed()));
        Assert.Equal((second, false), (desk.Now.Vault!.Path, desk.Now.IsOpen));
        Pc.IsLocked = false;
        Assert.True(await desk.Open(Typed()));
        Assert.Contains(desk.Now.Vault!.Others, path => path.EndsWith("My keys.sshvault", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_time_in_which_the_PC_slept_counts()
    {
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { LockAfter = 15 });
        var at = DateTimeOffset.UtcNow;
        Pc.Alone = TimeSpan.FromMinutes(6);
        desk.Tick(at);
        // Ten seconds later somebody touches the mouse.
        Pc.Alone = TimeSpan.FromSeconds(1);
        desk.Tick(at += TimeSpan.FromSeconds(10));
        Assert.True(desk.Now.IsOpen);
        Pc.Alone = TimeSpan.FromMinutes(6);
        desk.Tick(at += TimeSpan.FromMinutes(6));
        Assert.True(desk.Now.IsOpen);
        // It sleeps, and a key wakes it up.
        Pc.Alone = TimeSpan.FromSeconds(1);
        desk.Tick(at += TimeSpan.FromMinutes(10));
        Assert.False(desk.Now.IsOpen);
        // Whoever opens it now has just been there.
        Assert.True(await desk.Open(Typed()));
        desk.Tick(at + TimeSpan.FromSeconds(3));
        Assert.True(desk.Now.IsOpen);
    }

    [Fact]
    public async Task A_lock_at_any_moment_leaves_a_locked_vault_and_nothing_broken()
    {
        var desk = await Opened("Home", "Work");
        await desk.BackUp(Stick, false);
        await desk.BackUp(Stick, false);
        string files = Path.Combine(Folder, "files");
        Directory.CreateDirectory(files);
        using (var key = PrivateKey.NewEd25519())
        using (var file = KeyFile.Write(key, "", null)) await File.WriteAllBytesAsync(Path.Combine(files, "id_other"), file.Bytes.ToArray());
        async Task Try(Func<Task> work)
        {
            try { await work(); }
            // Every other error would be one that a person can't read.
            catch (DeskProblem) { }
        }
        for (int round = 0; round < 12; round++)
        {
            if (!desk.Now.IsOpen) Assert.True(await desk.Open(Typed()));
            string place = desk.FreePath("Moved");
            Task[] work = [Try(() => desk.Compare(null)), Try(() => desk.Look([files])), Try(() => desk.MoveIn(place)), Try(() => desk.Compare(null)), Try(() => Task.Run(() => desk.Leave("round " + round)))];
            await Task.Delay(round * 12);
            desk.Lock();
            Assert.False(desk.Now.IsOpen);
            await Task.WhenAll(work);
            Assert.False(desk.Now.IsOpen);
            Assert.Empty(desk.Now.Keys);
            // Whatever the lock interrupted, the vault that counts is a whole one.
            Assert.Equal(VaultFile.Fine, desk.Now.Vault!.File);
        }
        Assert.True(await desk.Open(Typed()));
        Assert.Equal(["Home", "Work"], desk.Now.Keys.Select(key => key.Name));
    }

    [Fact]
    public async Task What_was_found_for_a_vault_that_was_locked_meanwhile_is_not_kept()
    {
        var desk = await Opened("Home");
        string files = Path.Combine(Folder, "files");
        Directory.CreateDirectory(files);
        using (var key = PrivateKey.NewEd25519())
        using (var file = KeyFile.Write(key, "", null)) await File.WriteAllBytesAsync(Path.Combine(files, "id_other"), file.Bytes.ToArray());
        await File.WriteAllTextAsync(Path.Combine(files, "notes.txt"), "No key");
        string noKey = Path.Combine(files, "notes.txt"), key1 = Path.Combine(files, "id_other");
        Assert.Contains(await desk.Look([key1, noKey]), thing => thing.State == FoundState.New);
        int locked = 0;
        // The keys are read and the answer is almost there. In this moment Windows locks, on a thread of its own as in real life.
        Hears = text =>
        {
            if (text != "Not a key" || Interlocked.Exchange(ref locked, 1) == 1) return;
            var other = new Thread(() => desk.Lock());
            other.Start();
            other.Join();
        };
        Assert.StartsWith("The vault was locked in the meantime", (await Assert.ThrowsAnyAsync<DeskProblem>(() => desk.Look([key1, noKey]))).Message, StringComparison.Ordinal);
        Hears = null;
        Assert.Equal((1, false), (locked, desk.Now.IsOpen));
        // The next one who opens the vault begins anew.
        Assert.True(await desk.Open(Typed()));
        Assert.Equal(["Home"], desk.Now.Keys.Select(one => one.Name));
        Assert.Contains(await desk.Look([key1]), thing => thing.State == FoundState.New);
    }

    [Fact]
    public async Task Each_vault_keeps_its_own_list_of_uses()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        string first = desk.Now.Vault!.Path;
        server.Let(desk.PublicLine("Home"));
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}")) await visit.Trust(((FirstTime)await visit.Go(default)).Key, default);
        Assert.Single(desk.Uses);
        await desk.Create(desk.FreePath("Second"), Typed());
        Assert.Empty(desk.Uses);
        await desk.MakeKey("Other", KeyKind.Usual, null);
        desk.Choose(first);
        await desk.Open(Typed());
        Assert.Single(desk.Uses);
    }

    [Fact]
    public async Task A_line_that_names_a_key_shows_no_other_key_to_the_server()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        async Task<string> Try(string file)
        {
            using var visit = desk.Visit($"ssh -i {file} -p {server.Port} mira@127.0.0.1");
            var key = ((FirstTime)await visit.Go(default)).Key;
            return await Refused(() => visit.Trust(key, default));
        }
        Assert.Contains("no key from a file my-key.pem", await Try("my-key.pem"), StringComparison.Ordinal);
        Assert.Contains("no key from a file my-key.pem", await Try("/gone/my-key.pem"), StringComparison.Ordinal);
        Assert.DoesNotContain("publickey", server.Log, StringComparison.Ordinal);
        // Two keys can come from files with one name.
        foreach (string folder in new[] { "one", "two" })
        {
            string path = Path.Combine(Directory.CreateDirectory(Path.Combine(Folder, folder)).FullName, "same.pem");
            using (var key = PrivateKey.NewEd25519())
            using (var file = KeyFile.Write(key, "", null)) await File.WriteAllBytesAsync(path, file.Bytes.ToArray());
            await desk.TakeIn([.. (await desk.Look([path])).Select(thing => thing.Id)], new Dictionary<string, Secret>());
            File.Delete(path);
            if (folder == "two") Assert.Contains("several keys", await Try("same.pem"), StringComparison.Ordinal);
        }
        Assert.DoesNotContain("publickey", server.Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_file_of_a_key_goes_after_the_person_typed_its_passphrase()
    {
        string path = Path.Combine(Pc.SshFolder, "id_work");
        using (var key = PrivateKey.NewEd25519())
        using (var phrase = Typed("a passphrase"))
        using (var file = KeyFile.Write(key, "", phrase)) await File.WriteAllBytesAsync(path, file.Bytes.ToArray());
        var desk = await Opened();
        var things = await desk.Look(null);
        // Whoever closes the list leaves nothing of it in the memory.
        desk.DropFound();
        Assert.Contains("out of date", await Refused(() => desk.TakeIn([things[0].Id], new Dictionary<string, Secret>())), StringComparison.Ordinal);
        things = await desk.Look(null);
        await desk.TakeIn([things[0].Id], new Dictionary<string, Secret>());
        await desk.BackUp(Stick, false);
        Assert.Equal((Protection.Asked, path), (desk.Now.Keys[0].Protection, desk.Now.Keys[0].LiesAt));
        await Assert.ThrowsAsync<OperationCanceledException>(() => desk.PutAway(desk.Now.Keys[0]));
        Assert.True(File.Exists(path));
        Person.Phrase = ("a passphrase", false);
        await desk.PutAway(desk.Now.Keys[0]);
        Assert.False(File.Exists(path));
        Assert.Equal(["passphrase: SSH Manager, , id_work", "passphrase: SSH Manager, , id_work"], Person.Asked);
    }

    [Fact]
    public async Task A_Linux_that_does_not_answer_holds_up_nothing_and_is_left_later()
    {
        HaveLinux("Ubuntu");
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true, Linux = [new("Ubuntu", true)] });
        string config = Path.Combine(LinuxHome, ".ssh", "jsy-ssh-manager", "config");
        Assert.True(File.Exists(config));
        Pc.LinuxHangs = true;
        var off = desk.Change(desk.Now.Pc with { Linux = [new("Ubuntu", false)] });
        // The keys work there no more, whatever the Linux says, and everything else goes on.
        await desk.MakeKey("Work", KeyKind.Usual, null).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(["Windows"], desk.Now.WorksIn);
        Assert.False(off.IsCompleted);
        desk.Lock();
        Assert.True(await desk.Open(Typed()).WaitAsync(TimeSpan.FromSeconds(20)));
        await desk.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await off.ContinueWith(_ => { }, TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);
        Assert.True(File.Exists(config));
        Pc.LinuxHangs = false;
        desk = Start();
        await desk.Settled;
        Assert.False(File.Exists(config));
        Assert.Equal("", desk.Now.Trouble);
    }

    [Fact]
    public async Task A_Linux_that_was_installed_again_gets_everything_again_and_one_that_is_gone_is_forgotten()
    {
        HaveLinux("Ubuntu");
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Linux = [new("Ubuntu", true)] });
        string config = Path.Combine(LinuxHome, ".ssh", "jsy-ssh-manager", "config");
        await desk.DisposeAsync();
        Directory.Delete(LinuxHome, true);
        Directory.CreateDirectory(LinuxHome);
        Pc.Installed++;
        desk = Start();
        await desk.Settled;
        Assert.True(File.Exists(config));
        Pc.Has.Clear();
        int ran = Pc.Ran.Count;
        await desk.Open(Typed());
        await desk.Change(desk.Now.Pc);
        Assert.Equal((ran, ""), (Pc.Ran.Count, desk.Now.Trouble));
        Assert.False(Directory.Exists(Ours));
    }

    [Fact]
    public async Task Looks_that_come_while_a_backup_is_made_make_no_second_one()
    {
        var desk = await Opened("Home");
        await desk.BackUp(Stick, true);
        await desk.MakeKey("Work", KeyKind.Usual, null);
        await Task.Delay(TimeSpan.FromSeconds(3.2), TestContext.Current.CancellationToken);
        for (int i = 0; i < 5; i++) desk.Tick();
        await desk.Settled;
        Assert.Equal(2, desk.Backups.Length);
    }
}
