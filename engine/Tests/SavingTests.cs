using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>What another PC, a cloud program, a crash or a failing drive can do to a save.</summary>
public class SavingTests : Samples
{
    private static readonly string[] Steps = ["write", "replace", "flush", "compare", "forget", "done"];

    private sealed class Crash : Exception;

    private string Copy(string name)
    {
        string folder = Directory.CreateDirectory(File(name)).FullName;
        foreach (string file in Directory.GetFiles(Folder, "*.sshvault*").Where(file => !file.EndsWith(".lock", StringComparison.Ordinal))) IO.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        return Path.Combine(folder, Path.GetFileName(VaultPath));
    }

    [Fact]
    public void At_every_step_a_whole_vault_lies_on_the_drive()
    {
        using var vault = Create(VaultPath);
        string first = AddKey(vault, "first");
        var seen = new List<string>();
        vault.Step = step =>
        {
            seen.Add(step);
            // What the drive has at this moment is what a new start finds after a crash.
            using var found = Again(vault, Copy("at-" + step));
            Assert.Equal(FileOf(vault, first), FileOf(found, first));
            bool second = Names(found).Contains("second");
            if (step == "write") Assert.False(second);
            else Assert.True(second);
        };
        AddKey(vault, "second");
        Assert.Equal(Steps, seen);
    }

    [Fact]
    public void After_a_crash_at_any_step_work_goes_on()
    {
        foreach (string stop in Steps)
        {
            string path = File(stop + ".sshvault");
            using (var vault = Create(path))
            {
                AddKey(vault, "first");
                vault.Step = step => { if (step == stop) throw new Crash(); };
                Assert.Throws<Crash>(() => AddKey(vault, "second"));
            }
            using var again = Open(path);
            AddKey(again, "third");
            using var last = Open(path);
            Assert.Equal(OpenedFrom.Vault, last.From);
            Assert.Contains("first", Names(last));
            Assert.Contains("third", Names(last));
            if (stop != "write") Assert.Contains("second", Names(last));
        }
    }

    [Fact]
    public void A_crash_while_the_password_changes_leaves_one_that_opens()
    {
        foreach (string stop in Steps)
        {
            string path = File("pw-" + stop + ".sshvault");
            string id;
            using (var vault = Create(path))
            {
                id = AddKey(vault, "first", [1, 2, 3]);
                vault.Step = step => { if (step == stop) throw new Crash(); };
                using var old = Password();
                using var next = Password("another long sentence");
                Assert.Throws<Crash>(() => vault.ChangePassword(old, next, false, Cheap));
            }
            var opened = new[] { Words, "another long sentence" }.Where(password => { try { using var vault = Open(path, password); return FileOf(vault, id).SequenceEqual(new byte[] { 1, 2, 3 }); } catch (Problem) { return false; } });
            Assert.NotEmpty(opened);
        }
    }

    /// <summary>A second recovery code gives the vault a new key, and the password stays. After an interruption both files open, with different keys.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_interrupted_new_recovery_code_loses_nothing_and_keeps_the_old_code(bool unfinishedIsLater)
    {
        using var one = Create(VaultPath);
        string first = AddKey(one, "first", [1, 2, 3]), there = File("other PC.sshvault");
        char[] code;
        using (var password = Password()) code = CodeOf(one, password);
        IO.Copy(VaultPath, there);
        using var two = Again(one, there);
        // This one is only in the unfinished file, once the cloud program has brought the vault of the other PC.
        string own = AddKey(one, "own", [7, 8, 9]), third = AddKey(two, "third", [4, 5, 6]);
        if (!unfinishedIsLater) for (int more = 0; more < 3; more++) AddKey(two, "more " + more);
        one.Step = step => { if (step == "replace") throw new Crash(); };
        using (var password = Password()) Assert.Throws<Crash>(() => { CodeOf(one, password); });
        IO.Copy(there, VaultPath, true);
        Assert.True(IO.Exists(VaultPath + VaultDisk.New));
        void Whole(Vault vault)
        {
            Assert.Equal([1, 2, 3], FileOf(vault, first));
            Assert.Equal([4, 5, 6], FileOf(vault, third));
            Assert.Equal([7, 8, 9], FileOf(vault, own));
        }
        using (var found = Open(VaultPath))
        {
            Assert.Equal(OpenedFrom.Unfinished, found.From);
            Whole(found);
            AddKey(found, "fourth");
        }
        using (var last = Open(VaultPath)) Whole(last);
        using var byPaper = Vault.OpenWithRecoveryCode(VaultPath, code);
        Whole(byPaper);
    }

