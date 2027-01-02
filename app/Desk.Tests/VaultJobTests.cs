using System.Text;

namespace SshManager.Window.Tests;

/// <summary>The vault itself: password, code, backups, other copies, other PCs, and what happens when its file goes.</summary>
public sealed class VaultJobTests : DeskTest
{
    private string Stick => Directory.CreateDirectory(Pc.Stick).FullName;

    private async Task<RealDesk> Opened(params string[] keys)
    {
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        foreach (string key in keys) await desk.MakeKey(key, KeyKind.Usual, null);
        return desk;
    }

    private static string LettersOf(NewCode code)
    {
        using var letters = code.Letters();
        return Encoding.UTF8.GetString(letters.Bytes);
    }

    [Fact]
    public async Task A_vault_is_made_only_with_a_good_password_and_never_over_a_file()
    {
        var desk = Start();
        string path = desk.FreePath("My keys");
        Assert.Contains("at least 12", await Refused(() => desk.Create(path, Typed("short"))), StringComparison.Ordinal);
        Assert.False(File.Exists(path));
        Assert.Null(desk.Now.Vault);
        await desk.Create(path, Typed());
        Assert.Equal(("My keys", path, null), (desk.Now.Vault!.Name, desk.Now.Vault.Path, desk.Now.Vault.Code));
        Assert.Equal(Path.Combine(Pc.VaultFolder, "My keys 2.sshvault"), desk.FreePath("My keys"));
        await Refused(() => desk.Create(path, Typed()));
        Assert.True(desk.Now.IsOpen);
    }

    [Fact]
    public async Task After_a_restart_only_the_password_opens_it()
    {
        var desk = await Opened("Home");
        await desk.DisposeAsync();
        desk = Start();
        Assert.False(desk.Now.IsOpen);
        Assert.Empty(desk.Now.Keys);
        Assert.False(await desk.Open(Typed("copper lantern orbits")));
        Assert.True(await desk.Open(Typed()));
        Assert.Equal("Home", Assert.Single(desk.Now.Keys).Name);
    }

    [Fact]
    public async Task A_new_password_and_a_new_code_open_it_and_the_old_ones_do_not()
    {
        var desk = await Opened("Home");
        Assert.Null(await desk.MakeCode(Typed("a wrong password")));
        var first = (await desk.MakeCode(Typed()))!;
        // It counts only once somebody has it on paper.
        Assert.Null(desk.Now.Vault!.Code);
        desk.DropCode(first);
        Assert.Contains("opens nothing", await Refused(() => desk.KeepCode(first)), StringComparison.Ordinal);
        first = (await desk.MakeCode(Typed()))!;
        string paper = LettersOf(first);
        Assert.True(first.IsGroup(3, paper.Split('-')[2]));
        await desk.KeepCode(first);
        Assert.Equal(first.Number, desk.Now.Vault!.Code!.Value.Number);

        Assert.False((await desk.ChangePassword(Typed("a wrong password"), Typed("silver meadow train"), false)).IsRight);
        var changed = await desk.ChangePassword(Typed(), Typed("silver meadow train"), true);
        Assert.True(changed.IsRight);
        // The paper from before opens nothing now, and the new code isn't on paper yet.
        Assert.Null(desk.Now.Vault!.Code);
        string next = LettersOf(changed.Code!);
        await desk.KeepCode(changed.Code!);
        desk.Lock();
        Assert.Equal(changed.Code!.Number, desk.Now.Vault!.Code!.Value.Number);
        Assert.False(await desk.Open(Typed()));
        Assert.Null(await desk.OpenWithCode(Typed(paper), Typed("the third password")));
        Assert.False(desk.Now.IsOpen);
        var third = await desk.OpenWithCode(Typed(next.ToLowerInvariant()), Typed("the third password"));
        Assert.True(desk.Now.IsOpen);
        // A code works once. Until the next one is on paper there is none.
        Assert.Null(desk.Now.Vault!.Code);
        await desk.KeepCode(third!);
        Assert.False(await desk.EndCode(Typed("a wrong password")));
        Assert.True(await desk.EndCode(Typed("the third password")));
        Assert.Null(desk.Now.Vault!.Code);
        desk.Lock();
        Assert.True(await desk.Open(Typed("the third password")));
        Assert.Equal("Home", Assert.Single(desk.Now.Keys).Name);
    }

