using System.Diagnostics;

namespace SshManager.Window.Tests;

/// <summary>A lock at every step of a job, and what else can end one in the middle.</summary>
public sealed class LockTests : MeanwhileTest
{
    private const string Other = "another river on paper";

    /// <summary>Everything that a person could tell apart after opening the vault again.</summary>
    private static string Shown(RealDesk desk, string password) => string.Join(" | ", password, desk.Now.Vault!.Code?.Number,
        string.Join(',', desk.Now.Keys.Select(key => key.Name).Order()), string.Join(',', desk.Now.Places.Select(place => $"{place.Name}({string.Join(',', place.Folders.Select(folder => folder.Name))})").Order()));

    private static async Task<string> Again(RealDesk desk)
    {
        string opens = Words;
        if (desk.Now.IsOpen) desk.Lock();
        if (!await desk.Open(Typed())) Assert.True(await desk.Open(Typed(opens = Other)));
        return Shown(desk, opens);
    }

    /// <summary>A vault with a key, a site with an account in a folder, a recovery code, and a backup that has a key and a server more.</summary>
    private async Task<(RealDesk Desk, TestComputer Pc)> Furnished(string name)
    {
        var pc = new TestComputer(Path.Combine(Folder, name));
        Directory.CreateDirectory(pc.VaultFolder);
        string path = Path.Combine(pc.VaultFolder, "My keys.sshvault"), stick = Directory.CreateDirectory(pc.Stick).FullName;
        // The engine makes it with the smallest work for the password, because this is done a hundred times.
        using (var password = Typed()) Vault.Create(path, password, PasswordCost.Least).Dispose();
        var desk = Start(pc);
        desk.Choose(path);
        Assert.True(await desk.Open(Typed()));
        await desk.MakeKey("Home", KeyKind.Usual, null);
        var lost = await desk.MakeKey("Lost", KeyKind.Usual, null);
        desk.Use(Site(desk, "GitHub"), "Home", "mira");
        desk.Use(Site(desk, "GitLab"), "Lost", "mira");
        desk.Change(desk.Now.Places.Single(place => place.Name == "GitHub") with { Folders = [new(Path.Combine(Folder, "Clients"), "Mira", "mira@example.com", "Home")] });
        await desk.KeepCode((await desk.MakeCode(Typed()))!);
        await desk.BackUp(stick, false);
        desk.Remove(desk.Now.Places.Single(place => place.Name == "GitLab").Id);
        desk.Remove(lost.Id);
        await desk.Settled;
        return (desk, pc);
    }

    /// <returns>What it says although it is done.</returns>
    private static async Task<string> DoIt(string job, RealDesk desk, TestComputer pc, Action begins)
    {
        switch (job)
        {
            case "password": begins(); Assert.True((await desk.ChangePassword(Typed(), Typed(Other), false)).IsRight); break;
            case "password and code": begins(); Assert.NotNull((await desk.ChangePassword(Typed(), Typed(Other), true)).Code); break;
            case "end code": begins(); Assert.True(await desk.EndCode(Typed())); break;
            case "keep code": var code = (await desk.MakeCode(Typed()))!; begins(); await desk.KeepCode(code); break;
            case "make key": begins(); await desk.MakeKey("New", KeyKind.Usual, null); break;
            case "take in":
                using (var key = PrivateKey.NewEd25519()) using (var made = KeyFile.Write(key, "", null)) await File.WriteAllBytesAsync(Path.Combine(pc.Home, ".ssh", "id_found"), made.Bytes.ToArray());
                var found = await desk.Look(null);
                begins();
                Assert.Null(await desk.TakeIn([found.Single(thing => thing.State == FoundState.New).Id], new Dictionary<string, Secret>()));
                break;
            case "take over": var other = (await desk.Compare(null))!.Value; begins(); await desk.Take([.. other.Select(one => one.Id)]); break;
            case "remove": string gone = desk.Now.Places.Single().Id; begins(); await Task.Run(() => desk.Remove(gone)); break;
            case "folders": var site = desk.Now.Places.Single(); begins(); await Task.Run(() => desk.Change(site with { Folders = [site.Folders[0] with { Name = "Mira North" }] })); break;
            case "use": var git = Site(desk, "Codeberg"); begins(); await Task.Run(() => desk.Use(git, "Home", "mira")); break;
            case "take a file in":
                using (var key = PrivateKey.NewEd25519()) using (var made = KeyFile.Write(key, "", null)) await File.WriteAllBytesAsync(Path.Combine(pc.Home, ".ssh", "id_found"), made.Bytes.ToArray());
                var file = (await desk.LookAt(FilePlace.ThisPc)).Files.Single(one => one.Name == "id_found");
                begins();
                Assert.NotNull(await desk.TakeIn(file, null));
                break;
            case "make a file": begins(); return (await desk.MakeThere(FilePlace.ThisPc, "id_made", KeyKind.Usual, "", null, "Made")).Word;
            default: throw new ArgumentException(job);
        }
        return "";
    }