    /// <summary>A change counts once it is in place. Until then what opened the vault before opens it, and the person can go on working in it.</summary>
    [Theory]
    [InlineData("password")]
    [InlineData("another code")]
    [InlineData("no code")]
    public void After_an_interrupted_change_of_password_or_code_the_ones_from_before_count(string change)
    {
        const string late = "another long sentence";
        char[] code;
        using (var vault = Create(VaultPath))
        {
            AddKey(vault, "home");
            using Secret password = Password(), next = Password(late);
            code = CodeOf(vault, password);
            vault.Step = step => { if (step == "replace") throw new Crash(); };
            Assert.Throws<Crash>(() =>
            {
                if (change == "password") vault.ChangePassword(password, next, false, Cheap);
                else if (change == "no code") vault.EndRecoveryCode(password);
                else CodeOf(vault, password);
            });
        }
        Assert.True(IO.Exists(VaultPath + VaultDisk.New));
        if (change == "password") Assert.Equal(Reason.NotInPlaceYet, Fails(() => Open(VaultPath, late).Dispose()));
        Assert.Equal(Reason.WrongPassword, Fails(() => Open(VaultPath, "something else").Dispose()));
        using (var byPaper = Vault.OpenWithRecoveryCode(VaultPath, code)) Assert.Equal(["home"], Names(byPaper));
        using (var opened = Open(VaultPath))
        {
            // The other PC and the look every few seconds see the same vault as this one.
            Assert.Equal(OnDrive.Same, opened.Refresh());
            opened.Change(_ => { });
            Assert.Equal(OnDrive.Same, opened.Refresh());
            AddKey(opened, "later");
        }
        Assert.False(IO.Exists(VaultPath + VaultDisk.New));
        using var again = Open(VaultPath);
        Assert.Equal((OpenedFrom.Vault, 2), (again.From, Names(again).Length));
        using var paper = Vault.OpenWithRecoveryCode(VaultPath, code);
    }

    /// <summary>A lock takes the paper away while its code is being kept. The change comes to its end all the same.</summary>
    [Fact]
    public void A_code_is_kept_also_when_its_paper_goes_meanwhile()
    {
        using var vault = Create(VaultPath);
        using var password = Password();
        CodeOf(vault, password);
        var code = vault.PrepareRecoveryCode(password);
        char[] letters = code.Letters.ToArray();
        vault.Step = step => { if (step == "write") code.Dispose(); };
        vault.Keep(code);
        vault.Step = null!;
        using (var opened = Vault.OpenWithRecoveryCode(VaultPath, letters)) Assert.Equal(2, opened.Recovery?.Number);
        Assert.Equal(OnDrive.Same, vault.Refresh());
        var gone = vault.PrepareRecoveryCode(password);
        gone.Dispose();
        Assert.Throws<ObjectDisposedException>(() => vault.Keep(gone));
        Assert.False(IO.Exists(VaultPath + VaultDisk.New));
        using var again = Vault.OpenWithRecoveryCode(VaultPath, letters);
    }