    [Fact]
    public async Task Backups_follow_the_changes_wait_for_their_drive_and_give_back_what_was_removed()
    {
        var desk = await Opened("Home");
        Assert.Contains("isn't there", await Refused(() => desk.BackUp(Path.Combine(Folder, "nowhere"), true)), StringComparison.Ordinal);
        Assert.Null(desk.Now.Vault!.Backup);
        await desk.BackUp(Stick, true);
        Assert.True(desk.Now.Keys[0].IsInBackup);
        Assert.Single(desk.Backups);

        // The drive goes. The page says it, and the next key is in no backup.
        Directory.Move(Pc.Stick, Pc.Stick + "-in-a-pocket");
        desk.Tick();
        Assert.True(desk.Now.Vault!.Backup!.IsAway);
        var made = await desk.MakeKey("Work", KeyKind.Usual, null);
        Assert.False(desk.Now.Keys.First(key => key.Name == "Work").IsInBackup);
        // It comes back, and the backup is made by itself.
        Directory.Move(Pc.Stick + "-in-a-pocket", Pc.Stick);
        await Task.Delay(TimeSpan.FromSeconds(3.2));
        desk.Tick();
        await desk.Settled;
        Assert.Equal((false, ""), (desk.Now.Vault!.Backup!.IsAway, desk.Now.Vault.Backup.Problem));
        Assert.All(desk.Now.Keys, key => Assert.True(key.IsInBackup));
        Assert.Equal([true, false], desk.Backups.Select(backup => backup.ByItself));

        // A key is removed, and the backup still has it.
        desk.Remove(made.Id);
        var lost = Assert.Single((await desk.Compare(null))!.Value);
        Assert.Equal(("Work", DifferenceKind.OnlyThere, true, desk.Backups[0].At), (lost.Name, lost.Kind, lost.IsKey, lost.From));
        await desk.Take([lost.Id]);
        Assert.Equal(["Home", "Work"], desk.Now.Keys.Select(key => key.Name));
        Assert.Contains("out of date", await Refused(() => desk.Take([lost.Id])), StringComparison.Ordinal);

        // After a restart all of it is known again.
        await desk.DisposeAsync();
        desk = Start();
        Assert.Equal(Stick, desk.Now.Vault!.Backup!.Folder);
        Assert.True(await desk.Open(Typed()));
        Assert.All(desk.Now.Keys, key => Assert.True(key.IsInBackup));
    }

    /// <summary>A backup that is there and a backup that helps are two things. The test opens it as after a loss.</summary>
    [Fact]
    public async Task A_backup_is_worth_what_its_keys_can_do()
    {
        var desk = await Opened("Home", "Studio");
        await desk.BackUp(Stick, false);
        string first = Assert.Single(desk.Backups).Path;
        byte[] before = File.ReadAllBytes(first);
        var test = (await desk.TestBackup(first))!;
        Assert.Equal(("Home, Studio", 0, 0, 0, 0), (string.Join(", ", test.Good.Order()), test.Unsure.Length, test.Halves.Length, test.Broken.Length, test.Newer.Length));

        // What came later is named, and what was removed is still proved there.
        await desk.MakeKey("Work", KeyKind.Usual, null);
        desk.Remove(desk.Now.Keys.First(key => key.Name == "Studio").Id);
        test = (await desk.TestBackup(first))!;
        Assert.Equal([("Work", true)], test.Newer);
        Assert.Equal(["Home", "Studio"], test.Good.Order());
        Assert.Equal(["Home", "Work"], desk.Now.Keys.Select(key => key.Name).Order());
        Assert.Equal(before, File.ReadAllBytes(first));

        // One from before the new password asks for the old one.
        Assert.True((await desk.ChangePassword(Typed(), Typed("silver meadow train"), false)).IsRight);
        Assert.Null(await desk.TestBackup(first));
        Assert.Null(await desk.TestBackup(first, Typed("silver meadow train")));
        Assert.Equal(2, (await desk.TestBackup(first, Typed()))!.Good.Length);

        // A damaged file is no backup, and nobody calls it one.
        before[^40] ^= 1;
        File.WriteAllBytes(first, before);
        await Refused(() => desk.TestBackup(first, Typed()));
        File.Delete(first);
        await Refused(() => desk.TestBackup(first));
    }

