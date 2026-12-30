using IO = System.IO.File;

namespace SshManager.Tests;

public class BackupTests : Samples
{
    private static readonly DateTime Now = new(2026, 12, 24, 22, 0, 0);

    [Fact]
    public void A_backup_opens_and_brings_everything_back()
    {
        string folder = Directory.CreateDirectory(File("Backups")).FullName;
        byte[] file = Some(500);
        using var vault = Create(VaultPath);
        string id = AddKey(vault, "home", file);
        var backup = Backups.Make(vault, folder, Now);
        Assert.Equal("Personal keys 2026-12-24 22-00-00.sshvault", Path.GetFileName(backup.Path));
        Assert.Equal(Now.AddSeconds(1), Backups.Make(vault, folder, Now).At);
        IO.WriteAllText(Path.Combine(folder, "Personal keys 2020-01-01 00-00-00.sshvault"), "something of the person that is not ours");
        using var opened = Open(backup.Path);
        Assert.Equal(file, FileOf(opened, id));
        Assert.Equal(2, Backups.List(vault, folder).Count);
        Assert.Equal(3, Directory.GetFiles(folder).Length);
        Assert.Equal(Reason.Missing, Fails(() => Backups.Make(vault, File("stick"), Now)));
        // A folder that is there and shows nothing says so, and nobody takes it for an empty one.
        if (OperatingSystem.IsWindows()) return;
        IO.SetUnixFileMode(folder, UnixFileMode.None);
        try { Assert.Equal(Reason.CannotRead, Fails(() => Backups.List(vault, folder))); }
        finally { IO.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }

    [Fact]
    public void A_broken_vault_is_never_the_backup()
    {
        string folder = Directory.CreateDirectory(File("Backups")).FullName;
        using var vault = Create(VaultPath);
        AddKey(vault, "home");
        IO.WriteAllBytes(VaultPath, new byte[300]);
        using var opened = Again(vault, Backups.Make(vault, folder, Now).Path);
        Assert.Equal(["home"], Names(opened));
    }

    [Fact]
    public void Many_backups_of_one_afternoon_do_not_push_out_older_ones()
    {
        var all = new List<Backup>();
        for (int day = 0; day < 500; day++) all.Add(new($"day {day}", Now.AddDays(-day).AddHours(-3), 1));
        for (int minute = 0; minute < 200; minute++) all.Add(new($"minute {minute}", Now.AddMinutes(-minute), 1));
        all.Add(new("wrong clock", Now.AddYears(3), 1));
        var kept = Backups.Keep(all, Now).Select(backup => backup.Path).ToArray();
        Assert.Equal(1 + 10 + 6 + 11, kept.Length);
        Assert.Contains("wrong clock", kept);
        Assert.Contains("minute 9", kept);
        Assert.DoesNotContain("minute 10", kept);
        Assert.Contains("day 6", kept);
        Assert.Contains("day 24", kept);
        Assert.Contains("day 327", kept);
    }

    [Fact]
    public void An_automatic_backup_takes_away_only_automatic_ones()
    {
        string folder = Directory.CreateDirectory(File("Backups")).FullName;
        using var vault = Create(VaultPath);
        AddKey(vault, "home");
        // Fourteen on one day, by hand and by itself in turn.
        for (int minute = 0; minute < 28; minute++) Backups.Make(vault, folder, Now.AddMinutes(minute), minute % 2 == 1);
        var there = Backups.List(vault, folder);
        Assert.Equal((14, 10), (there.Count(backup => !backup.IsAutomatic), there.Count(backup => backup.IsAutomatic)));
        Assert.EndsWith("22-27-00 automatic.sshvault", there[0].Path);
    }

    [Fact]
    public void Backups_from_before_a_new_password_go_only_when_a_newer_one_has_everything()
    {
        string folder = Directory.CreateDirectory(File("Backups")).FullName, stranger = Path.Combine(folder, "Personal keys 2026-01-01 00-00-00.sshvault"), broken = Path.Combine(folder, "Personal keys 2026-01-02 00-00-00.sshvault");
        using var vault = Create(VaultPath);
        AddKey(vault, "home");
        var first = Backups.Make(vault, folder, Now);
        using (var other = Create(File("other.sshvault"))) IO.Copy(other.Path, stranger);
        Assert.Empty(Backups.WithOldKey(vault, folder));
        using (Secret old = Password(), next = Password("another river on paper")) vault.ChangePassword(old, next, false, PasswordCost.Least);
        Assert.Equal([first.Path], Backups.WithOldKey(vault, folder).Select(backup => backup.Path));
        Assert.Equal(Reason.NotInBackup, Fails(() => Backups.DeleteOld(vault, folder)));
        var second = Backups.Make(vault, folder, Now.AddHours(1));
        AddKey(vault, "newer");
        // The newer backup doesn't know the last change yet.
        Assert.Equal(Reason.NotInBackup, Fails(() => Backups.DeleteOld(vault, folder)));
        Assert.True(IO.Exists(first.Path));
        var third = Backups.Make(vault, folder, Now.AddHours(2));
        byte[] bad = IO.ReadAllBytes(third.Path);
        bad[^1] ^= 1;
        IO.WriteAllBytes(broken, bad);
        if (!OperatingSystem.IsWindows())
        {
            // What the drive doesn't let go is named, and nobody believes that it is gone.
            IO.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            var (none, left) = Backups.DeleteOld(vault, folder);
            IO.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Assert.Empty(none);
            Assert.Equal([first.Path], left.Select(backup => backup.Path));
        }
        Assert.Equal([first.Path], Backups.DeleteOld(vault, folder).Gone.Select(backup => backup.Path));
        Assert.Equal(new[] { stranger, broken, second.Path, third.Path }.Order(), Directory.GetFiles(folder).Order());
    }

    [Fact]
    public void A_backup_from_a_stick_becomes_the_vault_of_this_PC_and_stays_a_backup()
    {
        string folder = Directory.CreateDirectory(File("stick")).FullName, here = File("this PC.sshvault");
        string id;
        Backup backup;
        using (var vault = Create(VaultPath)) { id = AddKey(vault, "home", [4, 2]); backup = Backups.Make(vault, folder, Now); }
        IO.Delete(VaultPath);
        byte[] before = IO.ReadAllBytes(backup.Path);
        using var opened = Open(backup.Path);
        using (var moved = opened.CopyTo(here))
        {
            Assert.Equal((here, OpenedFrom.Vault), (moved.Path, moved.From));
            AddKey(moved, "newer");
            Assert.Equal([backup.Path], Backups.List(moved, folder).Select(one => one.Path));
        }
        Assert.Equal(before, IO.ReadAllBytes(backup.Path));
        using (var again = Open(here))
        {
            Assert.Equal(["home", "newer"], Names(again));
            Assert.Equal([4, 2], FileOf(again, id));
        }
        byte[] own = IO.ReadAllBytes(here);
        Assert.Equal(Reason.AlreadyThere, Fails(() => opened.CopyTo(here)));
        Assert.Equal(own, IO.ReadAllBytes(here));
        // The copy from before the last save of a vault that is gone may be all that the person has left of it.
        IO.WriteAllBytes(File("gone.sshvault.previous"), own);
        Assert.Equal(Reason.AlreadyThere, Fails(() => opened.CopyTo(File("gone.sshvault"))));
        Assert.Equal(own, IO.ReadAllBytes(File("gone.sshvault.previous")));
    }

    [Fact]
    public void A_backup_shows_what_differs_and_brings_back_a_removed_key_for_good()
    {
        string folder = Directory.CreateDirectory(File("Backups")).FullName;
        using var vault = Create(VaultPath);
        using var second = Again(vault);
        string lost = AddKey(vault, "lost", [7, 7]), stays = AddKey(vault, "stays");
        string server = "";
        vault.Change(draft => server = draft.Add(new ServerEntry { Name = "nas", Address = "nas.example.net", Login = "me", Key = lost }));
        using var backup = Again(vault, Backups.Make(vault, folder, Now).Path);
        Assert.Empty(new Comparison(vault, backup).Lines);
        vault.Change(draft => { draft.Remove(vault.Find(lost)!); draft.Change(vault.Find(stays)!, vault.Find(stays)!.Current.Key! with { Name = "stays, renamed" }); });
        AddKey(vault, "newer");
        second.Refresh();
        var compared = new Comparison(vault, backup);
        Assert.Equal([(Difference.OnlyThere, "lost"), (Difference.OnlyHere, "newer"), (Difference.Changed, "stays")], compared.Lines.Select(line => (line.Kind, line.Name)));
        Assert.True(compared.Lines[0].WasRemovedHere);
        compared.Take(compared.Lines.Take(1));
        Assert.Equal([7, 7], FileOf(vault, lost));
        // The other PC still knows the removal. The key stays, because bringing it back is newer.
        AddKey(second, "from the other PC");
        vault.Refresh();
        Assert.Contains("lost", Names(vault));
        Assert.Equal(lost, vault.Find(server)!.Current.Server!.Key);
    }

    /// <summary>What the person chose can lie in several backups. It comes with one save, so nothing can stop between two of them.</summary>
    [Fact]
    public void Things_from_several_backups_come_together()
    {
        string folder = Directory.CreateDirectory(File("Backups")).FullName;
        using var vault = Create(VaultPath);
        string key = AddKey(vault, "first", [1]);
        using var early = Again(vault, Backups.Make(vault, folder, Now).Path);
        vault.Change(draft => draft.Remove(vault.Find(key)!));
        string server = "";
        vault.Change(draft => server = draft.Add(new ServerEntry { Name = "nas", Address = "nas.example.net", Login = "me", Key = key }));
        using var late = Again(vault, Backups.Make(vault, folder, Now.AddHours(1)).Path);
        vault.Change(draft => draft.Remove(vault.Find(server)!));
        long saves = vault.Data.LastSave.Number;
        Comparison one = new(vault, late), two = new(vault, early);
        Comparison.Take(vault, [(one, one.Lines.Single(line => line.Name == "nas")), (two, two.Lines.Single(line => line.Name == "first"))]);
        Assert.Equal(saves + 1, vault.Data.LastSave.Number);
        Assert.Equal([1], FileOf(vault, key));
        Assert.Equal(key, vault.Find(server)!.Current.Server!.Key);
    }

    /// <summary>In Windows many ways can lead to one file. The vault itself must not pass for a backup of itself on any of them.</summary>
    [Fact]
    public void A_vault_is_no_backup_of_itself_on_another_way_to_its_folder()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("The number of a file is asked only in Windows."); return; }
        string folder = Directory.CreateDirectory(File("Backups")).FullName, way = File("Other way");
        using (var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{way}\" \"{folder}\"") { CreateNoWindow = true })!) made.WaitForExit();
        using var vault = Create(VaultPath);
        AddKey(vault, "home");
        var first = Backups.Make(vault, folder, Now);
        using var opened = Again(vault, first.Path);
        try
        {
            Assert.Empty(Backups.List(opened, way));
            Assert.Single(Backups.List(vault, way));
        }
        // .NET takes such a way for a drive when it deletes the folder around it, and Windows Server refuses that. If this fails too, the end of the test names the folder that is left, and what the check itself said stays readable.
        finally { try { Directory.Delete(way); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { } }
    }

    [Fact]
    public void Entries_of_another_vault_come_with_their_files_and_find_their_key()
    {
        using var mine = Create(VaultPath);
        using var other = Create(File("other.sshvault"), "another long sentence");
        string shared = AddKey(mine, "shared");
        string theirs = AddKey(other, "shared"), key = AddKey(other, "extra", [5], "words");
        other.Change(draft => { draft.Add(new ServerEntry { Name = "a", Address = "a", Login = "me", Key = key }); draft.Add(new ServerEntry { Name = "b", Address = "b", Login = "me", Key = theirs }); });
        var compared = new Comparison(mine, other);
        Assert.False(compared.IsSameVault);
        Assert.Equal(["extra", "a", "b"], compared.Lines.Select(line => line.Name));
        compared.Take(compared.Lines);
        Assert.Empty(new Comparison(mine, other).Lines);
        var extra = mine.Entries.Single(entry => entry.Current.Key?.Name == "extra");
        Assert.Equal([5], FileOf(mine, extra.Id));
        Assert.Equal([extra.Id, shared], mine.Entries.Where(entry => entry.Current.Server is not null).OrderBy(entry => entry.Current.Server!.Name).Select(entry => entry.Current.Server!.Key!));
    }

    /// <summary>Somebody opens a backup and goes on working in it. From then on that file is the vault, and it saves nobody from a broken drive.</summary>
    [Fact]
    public void A_backup_that_was_opened_is_not_its_own_backup()
    {
        string folder = Directory.CreateDirectory(File("Backups")).FullName;
        string path;
        using (var vault = Create(VaultPath))
        {
            AddKey(vault, "home");
            path = Backups.Make(vault, folder, Now, isAutomatic: true).Path;
        }
        using var opened = Open(path);
        string id = AddKey(opened, "newer");
        Assert.Empty(Backups.List(opened, folder));
        Assert.Equal(Reason.NotInBackup, Fails(() => Backups.DeleteOld(opened, folder)));
        IO.WriteAllText(File("id_newer"), "private file of newer");
        Assert.Equal(Reason.NotInBackup, Fails(() => KeysOnPc.PutAway(opened, new(File("id_newer"), id, false, true), path)));
        // Its own backups have the name of the vault, and the open file never goes with the ones that are too many.
        for (int hour = 1; hour < 20; hour++) Backups.Make(opened, folder, Now.AddMinutes(hour), isAutomatic: true);
        Assert.Equal(10, Backups.List(opened, folder).Count);
        Assert.All(Backups.List(opened, folder), backup => Assert.Equal("Personal keys", Backups.Read(backup.Path)!.Value.Name));
        Assert.True(IO.Exists(path));
        // Without the vault they are only files, and each one can be opened.
        Assert.Equal(11, Backups.List(opened.Id, folder).Count);
    }
}
