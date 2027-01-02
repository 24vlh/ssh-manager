using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IO = System.IO.File;

namespace SshManager.Tests;

public class VaultTests : Samples
{
    [Fact]
    public void A_file_comes_back_byte_for_byte_with_the_password_alone()
    {
        byte[] file = Some(3000), empty = [];
        string id, none;
        using (var vault = Create(VaultPath)) (id, none) = (AddKey(vault, "home", file, "words"), AddKey(vault, "none", empty));
        string moved = File("elsewhere.sshvault");
        IO.Move(VaultPath, moved);
        using var again = Open(moved);
        Assert.Equal(file, FileOf(again, id));
        Assert.Equal(empty, FileOf(again, none));
        using var passphrase = again.Read(again.Find(id)!.Current.Key!.Passphrase!);
        Assert.Equal("words", Encoding.UTF8.GetString(passphrase.Bytes));
        Assert.Equal(OpenedFrom.Vault, again.From);
    }

    [Fact]
    public void A_wrong_password_and_a_file_that_is_no_vault_are_told_apart()
    {
        Create(VaultPath).Dispose();
        Assert.Equal(Reason.WrongPassword, Fails(() => Open(VaultPath, "copper lantern orbis")));
        Assert.Equal(Reason.Missing, Fails(() => Open(File("no.sshvault"))));
        IO.WriteAllText(File("text.sshvault"), "just some text that is long enough");
        Assert.Equal(Reason.NotAVault, Fails(() => Open(File("text.sshvault"))));
        byte[] newer = IO.ReadAllBytes(VaultPath);
        newer[8] = 3;
        IO.WriteAllBytes(File("newer.sshvault"), newer);
        Assert.Equal(Reason.MadeByNewerVersion, Fails(() => Open(File("newer.sshvault"))));
        Assert.Equal(Reason.AlreadyThere, Fails(() => Create(VaultPath)));
    }

    [Fact]
    public void The_same_password_typed_with_composed_letters_opens_the_vault()
    {
        Create(VaultPath, "cafe\u0301 lantern orbit").Dispose();
        Open(VaultPath, "café lantern orbit").Dispose();
    }

    [Fact]
    public void Every_changed_byte_and_every_cut_is_found()
    {
        using var vault = Create(VaultPath);
        AddKey(vault, "home", Some(40), "p");
        byte[] file = IO.ReadAllBytes(VaultPath);
        var key = vault.Inside.Key;
        VaultFormat.Read(file, key);
        for (int i = 0; i < file.Length; i++)
        {
            byte[] bad = [.. file];
            bad[i] ^= (byte)(1 + RandomNumberGenerator.GetInt32(255));
            Assert.Throws<Problem>(() => VaultFormat.Read(bad, key));
            Assert.Throws<Problem>(() => VaultFormat.Read(file.AsSpan(0, i), key));
        }
        Assert.Throws<Problem>(() => VaultFormat.Read([.. file, 0], key));
    }

    [Fact]
    public void A_changed_door_opens_nothing_and_an_endless_one_is_refused_before_any_work()
    {
        using var vault = Create(VaultPath);
        byte[] file = IO.ReadAllBytes(VaultPath);
        int door = VaultFormat.StartSize + VaultFormat.IdSize + VaultFormat.SaltSize + VaultFormat.CheckSize + 6;
        foreach (var (at, value) in new[] { (door + 2, (byte)255), (door + 4, (byte)1), (door + 4, (byte)41), (door + 8, (byte)9), (door + 8, (byte)0) })
        {
            byte[] bad = [.. file];
            bad[at] = value;
            IO.WriteAllBytes(File("bad.sshvault"), bad);
            Assert.Equal(Reason.Damaged, Fails(() => Open(File("bad.sshvault"))));
        }
        byte[] other = [.. file];
        other[door + 14] ^= 1;
        IO.WriteAllBytes(File("bad.sshvault"), other);
        Assert.Equal(Reason.WrongPassword, Fails(() => Open(File("bad.sshvault"))));
    }

    [Fact]
    public void Nothing_readable_stands_in_the_file()
    {
        using var vault = Create(VaultPath);
        AddKey(vault, "marker-of-this-test", "marker-of-this-test"u8.ToArray(), "marker-of-this-test");
        foreach (string end in new[] { "", VaultDisk.Previous }) Assert.Equal(-1, IO.ReadAllBytes(VaultPath + end).AsSpan().IndexOf("marker"u8));
    }