    /// <summary>The person is in a backup already, so "open a backup" would lead them in a circle.</summary>
    [Fact]
    public async Task A_broken_key_in_a_backup_is_named_without_sending_the_person_to_a_backup()
    {
        var desk = await Opened("Home");
        await desk.BackUp(Stick, false);
        string path = Assert.Single(desk.Backups).Path;
        using (var there = Vault.Open(path, Typed()))
        {
            // A key file with its first and its last line, and almost nothing between them.
            using var key = PrivateKey.NewEd25519();
            using var whole = KeyFile.Write(key, "", null);
            byte[] all = whole.Bytes.ToArray(), half = [.. all[..(all.IndexOf((byte)'\n') + 13)], .. all[all.LastIndexOf("\n--"u8)..]];
            there.Change(draft => draft.Add(new KeyEntry { Name = "Half", Public = "", PrivateFile = new("half", draft.Store(half), half.Length) }));
        }
        var test = (await desk.TestBackup(path))!;
        Assert.Equal([("Half", "Its file is damaged.")], test.Broken);
        Assert.Equal(["Home"], test.Good);
    }

    /// <summary>A second vault, for example for the work. It gets what the key needs there, and nothing of its own is changed.</summary>
    [Fact]
    public async Task A_key_goes_into_another_vault_with_its_passphrase_and_its_servers()
    {
        string studio = Path.Combine(Stick, "Studio.sshvault");
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        using var phrase = Typed("blue kettle");
        var work = await desk.MakeKey("Work", KeyKind.Usual, phrase);
        await desk.MakeKey("Gate", KeyKind.Usual, null);
        foreach (var (who, name, key) in new[] { ("mira@203.0.113.20", "gate", "Gate"), ("mira@203.0.113.21:2222", "web", "Work"), ("leo@203.0.113.22", "known", "Work") })
            using (var visit = desk.Visit(who)) visit.KeepForLater(key, name);
        desk.Change(desk.Now.Places.First(place => place.Name == "web") with { Through = "gate" });
        using (var there = Vault.Create(studio, Typed("green lamp by the door")))
            there.Change(draft => { draft.Add(new KeyEntry { Name = "Work" }); draft.Add(new ServerEntry { Name = "web", Address = "other.example", Login = "mira" }); draft.Add(new ServerEntry { Name = "mine", Address = "203.0.113.22", Login = "leo" }); });

        byte[] before = File.ReadAllBytes(studio);
        Assert.Equal((true, false), await desk.CopyToVault(work, studio, Typed("green lamp by the door"), Typed("wrong password here"), true) is var first ? (first.IsPasswordWrong, first.IsItsPasswordWrong) : default);
        Assert.Equal((false, true), await desk.CopyToVault(work, studio, Typed(), Typed(), true) is var second ? (second.IsPasswordWrong, second.IsItsPasswordWrong) : default);
        await Refused(() => desk.CopyToVault(work, desk.Now.Vault!.Path, Typed(), Typed(), true));
        await desk.BackUp(Stick, false);
        Assert.Contains("for example a backup", await Refused(() => desk.CopyToVault(work, desk.Backups[0].Path, Typed(), Typed(), true)), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(studio));

        var copied = (await desk.CopyToVault(work, studio, Typed("green lamp by the door"), Typed(), true)).Copied!;
        Assert.Equal(("Work 2", false), (copied.Name, copied.WasThere));
        Assert.Equal(["gate", "web-2"], copied.Servers.Order());
        Assert.Equal(["mine"], copied.Known);
        // A second time nothing is doubled.
        copied = (await desk.CopyToVault(work, studio, Typed("green lamp by the door"), Typed(), true)).Copied!;
        Assert.Equal((true, 0), (copied.WasThere, copied.Servers.Count));
        Assert.Contains(desk.Now.Keys, key => key.Id == work.Id);

        // There it works with the passphrase that came along, and the server knows its way.
        desk.Choose(studio);
        Assert.True(await desk.Open(Typed("green lamp by the door")));
        Assert.Equal(["Work", "Work 2"], desk.Now.Keys.Select(key => key.Name));
        Assert.True(await desk.Try(desk.Now.Keys[1], null));
        Assert.Equal(("mira@203.0.113.21", 2222, "Work 2", "gate"), desk.Now.Places.First(place => place.Name == "web-2") is var web ? (web.Who, web.Port, web.Key, web.Through) : default);
        Assert.Equal(4, desk.Now.Places.Length);
    }