    /// <summary>
    /// A lock comes from another thread: a shortcut, Windows, or the clock. Wherever a job stands then, it is done completely or not at all, and what the person reads is true. Only the words "Nothing was changed" say
    /// that nothing was.
    /// </summary>
    [Theory]
    [InlineData("password")]
    [InlineData("password and code")]
    [InlineData("end code")]
    [InlineData("keep code")]
    [InlineData("make key")]
    [InlineData("take in")]
    [InlineData("take a file in")]
    [InlineData("make a file")]
    [InlineData("take over")]
    [InlineData("remove")]
    [InlineData("folders")]
    [InlineData("use")]
    public async Task Whatever_is_said_after_a_lock_at_any_step_is_true(string job)
    {
        var (first, itsPc) = await Furnished("whole");
        string before = await Again(first);
        await DoIt(job, first, itsPc, () => { });
        string after = await Again(first);
        Assert.NotEqual(before, after);
        await first.DisposeAsync();
        string[] steps = ["before", "write", "replace", "flush", "compare", "forget", "done", "after"];
        await Parallel.ForEachAsync(steps, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken }, async (step, _) =>
        {
            var (desk, pc) = await Furnished(step);
            void Locks()
            {
                var from = new Thread(desk.Lock);
                from.Start();
                Assert.True(from.Join(Soon));
            }
            string said = "";
            try
            {
                said = await DoIt(job, desk, pc, () =>
                {
                    if (step == "before") Locks();
                    int left = 1;
                    desk.Vault?.Step = now =>
                    {
                        if (now == step && Interlocked.Decrement(ref left) == 0) Locks();
                        // The first look after the save.
                        if (step == "after" && now == "done") desk.Changed += Once;
                    };
                    void Once() { desk.Changed -= Once; Locks(); }
                });
            }
            catch (DeskProblem problem) { said = problem.Message; }
            Assert.False(desk.Now.IsOpen, $"{job}, {step}: it is still open. {said}");
            string now = await Again(desk);
            Assert.True(now == (said.Contains("Nothing was changed", StringComparison.Ordinal) || said.Contains("doesn't have it yet", StringComparison.Ordinal) ? before : after), $"{job}, {step}: \"{said}\"\n  {now}\n  before {before}\n  after {after}");
            // A key that was made in a folder lies there, whatever the vault does. Only a lock before the first step leaves nothing.
            if (job == "make a file") Assert.Equal(!said.Contains("Nothing was changed", StringComparison.Ordinal), File.Exists(Path.Combine(pc.SshFolder, "id_made")));
            // The paper from before opens nothing any more, and there is no new one. Whoever doesn't hear it believes in the old one.
            if (job == "password and code" && said.Length > 0 && now == after) Assert.Contains("no recovery code", said, StringComparison.Ordinal);
            await desk.DisposeAsync();
        });
    }

    /// <summary>The lock comes in the first look after the vault was opened. The new password counts then, and the paper that opened it doesn't.</summary>
    [Fact]
    public async Task After_the_way_with_the_paper_and_a_lock_nobody_reads_that_nothing_was_changed()
    {
        var desk = await Opened("Home");
        var paper = (await desk.MakeCode(Typed()))!;
        using var letters = paper.Letters();
        await desk.KeepCode(paper);
        desk.Lock();
        LocksAtTheNextLook(desk);
        string said = await Refused(() => desk.OpenWithCode(letters, Typed(Other)));
        Assert.Contains("Your new password counts already", said, StringComparison.Ordinal);
        Assert.False(desk.Now.IsOpen);
        Assert.False(await desk.Open(Typed()));
        Assert.True(await desk.Open(Typed(Other)));
        Assert.Null(desk.Now.Vault!.Code);

        // A new vault is there, locked, and the page asks for its password.
        string path = desk.FreePath("Second");
        LocksAtTheNextLook(desk);
        await desk.Create(path, Typed());
        Assert.Equal((path, false), (desk.Now.Vault!.Path, desk.Now.IsOpen));
        Assert.True(await desk.Open(Typed()));
    }

    /// <summary>Somebody changes something and leaves at once, while an earlier job still has the turn. Both count at the next start.</summary>
    [Fact]
    public async Task A_choice_right_before_the_end_counts_at_the_next_start()
    {
        var desk = await Opened("Home");
        await desk.Settled;
        Assert.NotEqual(5, desk.Now.Pc.LockAfter);
        using ManualResetEventSlim begun = new(), goesOn = new();
        Pc.WhenLookedAt = () =>
        {
            Pc.WhenLookedAt = null;
            begun.Set();
            goesOn.Wait(Soon);
        };
        var earlier = desk.Change(desk.Now.Pc with { Windows = true });
        Assert.True(await Task.Run(() => begun.Wait(Soon), TestContext.Current.CancellationToken));
        var last = desk.Change(desk.Now.Pc with { Windows = true, LockAfter = 5 });
        desk.Leave("a hint");
        var end = desk.DisposeAsync().AsTask();
        Assert.False(last.IsCompleted || end.IsCompleted, "The earlier job did not have the turn, so this proves nothing.");
        goesOn.Set();
        await Task.WhenAll(earlier, last, end).WaitAsync(Soon);
        var next = Start();
        Assert.Equal((true, 5), (next.Now.Pc.Windows, next.Now.Pc.LockAfter));
        Assert.True(await next.Open(Typed()));
        Assert.Contains("a hint", next.Now.Left);
    }

    private void LocksAtTheNextLook(RealDesk desk) => Pc.WhenLookedAt = () =>
    {
        if (!desk.Now.IsOpen && desk.Vault is null) return;
        Pc.WhenLookedAt = null;
        var from = new Thread(desk.Lock);
        from.Start();
        from.Join();
    };

    /// <summary>The files of a key go together. One that can't go keeps the others, and then nobody has to guess what is left.</summary>
    [Fact]
    public async Task Either_all_files_of_a_key_are_put_away_or_none()
    {
        string one = Path.Combine(Pc.SshFolder, "id_a"), two = Path.Combine(Pc.SshFolder, "id_b");
        using (var key = PrivateKey.NewEd25519())
        {
            using (var file = KeyFile.Write(key, "", null)) await File.WriteAllBytesAsync(one, file.Bytes.ToArray());
            var desk = await Opened();
            await desk.TakeIn([(await desk.Look(null))[0].Id], new Dictionary<string, Secret>());
            await desk.BackUp(Stick, false);
            // The same key in another file, which the vault doesn't have.
            using (var phrase = Typed("a passphrase")) using (var file = KeyFile.Write(key, "", phrase)) await File.WriteAllBytesAsync(two, file.Bytes.ToArray());
            Assert.Contains("Nothing was deleted", await Refused(() => desk.PutAway(desk.Now.Keys[0])), StringComparison.Ordinal);
            Assert.True(File.Exists(one) && File.Exists(two));
            File.Copy(one, two, true);
            await desk.PutAway(desk.Now.Keys[0]);
            Assert.False(File.Exists(one) || File.Exists(two));
        }
    }

    /// <summary>The vault moves to another place while a question is open. It is still the same open vault, so the answer counts.</summary>
    [Fact]
    public async Task A_move_of_the_vault_ends_no_question()
    {
        string path = Path.Combine(Pc.SshFolder, "id_work");
        using (var key = PrivateKey.NewEd25519())
        using (var phrase = Typed("a passphrase"))
        using (var file = KeyFile.Write(key, "", phrase)) await File.WriteAllBytesAsync(path, file.Bytes.ToArray());
        var desk = await Opened();
        await desk.TakeIn([(await desk.Look(null))[0].Id], new Dictionary<string, Secret>());
        await desk.BackUp(Stick, false);
        (Person.Hesitates, Person.Phrase) = (new(), ("a passphrase", false));
        var goes = desk.PutAway(desk.Now.Keys[0]);
        for (int i = 0; i < 100 && Person.Asked.IsEmpty; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        await desk.MoveIn(desk.FreePath("Moved")).WaitAsync(Soon);
        Assert.False(goes.IsCompleted);
        Person.Hesitates.SetResult();
        await goes.WaitAsync(Soon);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_lock_right_after_a_change_takes_no_server_out_of_ssh()
    {
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true });
        string config = Path.Combine(Ours, "config");
        string[] names = ["GitHub", "GitLab", "Bitbucket", "Codeberg"];
        for (int i = 0; i < names.Length; i++)
        {
            desk.Use(Site(desk, names[i]), "Home", "mira");
            desk.Lock();
            await desk.Settled;
            string text = await File.ReadAllTextAsync(config, TestContext.Current.CancellationToken);
            for (int own = 0; own <= i; own++) Assert.Contains(GitSites.All.First(site => site.Name == names[own]).Address, text, StringComparison.Ordinal);
            if (i == 2)
            {
                // The next start knows them without the password.
                await desk.DisposeAsync();
                desk = Start();
                await desk.Settled;
                Assert.Equal(text.Split('\n').Count(line => line.StartsWith("Host ", StringComparison.Ordinal)), (await File.ReadAllLinesAsync(config, TestContext.Current.CancellationToken)).Count(line => line.StartsWith("Host ", StringComparison.Ordinal)));
            }
            Assert.True(await desk.Open(Typed()));
        }
    }

    /// <summary>The change before is still being written for ssh, so the last one waits behind it when the lock comes.</summary>
    [Fact]
    public async Task A_lock_before_the_last_change_reaches_ssh_loses_no_server()
    {
        var desk = await Opened("Home");
        string config = Path.Combine(Ours, "config");
        await desk.Change(desk.Now.Pc with { Windows = true });
        await desk.Settled;
        using ManualResetEventSlim begun = new(), goesOn = new();
        Pc.WhenLookedAt = () =>
        {
            Pc.WhenLookedAt = null;
            begun.Set();
            goesOn.Wait(Soon);
        };
        desk.Use(Site(desk, "GitHub"), "Home", "mira");
        Assert.True(await Task.Run(() => begun.Wait(Soon), TestContext.Current.CancellationToken));
        await Task.Run(() => desk.Use(Site(desk, "GitLab"), "Home", "mira"), TestContext.Current.CancellationToken).WaitAsync(Soon);
        await Task.Run(desk.Lock, TestContext.Current.CancellationToken).WaitAsync(Soon);
        Assert.DoesNotContain("gitlab.com", Hosts(config), StringComparison.Ordinal);
        goesOn.Set();
        await desk.Settled.WaitAsync(Soon);
        string servers = Hosts(config);
        Assert.Contains("github.com", servers, StringComparison.Ordinal);
        Assert.Contains("gitlab.com", servers, StringComparison.Ordinal);
    }

    /// <summary>Somebody opens another vault while the settings can't be read. That is a choice, and the file learns it as soon as it can.</summary>
    [Fact]
    public async Task Another_vault_opened_before_the_settings_can_be_read_stays_the_chosen_one()
    {
        var desk = await Opened("Home");
        string first = desk.Now.Vault!.Path, second = desk.FreePath("Second"), settings = Directory.GetFiles(Pc.DataFolder, "pc-*.json").Single();
        await desk.Create(second, Typed());
        await desk.MakeKey("Other", KeyKind.Usual, null);
        desk.Choose(first);
        await desk.Settled;
        await desk.DisposeAsync();
        File.SetUnixFileMode(settings, UnixFileMode.None);
        try
        {
            desk = Start();
            Assert.Equal(settings, desk.Now.Unread);
            desk.Choose(second);
            Assert.True(await desk.Open(Typed()));
            await desk.Settled;
        }
        finally { File.SetUnixFileMode(settings, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        desk.Tick();
        await desk.Settled;
        Assert.Equal(("", second, true), (desk.Now.Unread, desk.Now.Vault!.Path, desk.Now.IsOpen));
        Assert.Equal(["Other"], desk.Now.Keys.Select(key => key.Name));
        await desk.DisposeAsync();
        // The next start asks for the password of this one and still knows the other.
        desk = Start();
        Assert.Equal(second, desk.Now.Vault!.Path);
        desk.Choose(first);
        Assert.True(await desk.Open(Typed()));
        Assert.Equal(["Home"], desk.Now.Keys.Select(key => key.Name));
    }

    /// <summary>A file that lets nobody read to the end stands for a network drive that has gone away.</summary>
    [Fact]
    public async Task A_drive_that_does_not_answer_holds_up_no_lock()
    {
        var desk = await Opened("Home");
        string path = desk.Now.Vault!.Path, pipe = Path.Combine(Folder, "pipe");
        Assert.Equal(0, Pc.Run("/usr/bin/mkfifo", Folder, pipe).Code);
        File.Move(path, path + ".away");
        File.Move(pipe, path);
        var looks = Task.Run(() => { try { desk.Tick(); } catch (NotSupportedException) { } }, TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.False(looks.IsCompleted);
        try
        {
            await Task.Run(desk.Lock, TestContext.Current.CancellationToken).WaitAsync(Soon);
            Assert.False(desk.Now.IsOpen);
            Assert.Empty(desk.Now.Keys);
        }
        finally
        {
            // Whoever reads there goes on.
            for (int i = 0; i < 6; i++)
            {
                using var end = Process.Start(new ProcessStartInfo("timeout", ["1", "sh", "-c", "exec 3>\"$0\"", path]))!;
                await end.WaitForExitAsync(TestContext.Current.CancellationToken);
            }
            File.Delete(path);
            File.Move(path + ".away", path);
        }
        await looks.WaitAsync(Soon);
        desk.Choose(path);
        Assert.True(await desk.Open(Typed()).WaitAsync(Soon));
        Assert.Equal(["Home"], desk.Now.Keys.Select(key => key.Name));
    }
}