    [Fact]
    public void Only_a_vault_that_an_older_program_would_harm_gets_the_higher_version()
    {
        using var vault = Create(VaultPath);
        byte Version() => IO.ReadAllBytes(VaultPath)[8];
        string key = "", server = "";
        vault.Change(draft =>
        {
            key = draft.Add(new KeyEntry { Name = "One", PrivateFile = new StoredFile("id", draft.Store("first"u8), 5) });
            server = draft.Add(new ServerEntry { Name = "web", Address = "web.example", Login = "deploy", Key = key });
        });
        Assert.Equal(1, Version());
        vault.Change(draft => draft.Change(vault.Find(key)!, vault.Find(key)!.Current.Key! with { Others = [new(new StoredFile("id.ppk", draft.Store("second"u8), 6))] }));
        Assert.Equal(2, Version());
        using (var again = Open(VaultPath)) using (var second = again.Read(again.Find(key)!.Current.Key!.Others.Single().File.Blob)) Assert.Equal("second"u8, second.Bytes);
        vault.Change(draft => draft.Change(vault.Find(key)!, vault.Find(key)!.Current.Key! with { Others = [], IsLocked = true }));
        Assert.Equal(2, Version());
        vault.Change(draft => draft.Change(vault.Find(key)!, vault.Find(key)!.Current.Key! with { IsLocked = false }));
        Assert.Equal(1, Version());
        vault.Change(draft => draft.Change(vault.Find(server)!, vault.Find(server)!.Current.Server! with { Ask = AskWhen.EveryTime }));
        Assert.Equal(2, Version());
    }

    [Fact]
    public void Fields_of_a_later_version_1_survive_and_missing_ones_get_their_defaults()
    {
        const string json = """
            {"saves":[{"number":4,"id":"a"}],"future":{"x":1},"entries":[
              {"id":"e1","hint":"h","versions":[{"id":"v1","at":"2026-12-24T10:00:00+00:00","key":{"name":"K","colour":"red"}}]},
              {"id":"e2","versions":[{"id":"v2","server":{"name":"S","address":"a","login":"l"}}]},
              {"id":"e3","versions":[{"id":"v3","card":{"n":1}}]}]}
            """;
        var data = JsonSerializer.Deserialize(json, VaultJson.Default.VaultData)!;
        using var key = VaultKey.Random();
        byte[] id = Some(16);
        var read = VaultFormat.Read(VaultFormat.Write(key, new(id, [], data, ImmutableDictionary<string, byte[]>.Empty)), key).Data;
        Assert.Equal("red", read.Entries[0].Current.Key!.More!["colour"].GetString());
        Assert.Equal("h", read.Entries[0].More!["hint"].GetString());
        Assert.Equal(1, read.More!["future"].GetProperty("x").GetInt32());
        Assert.Equal("", read.Entries[0].Current.Key!.Note);
        Assert.Equal((22, 0), (read.Entries[1].Current.Server!.Port, read.Entries[1].Current.Server!.HostKeys.Length));
        Assert.False(read.Entries[2].IsRemoved);
        Assert.Empty(read.Entries[2].Current.Replaces);
    }

    [Fact]
    public void A_recovery_code_opens_the_vault_and_ends_with_the_next_password()
    {
        using var vault = Create(VaultPath);
        string id = AddKey(vault, "home");
        char[] code;
        using (var password = Password()) code = CodeOf(vault, password);
        Assert.Equal(1, Vault.ReadRecovery(VaultPath)!.Value.Number);
        using (var found = Vault.OpenWithRecoveryCode(VaultPath, new string(code).ToLowerInvariant().Replace("-", " ")))
        {
            Assert.True(found.WasOpenedByCode);
            using var next = Password("another long sentence");
            using var prepared = found.ChangePassword(null, next, withCode: true, Cheap)!;
            // The new password counts at once. The vault has no code until the next one is on paper, and says so.
            Assert.Null(found.Recovery);
            Assert.False(IO.Exists(VaultPath + VaultDisk.Previous));
            Assert.Equal(Reason.NoRecoveryCode, Fails(() => Vault.OpenWithRecoveryCode(VaultPath, code)));
            char[] second = prepared.Letters.ToArray();
            found.Keep(prepared);
            Assert.Equal(2, found.Recovery!.Value.Number);
            using var byNew = Vault.OpenWithRecoveryCode(VaultPath, second);
            Assert.Equal(FileOf(vault, id), FileOf(byNew, id));
        }
        Assert.Equal(Reason.WrongRecoveryCode, Fails(() => Vault.OpenWithRecoveryCode(VaultPath, code)));
        Assert.Equal(Reason.WrongPassword, Fails(() => Open(VaultPath)));
        Open(VaultPath, "another long sentence").Dispose();
    }