    [Fact]
    public async Task Backups_that_open_with_the_old_password_can_go_once_a_new_one_has_everything()
    {
        var desk = await Opened("Home", "Studio");
        await desk.BackUp(Stick, false);
        desk.Remove(desk.Now.Keys.First(key => key.Name == "Studio").Id);
        Assert.Empty(desk.Now.Vault!.OldBackups);
        Assert.True((await desk.ChangePassword(Typed(), Typed("silver meadow train"), false)).IsRight);
        Assert.Single(desk.Now.Vault!.OldBackups);
        Assert.Equal([("Studio", true)], desk.Now.Vault.OnlyInOldBackups);
        Assert.Contains("Nothing was deleted", await Refused(desk.DeleteOldBackups), StringComparison.Ordinal);
        await desk.BackUp(Stick, false);
        // The old one needs its own password, and then it gives the key back.
        string old = desk.Now.Vault!.OldBackups[0].Path;
        Assert.Null(await desk.Compare(old));
        Assert.Null(await desk.Compare(old, Typed("silver meadow train")));
        var lost = Assert.Single((await desk.Compare(old, Typed()))!.Value);
        Assert.Equal("Studio", lost.Name);
        await desk.DeleteOldBackups();
        Assert.Empty(desk.Now.Vault!.OldBackups);
        Assert.False(File.Exists(old));
        Assert.Single(desk.Backups);
    }

    [Fact]
    public async Task On_another_PC_the_backup_becomes_the_vault_and_its_folder_stays_the_place_for_backups()
    {
        var desk = await Opened("Home");
        await desk.BackUp(Stick, true);
        await desk.DisposeAsync();
        string stick = Directory.GetFiles(Stick).Single();
        // The new PC has the same drive.
        var pc = new TestComputer(Path.Combine(Folder, "pc2"), "LAPTOP");
        Directory.CreateDirectory(pc.Stick);
        string there = Path.Combine(pc.Stick, Path.GetFileName(stick));
        File.Copy(stick, there);
        byte[] before = File.ReadAllBytes(there);
        var other = Start(pc);
        other.Choose(there);
        Assert.Equal("My keys", other.Now.Vault!.Name);
        Assert.True(await other.Open(Typed()));
        Assert.True(other.Now.Vault!.IsBackup);
        await other.MoveIn(other.FreePath(other.Now.Vault.Name));
        Assert.Equal((false, Path.Combine(pc.VaultFolder, "My keys.sshvault"), pc.Stick), (other.Now.Vault!.IsBackup, other.Now.Vault.Path, other.Now.Vault.Backup!.Folder));
        await other.MakeKey("New", KeyKind.Usual, null);
        Assert.Equal(before, File.ReadAllBytes(there));
        Assert.Equal(["Home", "New"], other.Now.Keys.Select(key => key.Name));
        // The stick is no other vault of this PC.
        Assert.Empty(other.Now.Vault!.Others);
    }

    /// <summary>Somebody opened a vault on a PC that isn't theirs, or on one that they give away.</summary>
    [Fact]
    public async Task This_PC_forgets_the_other_vaults_and_leaves_their_files_alone()
    {
        var desk = await Opened("Borrowed");
        string first = desk.Now.Vault!.Path, second = desk.FreePath("Second");
        await desk.Change(desk.Now.Pc with { Windows = true });
        await desk.Create(second, Typed());
        await desk.MakeKey("Home", KeyKind.Usual, null);
        await desk.BackUp(Stick, true);
        Assert.Equal([first], desk.Now.Vault!.Others);
        // What ssh and Git get after a change writes the settings too, a moment later. Every file is read below, also one that is only half in its place, so nothing may still be writing.
        await desk.Settled;
        string Noted() => string.Concat(Directory.GetFiles(Folder, "*", SearchOption.AllDirectories).Where(path => !path.EndsWith(".sshvault", StringComparison.Ordinal)).Select(File.ReadAllText));
        Assert.Contains(Path.GetFileName(first), Noted(), StringComparison.Ordinal);
        Assert.Contains("Borrowed", Noted(), StringComparison.Ordinal);
        byte[] before = File.ReadAllBytes(first);

        desk.ForgetOthers();
        Assert.Empty(desk.Now.Vault!.Others);
        // Not later: the program can end right after this.
        Assert.DoesNotContain(Path.GetFileName(first), Noted(), StringComparison.Ordinal);
        Assert.DoesNotContain("Borrowed", Noted(), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(first));
        // What belongs to the present one stays, also after the next start.
        Assert.Equal(Stick, desk.Now.Vault.Backup!.Folder);
        await desk.DisposeAsync();
        var next = Start();
        Assert.Equal((second, 0), (next.Now.Vault!.Path, next.Now.Vault.Others.Length));
        Assert.True(await next.Open(Typed()));
        Assert.Equal((Stick, "Home"), (next.Now.Vault!.Backup!.Folder, Assert.Single(next.Now.Keys).Name));
        next.Choose(first);
        Assert.True(await next.Open(Typed()));
        Assert.Equal("Borrowed", Assert.Single(next.Now.Keys).Name);
    }