    [Fact]
    public void A_save_that_is_refused_leaves_nothing_of_its_own_and_everything_of_others()
    {
        using var vault = Create(VaultPath);
        string fresh = VaultPath + VaultDisk.New;
        foreach (var error in new Exception[] { new IOException(), new ObjectDisposedException("key"), new Problem(Reason.Damaged) })
        {
            vault.Step = step => { if (step == "replace") throw error; };
            Assert.Equal(error is IOException ? typeof(Problem) : error.GetType(), Record.Exception(() => AddKey(vault, "no"))?.GetType());
            Assert.False(IO.Exists(fresh));
            // An earlier program left it. It may be the only whole copy.
            vault.Step = step => { if (step == "write") throw error; };
            IO.WriteAllBytes(fresh, [1]);
            Assert.NotNull(Record.Exception(() => AddKey(vault, "no")));
            Assert.True(IO.Exists(fresh));
            IO.Delete(fresh);
        }
        vault.Step = null!;
        Assert.Empty(vault.Entries);
    }

    /// <summary>A stick can be pulled right after the new vault took its place. Then the new password counts, and nobody may read that nothing was changed.</summary>
    [Theory]
    [InlineData("flush")]
    [InlineData("compare")]
    public void After_the_replacement_a_save_counts_whatever_the_drive_does(string moment)
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Windows doesn't move a folder with an open file."); return; }
        string folder = Directory.CreateDirectory(File("stick")).FullName, path = Path.Combine(folder, "a.sshvault");
        using var vault = Create(path);
        AddKey(vault, "home");
        vault.Step = step => { if (step == moment) { vault.Step = null!; Directory.Move(folder, folder + ".pulled"); } };
        using (Secret now = Password(), next = Password("another long sentence")) vault.ChangePassword(now, next, false, Cheap);
        Assert.Equal(OnDrive.Gone, vault.Refresh());
        Directory.Move(folder + ".pulled", folder);
        Assert.Equal(OnDrive.Same, vault.Refresh());
        // The copy with the password from before goes as soon as the stick is there again.
        Assert.False(IO.Exists(path + VaultDisk.Previous));
        using var opened = Open(path, "another long sentence");
        Assert.Equal(["home"], Names(opened));
    }

    /// <summary>A lock clears the key while something else reads it. Nobody may get one that is half cleared, because a vault under such a key would be lost.</summary>
    [Fact]
    public async Task A_key_is_whole_or_an_error()
    {
        byte[] bytes = Some(VaultKey.Size);
        for (int round = 0; round < 3000; round++)
        {
            var key = new VaultKey(bytes);
            using var together = new Barrier(2);
            var ends = Task.Run(() => { together.SignalAndWait(); key.Dispose(); }, TestContext.Current.CancellationToken);
            together.SignalAndWait();
            try
            {
                for (int i = 0; i < 20; i++)
                {
                    using var copy = key.Open();
                    Assert.Equal(bytes, copy.Bytes.ToArray());
                }
            }
            catch (ObjectDisposedException) { }
            await ends;
        }
    }

    [Fact]
    public void An_open_vault_says_when_its_file_is_gone_or_broken_and_the_next_save_brings_it_back()
    {
        using var vault = Create(VaultPath);
        AddKey(vault, "a");
        byte[] whole = System.IO.File.ReadAllBytes(VaultPath);
        System.IO.File.Delete(VaultPath);
        Assert.Equal(OnDrive.Gone, vault.Refresh());
        foreach (byte[] broken in new[] { [], whole[..^1], whole[..20], Some(5000), [.. whole[..^40], .. Some(40)] })
        {
            System.IO.File.WriteAllBytes(VaultPath, broken);
            Assert.Equal(OnDrive.Broken, vault.Refresh());
            Assert.Equal(["a"], Names(vault));
        }
        System.IO.File.WriteAllBytes(VaultPath, whole);
        Assert.Equal(OnDrive.Same, vault.Refresh());
        System.IO.File.WriteAllBytes(VaultPath, whole[..^1]);
        AddKey(vault, "b");
        using (var again = Open(VaultPath)) Assert.Equal(["a", "b"], Names(again));
        System.IO.File.Delete(VaultPath);
        AddKey(vault, "c");
        using (var again = Open(VaultPath)) Assert.Equal(["a", "b", "c"], Names(again));
        System.IO.File.Delete(VaultPath);
        Create(File("other.sshvault")).Dispose();
        System.IO.File.Move(File("other.sshvault"), VaultPath);
        Assert.Equal(Reason.OtherVault, Fails(() => vault.Refresh()));
        Assert.Equal(["a", "b", "c"], Names(vault));
    }

    [Fact]
    public void Changes_of_two_PCs_come_together()
    {
        using var one = Create(VaultPath);
        AddKey(one, "start");
        using var two = Again(one);
        AddKey(one, "from one");
        AddKey(two, "from two");
        Assert.Equal(["from one", "from two", "start"], Names(two));
        Assert.Equal(OnDrive.Changed, one.Refresh());
        Assert.Equal(OnDrive.Same, one.Refresh());
        Assert.Equal(Names(two), Names(one));
    }

    [Fact]
    public void A_vault_exchanged_by_a_cloud_program_in_the_middle_of_a_save_is_not_lost()
    {
        foreach (string moment in new[] { "write", "replace", "flush", "compare" })
        {
            string path = File("cloud-" + moment + ".sshvault"), other = File("other-" + moment + ".sshvault");
            using var one = Create(path);
            AddKey(one, "start");
            IO.Copy(path, other);
            using var two = Again(one, other);
            AddKey(two, "from two");
            bool once = false;
            one.Step = step =>
            {
                if (step != moment || once) return;
                once = true;
                IO.Copy(other, path, true);
            };
            AddKey(one, "from one");
            Assert.True(once);
            using var last = Again(one);
            Assert.Equal(["from one", "from two", "start"], Names(last));
        }
    }

    [Fact]
    public async Task Many_changes_at_the_same_time_all_arrive()
    {
        using var one = Create(VaultPath);
        using var two = Again(one);
        await Task.WhenAll(Enumerable.Range(0, 24).Select(number => Task.Run(() => AddKey(number % 2 == 0 ? one : two, $"k{number}"))));
        using var last = Again(one);
        Assert.Equal(24, Names(last).Length);
    }

    [Fact]
    public void When_the_vault_got_a_new_key_elsewhere_its_password_brings_both_together()
    {
        using var one = Create(VaultPath);
        string shared = AddKey(one, "shared", [9]);
        using var two = Again(one);
        using (var old = Password())
        using (var next = Password("another long sentence")) one.ChangePassword(old, next, false, Cheap);
        AddKey(one, "after the change");
        Assert.Equal(Reason.KeyChangedElsewhere, Fails(() => AddKey(two, "waiting")));
        using (var wrong = Password()) Assert.Equal(Reason.WrongPassword, Fails(() => two.Rejoin(wrong)));
        Assert.Equal(["shared"], Names(two));
        using (var next = Password("another long sentence")) two.Rejoin(next);
        AddKey(two, "waiting");
        using var last = Open(VaultPath, "another long sentence");
        Assert.Equal(["after the change", "shared", "waiting"], Names(last));
        Assert.Equal([9], FileOf(last, shared));
    }

    [Fact]
    public void Another_vault_under_the_same_name_is_never_overwritten()
    {
        using var one = Create(VaultPath);
        Create(File("other.sshvault")).Dispose();
        IO.Copy(File("other.sshvault"), VaultPath, true);
        byte[] before = IO.ReadAllBytes(VaultPath);
        Assert.Equal(Reason.OtherVault, Fails(() => AddKey(one, "new")));
        Assert.Equal(before, IO.ReadAllBytes(VaultPath));
    }

    [Fact]
    public void A_broken_or_vanished_vault_is_written_again()
    {
        using var vault = Create(VaultPath);
        AddKey(vault, "a");
        IO.WriteAllBytes(VaultPath, IO.ReadAllBytes(VaultPath)[..^20]);
        AddKey(vault, "b");
        IO.Delete(VaultPath);
        AddKey(vault, "c");
        using var last = Open(VaultPath);
        Assert.Equal(["a", "b", "c"], Names(last));
    }

    [Fact]
    public void A_broken_vault_opens_from_the_copy_beside_it_and_says_so()
    {
        using (var vault = Create(VaultPath)) { AddKey(vault, "a"); AddKey(vault, "b"); }
        IO.WriteAllBytes(VaultPath, IO.ReadAllBytes(VaultPath)[..^20]);
        using var found = Open(VaultPath);
        Assert.Equal(OpenedFrom.Previous, found.From);
        Assert.Equal(["a"], Names(found));
    }

    [Fact]
    public void An_older_copy_put_in_its_place_is_recognised()
    {
        using var vault = Create(VaultPath);
        AddKey(vault, "a");
        byte[] older = IO.ReadAllBytes(VaultPath);
        AddKey(vault, "b");
        var seen = vault.Data.LastSave;
        IO.WriteAllBytes(VaultPath, older);
        using var found = Again(vault);
        Assert.False(found.Data.Knows(seen));
        Assert.True(vault.Data.Knows(found.Data.LastSave));
    }

    [Fact]
    public void A_folder_that_is_gone_is_said_and_nothing_changes()
    {
        string folder = Directory.CreateDirectory(File("stick")).FullName;
        using var vault = Create(Path.Combine(folder, "v.sshvault"));
        AddKey(vault, "a");
        Directory.Delete(folder, true);
        Assert.Equal(Reason.Missing, Fails(() => AddKey(vault, "b")));
        Assert.Equal(["a"], Names(vault));
    }

    /// <summary>A scanner or a cloud program holds the copy from before. A folder in its place can't be deleted as a file either.</summary>
    [Fact]
    public void A_new_password_counts_also_when_the_copy_from_before_is_held_and_that_goes_later()
    {
        using var vault = Create(VaultPath);
        AddKey(vault, "home");
        string old = VaultPath + VaultDisk.Previous;
        byte[] before = [];
        vault.Step = step =>
        {
            if (step != "forget") return;
            before = IO.ReadAllBytes(old);
            IO.Delete(old);
            Directory.CreateDirectory(old);
        };
        using (Secret now = Password(), next = Password("another long sentence")) vault.ChangePassword(now, next, false, Cheap);
        vault.Step = null!;
        Open(VaultPath, "another long sentence").Dispose();
        Directory.Delete(old);
        IO.WriteAllBytes(old, before);
        Assert.Equal(OnDrive.Same, vault.Refresh());
        Assert.False(IO.Exists(old));
        // It is held once more, and the next save comes before the next look. That copy opens with what counts now, so it stays.
        vault.Step = step => { if (step == "forget") { IO.Delete(old); Directory.CreateDirectory(old); } };
        using (Secret now = Password("another long sentence"), next = Password("a third long sentence")) vault.ChangePassword(now, next, false, Cheap);
        vault.Step = null!;
        Directory.Delete(old);
        AddKey(vault, "newer");
        vault.Refresh();
        vault.ForgetOld();
        Assert.True(IO.Exists(old));
    }

    [Fact]
    public void What_a_crash_left_of_the_old_password_goes_after_the_next_opening()
    {
        using (var vault = Create(VaultPath))
        {
            AddKey(vault, "home");
            vault.Step = step => { if (step == "forget") throw new Crash(); };
            using Secret now = Password(), next = Password("another long sentence");
            Assert.Throws<Crash>(() => vault.ChangePassword(now, next, false, Cheap));
        }
        Assert.True(IO.Exists(VaultPath + VaultDisk.Previous));
        using var opened = Open(VaultPath, "another long sentence");
        Assert.Equal(OpenedFrom.Vault, opened.From);
        opened.ForgetOld();
        Assert.False(IO.Exists(VaultPath + VaultDisk.Previous));
    }
}