    [Fact]
    public void A_code_that_is_not_on_paper_yet_changes_nothing()
    {
        using var vault = Create(VaultPath);
        string id = AddKey(vault, "home");
        using var password = Password();
        using (var none = vault.PrepareRecoveryCode(password)) Assert.Equal(1, none.Number);
        Assert.Null(Vault.ReadRecovery(VaultPath));
        char[] first = CodeOf(vault, password);
        byte[] before = IO.ReadAllBytes(VaultPath);
        char[] second;
        using (var prepared = vault.PrepareRecoveryCode(password)) second = prepared.Letters.ToArray();
        Assert.Equal(before, IO.ReadAllBytes(VaultPath));
        Assert.Equal(Reason.WrongRecoveryCode, Fails(() => Vault.OpenWithRecoveryCode(VaultPath, second)));
        Vault.OpenWithRecoveryCode(VaultPath, first).Dispose();
        // What the person changes while the code is on the screen stays.
        using var last = vault.PrepareRecoveryCode(password);
        string more = AddKey(vault, "more");
        char[] third = last.Letters.ToArray();
        vault.Keep(last);
        using var opened = Vault.OpenWithRecoveryCode(VaultPath, third);
        Assert.Equal(FileOf(vault, id), FileOf(opened, id));
        Assert.Equal(FileOf(vault, more), FileOf(opened, more));
        Assert.Equal(Reason.WrongRecoveryCode, Fails(() => Vault.OpenWithRecoveryCode(VaultPath, first)));
    }

    [Fact]
    public void A_code_from_before_another_code_or_password_is_not_kept()
    {
        using var vault = Create(VaultPath);
        using var password = Password();
        using NewRecoveryCode one = vault.PrepareRecoveryCode(password), two = vault.PrepareRecoveryCode(password);
        vault.Keep(one);
        Assert.Equal(Reason.CodeOutdated, Fails(() => vault.Keep(two)));
        using NewRecoveryCode three = vault.PrepareRecoveryCode(password), four = vault.PrepareRecoveryCode(password);
        vault.Keep(three);
        Assert.Equal(Reason.CodeOutdated, Fails(() => vault.Keep(four)));
        using var late = vault.PrepareRecoveryCode(password);
        using var next = Password("another long sentence");
        Assert.Null(vault.ChangePassword(password, next, false, Cheap));
        Assert.Equal(Reason.CodeOutdated, Fails(() => vault.Keep(late)));
        Open(VaultPath, "another long sentence").Dispose();
        // The number goes on, so the papers can be told apart.
        CodeOf(vault, next);
        Assert.Equal(3, vault.Recovery!.Value.Number);
        vault.EndRecoveryCode(next);
        CodeOf(vault, next);
        Assert.Equal(4, vault.Recovery!.Value.Number);
    }

    [Fact]
    public void The_paper_of_another_PC_stays_good()
    {
        using var one = Create(VaultPath);
        using var two = Open(VaultPath);
        using var password = Password();
        using var shown = one.PrepareRecoveryCode(password);
        char[] theirs = CodeOf(two, password);
        Assert.Equal(Reason.CodeOutdated, Fails(() => one.Keep(shown)));
        Vault.OpenWithRecoveryCode(VaultPath, theirs).Dispose();
    }

    [Fact]
    public void A_second_code_or_no_code_gives_the_vault_a_new_key()
    {
        using var vault = Create(VaultPath);
        using var password = Password();
        char[] first = CodeOf(vault, password), second = CodeOf(vault, password);
        Assert.Equal(Reason.WrongRecoveryCode, Fails(() => Vault.OpenWithRecoveryCode(VaultPath, first)));
        Vault.OpenWithRecoveryCode(VaultPath, second).Dispose();
        vault.EndRecoveryCode(password);
        Assert.Equal(Reason.NoRecoveryCode, Fails(() => Vault.OpenWithRecoveryCode(VaultPath, second)));
        using var wrong = Password("wrong wrong wrong");
        Assert.Equal(Reason.WrongPassword, Fails(() => vault.PrepareRecoveryCode(wrong)));
        Assert.Equal(Reason.WrongPassword, Fails(() => vault.Confirm(wrong)));
        Assert.Equal(Reason.WrongPassword, Fails(() => vault.ChangePassword(null, wrong, false, Cheap)));
        Open(VaultPath).Dispose();
    }