    [Fact]
    public async Task Two_PCs_with_one_vault_see_each_other_and_a_double_change_is_a_question()
    {
        var one = await Opened("Home");
        string path = one.Now.Vault!.Path;
        var two = Start(new TestComputer(Path.Combine(Folder, "pc2"), "LAPTOP"));
        two.Choose(path);
        Assert.True(await two.Open(Typed()));
        await one.MakeKey("Work", KeyKind.Usual, null);
        two.Tick();
        Assert.Equal(["Home", "Work"], two.Now.Keys.Select(key => key.Name));
        // Both change the same key before they see each other.
        one.Change(one.Now.Keys[0] with { Name = "House" });
        two.Change(two.Now.Keys[0] with { Name = "Flat", AsksEachTime = true });
        two.Tick();
        one.Tick();
        // Whoever saved last saw the other change, so nothing is lost.
        Assert.Equal(one.Now.Keys.Select(key => key.Name), two.Now.Keys.Select(key => key.Name));
        foreach (var desk in new[] { one, two })
            if (desk.Now.Vault!.Conflicts is [var both, ..])
            {
                Assert.Contains(both.Lines, line => line.What == "Name");
                desk.Settle(both, takeOther: true);
                Assert.Empty(desk.Now.Vault!.Conflicts);
            }

        // A new password on one PC locks the other, which says why.
        Assert.True((await one.ChangePassword(Typed(), Typed("silver meadow train"), false)).IsRight);
        two.Tick();
        Assert.False(two.Now.IsOpen);
        Assert.Contains("on another PC", two.Now.Vault!.WhyLocked, StringComparison.Ordinal);
        IsElsewhere = true;
        two.SpeakAgain();
        Assert.StartsWith("ELSEWHERE ", two.Now.Vault!.WhyLocked, StringComparison.Ordinal);
        IsElsewhere = false;
        Assert.False(await two.Open(Typed()));
        Assert.True(await two.Open(Typed("silver meadow train")));
        Assert.Equal("", two.Now.Vault!.WhyLocked);
    }