/// <summary>The rule that puts copies together: any order gives the same, and nothing is lost.</summary>
public class JoinTests
{
    private static KeyEntry Key(string name) => new() { Name = name };

    private static VaultData With(VaultData data, string id, IEnumerable<EntryVersion> seen, KeyEntry? key)
    {
        var made = new Entry { Id = id, Versions = [EntryVersion.After(seen, key, null, default)] };
        return VaultData.Join(data, new() { Entries = [made] });
    }

    private static string Shape(VaultData data) => System.Text.Json.JsonSerializer.Serialize(data, VaultJson.Default.VaultData);

    [Fact]
    public void Any_order_gives_the_same_and_no_unseen_change_is_lost()
    {
        var random = new Random(20261224);
        for (int round = 0; round < 400; round++)
        {
            var copies = new VaultData[3];
            Array.Fill(copies, new VaultData());
            var latest = new Dictionary<string, string>();
            for (int step = 0; step < 30; step++)
            {
                int at = random.Next(3);
                var entries = copies[at].Entries;
                switch (random.Next(5))
                {
                    case 0: copies[at] = With(copies[at], "e" + round + "-" + step, [], Key("new " + step)); break;
                    case 1 when entries.Length > 0: { var entry = entries[random.Next(entries.Length)]; copies[at] = With(copies[at], entry.Id, entry.Versions, Key("changed " + step)); break; }
                    case 2 when entries.Length > 0: { var entry = entries[random.Next(entries.Length)]; copies[at] = With(copies[at], entry.Id, entry.Versions, null); break; }
                    case 3: copies[at] = VaultData.Join(copies[at], copies[random.Next(3)]); break;
                    default: copies[at] = copies[at].Saved(default); break;
                }
            }
            var all = copies.SelectMany(copy => copy.Entries).SelectMany(entry => entry.Versions).DistinctBy(version => version.Id).ToArray();
            string one = Shape(VaultData.Join(VaultData.Join(copies[0], copies[1]), copies[2])), two = Shape(VaultData.Join(copies[2], VaultData.Join(copies[1], copies[0])));
            Assert.Equal(one, two);
            var joined = VaultData.Join(VaultData.Join(copies[0], copies[1]), copies[2]);
            Assert.Equal(one, Shape(VaultData.Join(joined, copies[random.Next(3)])));
            // Every state is there, or one that knew it.
            var kept = joined.Entries.SelectMany(entry => entry.Versions).SelectMany(version => version.Replaces.Append(version.Id)).ToHashSet();
            Assert.All(all, version => Assert.Contains(version.Id, kept));
        }
    }

    [Fact]
    public void Both_changed_asks_and_removed_gives_way_to_changed()
    {
        var start = With(new(), "e", [], Key("old"));
        var seen = start.Entries[0].Versions;
        var one = With(start, "e", seen, Key("one"));
        var two = With(start, "e", seen, Key("two"));
        var both = VaultData.Join(one, two).Entries[0];
        Assert.Equal(["one", "two"], both.Choices.Select(version => version.Key!.Name).Order());
        var decided = With(VaultData.Join(one, two), "e", both.Versions, Key("two")).Entries[0];
        Assert.Empty(decided.Choices);
        Assert.Equal("two", decided.Current.Key!.Name);
        var removed = VaultData.Join(With(start, "e", seen, null), one).Entries[0];
        Assert.False(removed.IsRemoved);
        Assert.Equal("one", removed.Current.Key!.Name);
        Assert.Empty(removed.Choices);
        var same = VaultData.Join(one, With(start, "e", seen, Key("one"))).Entries[0];
        Assert.Empty(same.Choices);
    }
}