    [Fact]
    public void A_locked_vault_gives_nothing()
    {
        var vault = Create(VaultPath);
        string id = AddKey(vault, "home"), blob = vault.Find(id)!.Current.Key!.PrivateFile!.Blob;
        vault.Dispose();
        Assert.Throws<ObjectDisposedException>(() => vault.Read(blob));
        Assert.Throws<ObjectDisposedException>(() => vault.Change(_ => { }));
        using (var password = Password()) Assert.Throws<ObjectDisposedException>(() => vault.Confirm(password));
        // Nobody may take a locked vault for an empty one.
        Assert.Throws<ObjectDisposedException>(() => vault.Entries.Any());
        Assert.Throws<ObjectDisposedException>(() => vault.Data);
        Assert.Throws<ObjectDisposedException>(() => vault.Recovery);
        Assert.Equal(24, id.Length);
        Assert.NotEmpty(vault.Id);
    }

    [Fact]
    public async Task Locking_waits_for_no_save_and_no_drive_that_hangs()
    {
        var vault = Create(VaultPath);
        string blob = vault.Find(AddKey(vault, "home"))!.Current.Key!.PrivateFile!.Blob;
        using ManualResetEventSlim begun = new(), goesOn = new();
        vault.Step = step => { if (step == "flush") { begun.Set(); goesOn.Wait(20_000); } };
        var save = Task.Run(() => AddKey(vault, "late"), TestContext.Current.CancellationToken);
        Assert.True(begun.Wait(20_000));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        vault.Dispose();
        Assert.True(watch.ElapsedMilliseconds < 5_000);
        Assert.Throws<ObjectDisposedException>(() => vault.Read(blob));
        goesOn.Set();
        // What was being written comes to its end.
        await save;
        for (int tries = 0; tries < 100 && vault.Inside.Content.Blobs.Count > 0; tries++) await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Empty(vault.Inside.Content.Blobs);
        using var again = Open(VaultPath);
        Assert.Equal(["home", "late"], Names(again));
    }

    [Fact]
    public void Common_passwords_are_refused()
    {
        foreach (string bad in new[] { "password1234", "Passw0rd", "aaaaaaaaaaaaaaaa", "qwertyuiop123", "1234567890123", "P@$$word123456", "abcabcabcabc" }) Assert.NotNull(PasswordRules.Refuses(bad));
        foreach (string good in new[] { Words, "correct horse battery", "v8#kQ2!zLp0W" }) Assert.Null(PasswordRules.Refuses(good));
    }
}

public class RecoveryCodeTests
{
    [Fact]
    public void Every_single_mistake_and_every_swap_is_found_in_its_group()
    {
        const string letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        char[] code = RecoveryCode.Make();
        Assert.Equal(41, code.Length);
        Assert.Empty(RecoveryCode.Wrong(code));
        for (int at = 0; at < code.Length; at++)
        {
            if (code[at] == '-') continue;
            foreach (char other in letters)
            {
                if (other == code[at]) continue;
                char[] bad = [.. code];
                bad[at] = other;
                Assert.Equal([at / 6 + 1], RecoveryCode.Wrong(bad));
                Assert.False(RecoveryCode.CanBe(at / 6 + 1, bad.AsSpan(at / 6 * 6, 5)));
            }
            if (at % 6 < 4 && code[at] != code[at + 1])
            {
                char[] swapped = [.. code];
                (swapped[at], swapped[at + 1]) = (code[at + 1], code[at]);
                Assert.Equal([at / 6 + 1], RecoveryCode.Wrong(swapped));
            }
        }
        string[] groups = new string(code).Split('-');
        for (int group = 0; group < 7; group++)
        {
            Assert.True(RecoveryCode.CanBe(group + 1, groups[group].ToLowerInvariant()));
            // A group belongs to its place, also when nobody has typed the others yet.
            Assert.False(RecoveryCode.CanBe((group + 1) % 7 + 1, groups[group]));
        }
        Assert.False(RecoveryCode.CanBe(1, groups[0].AsSpan(0, 4)));
        (groups[1], groups[4]) = (groups[4], groups[1]);
        if (groups[1] != groups[4]) Assert.Equal([2, 5], RecoveryCode.Wrong(string.Join('-', groups)));
        Assert.Contains(7, RecoveryCode.Wrong(code.AsSpan(0, 35)));
        Assert.NotEmpty(RecoveryCode.Wrong([.. code, 'A']));
        Assert.Equal(7, RecoveryCode.Wrong("").Count);
    }

    [Fact]
    public void Look_alikes_and_spaces_are_read_right()
    {
        for (int i = 0; i < 50; i++)
        {
            string code = new(RecoveryCode.Make());
            using var one = RecoveryCode.Read(code);
            using var two = RecoveryCode.Read(" " + code.ToLowerInvariant().Replace('0', 'o').Replace('1', 'l').Replace("-", "  ") + "\n");
            Assert.True(one.Bytes.SequenceEqual(two.Bytes));
        }
    }
}