    [Fact]
    public async Task A_second_copy_from_a_cloud_folder_is_named_and_put_together()
    {
        var desk = await Opened("Home");
        string path = desk.Now.Vault!.Path, second = Path.Combine(Path.GetDirectoryName(path)!, "My keys-STUDIO-PC.sshvault"), before = Path.Combine(Path.GetDirectoryName(path)!, "My keys - Copy.sshvault");
        // The other PC saves its change into a file of its own. A copy that somebody made earlier has nothing new.
        File.Copy(path, before);
        File.Copy(path, second);
        using (var other = Vault.Open(second, Typed())) other.Change(draft => draft.Change(other.Entries.First(), other.Entries.First().Current.Key! with { Name = "House" }));
        await desk.MakeKey("Work", KeyKind.Usual, null);
        byte[] there = File.ReadAllBytes(second);
        for (int i = 0; i < 12; i++) desk.Tick();
        var copy = Assert.Single(desk.Now.Vault!.Copies);
        Assert.Equal(second, copy.Path);
        await desk.PutTogether(copy);
        Assert.Empty(desk.Now.Vault!.Copies);
        Assert.Equal(["House", "Work"], desk.Now.Keys.Select(key => key.Name));
        Assert.Equal(there, File.ReadAllBytes(second));
        // The copy saves again, so it has something new again. Another vault beside it is none of ours.
        using (var other = Vault.Open(second, Typed())) other.Change(draft => draft.Change(other.Entries.First(), other.Entries.First().Current.Key! with { Name = "Hut" }));
        Vault.Create(Path.Combine(Path.GetDirectoryName(path)!, "Another.sshvault"), Typed()).Dispose();
        await desk.DisposeAsync();
        desk = Start();
        Assert.Empty(desk.Now.Vault!.Copies);
        Assert.True(await desk.Open(Typed()));
        Assert.NotEqual(copy.State, Assert.Single(desk.Now.Vault!.Copies).State);
        File.Delete(second);
        Assert.Contains("My keys-STUDIO-PC", await Refused(() => desk.PutTogether(copy)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_file_goes_while_it_is_open_and_is_saved_again()
    {
        var desk = await Opened("Home");
        string path = desk.Now.Vault!.Path;
        foreach (string file in Directory.GetFiles(Pc.VaultFolder)) File.Delete(file);
        desk.Tick();
        Assert.Equal(VaultFile.GoneWhileOpen, desk.Now.Vault!.File);
        await desk.SaveAgain(path);
        Assert.Equal(VaultFile.Fine, desk.Now.Vault!.File);
        foreach (string file in Directory.GetFiles(Pc.VaultFolder)) File.Delete(file);
        desk.Tick();
        string elsewhere = Path.Combine(Stick, "Saved.sshvault");
        await desk.SaveAgain(elsewhere);
        Assert.Equal((elsewhere, VaultFile.Fine), (desk.Now.Vault!.Path, desk.Now.Vault.File));
        desk.Lock();
        Assert.True(await desk.Open(Typed()));
        Assert.Single(desk.Now.Keys);
    }

    [Fact]
    public async Task A_vault_that_is_gone_or_damaged_says_so_and_the_backup_opens()
    {
        var desk = await Opened("Home");
        await desk.BackUp(Stick, false);
        string path = desk.Now.Vault!.Path;
        await desk.DisposeAsync();
        foreach (string file in Directory.GetFiles(Pc.VaultFolder)) File.Delete(file);
        desk = Start();
        Assert.Equal((VaultFile.Missing, Stick), (desk.Now.Vault!.File, desk.Now.Vault.Backup!.Folder));
        File.WriteAllText(path, "not a vault at all");
        desk.Choose(path);
        Assert.Equal(VaultFile.Damaged, desk.Now.Vault!.File);
        // The drive of the backup isn't connected. The vault that is chosen stays chosen.
        Directory.Move(Pc.Stick, Pc.Stick + "-away");
        Assert.Contains("Connect its drive", Refused(() => desk.Choose(Pc.Stick)), StringComparison.Ordinal);
        Assert.Equal(path, desk.Now.Vault!.Path);
        Directory.Move(Pc.Stick + "-away", Pc.Stick);
        desk.Choose(Pc.Stick);
        Assert.True(await desk.Open(Typed()));
        Assert.Equal((true, "Home"), (desk.Now.Vault!.IsBackup, desk.Now.Keys[0].Name));
        // The damaged file is still there, so the vault gets another name beside it.
        await desk.MoveIn(desk.FreePath("My keys"));
        Assert.Equal("My keys 2", desk.Now.Vault!.Name);
        Assert.Equal("not a vault at all", File.ReadAllText(path));
    }

    [Theory]
    [InlineData(null, 29, false)]
    [InlineData(null, 30, true)]
    [InlineData(5, 4, false)]
    [InlineData(5, 5, true)]
    [InlineData(60, 59, false)]
    [InlineData(60, 60, true)]
    [InlineData(0, 600, false)]
    public async Task Nobody_is_there_and_the_vault_locks_after_the_chosen_time(int? after, int minutes, bool locks)
    {
        var desk = await Opened();
        // Without a choice it is half an hour, so nobody has to know this setting to be safe.
        if (after is { } chosen) await desk.Change(desk.Now.Pc with { LockAfter = chosen });
        Pc.Alone = TimeSpan.FromMinutes(minutes);
        desk.Tick();
        Assert.Equal(!locks, desk.Now.IsOpen);
    }

    [Fact]
    public async Task Windows_locks_and_the_vault_follows_unless_the_person_says_no()
    {
        var desk = await Opened();
        Pc.LockWindows();
        Assert.False(desk.Now.IsOpen);
        await desk.Open(Typed());
        await desk.Change(desk.Now.Pc with { LocksWithWindows = false });
        Pc.LockWindows();
        Assert.True(desk.Now.IsOpen);
        // The next start knows both choices.
        await desk.Change(desk.Now.Pc with { LockAfter = 0 });
        await desk.DisposeAsync();
        var next = Start();
        Assert.Equal((false, 0), (next.Now.Pc.LocksWithWindows, next.Now.Pc.LockAfter));
    }
}
