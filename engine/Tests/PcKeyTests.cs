using IO = System.IO.File;

namespace SshManager.Tests;

public class PcKeyTests : Samples
{
    private const string Pass = "copper lantern";
    private readonly PrivateKey own = PrivateKey.NewEd25519();

    protected override void End() => own.Dispose();

    private byte[] Put(string name, string passphrase = "", string comment = "me")
    {
        using var phrase = Password(passphrase);
        using var file = KeyFile.Write(own, comment, phrase, 4);
        IO.WriteAllBytes(File(name), file.Bytes.ToArray());
        return file.Bytes.ToArray();
    }

    private Vault WithKey(string name, string passphrase = "")
    {
        var vault = Create(VaultPath);
        using var found = KeyImport.Look([File(name)], vault);
        if (passphrase.Length > 0) { using var typed = Password(passphrase); Assert.True(found.Keys[0].Unlock(typed)); }
        vault.Change(draft => found.Keys[0].AddTo(draft, name));
        return vault;
    }

    private string Saved(Vault vault) => Backups.Make(vault, Directory.CreateDirectory(File("backups")).FullName).Path;

    /// <summary>That a file is there says nothing. Only a signature shows that the key works.</summary>
    [Fact]
    public void Every_key_of_a_vault_says_what_it_is_worth()
    {
        using var vault = Create(File("proof.sshvault"));
        using PrivateKey good = PrivateKey.NewEd25519(), other = PrivateKey.NewEd25519(), rsa = PrivateKey.NewRsa();
        byte[] Written(PrivateKey key, string? passphrase = null) { using var typed = passphrase is null ? null : Password(passphrase); using var file = KeyFile.Write(key, "", typed); return file.Bytes.ToArray(); }
        void Add(string name, PrivateKey key, byte[]? file, string? passphrase = null) => vault.Change(draft => draft.Add(new KeyEntry { Name = name, Public = key.Public.Base64, PrivateFile = file is null ? null : Stored(draft, name, file), Passphrase = passphrase is null ? null : draft.Store(System.Text.Encoding.UTF8.GetBytes(passphrase)) }));
        Add("good", good, Written(good));
        Add("rsa, kept passphrase", rsa, Written(rsa, "blue kettle"), "blue kettle");
        Add("asks", good, Written(good, "blue kettle"));
        Add("half", good, null);
        Add("no key", good, "Dear Mira"u8.ToArray());
        Add("another key", good, Written(other));
        Add("wrong passphrase", good, Written(good, "blue kettle"), "red kettle");
        var all = KeyProof.Of(vault).ToDictionary(one => one.Name);
        Assert.Equal((Proof.Good, Proof.Good, Proof.NeedsPassphrase, Proof.PublicOnly), (all["good"].Proof, all["rsa, kept passphrase"].Proof, all["asks"].Proof, all["half"].Proof));
        Assert.Equal((Reason.NotAKey, Reason.KeyDoesNotMatch, Reason.WrongPassphrase), (all["no key"].Why!.Reason, all["another key"].Why!.Reason, all["wrong passphrase"].Why!.Reason));
        Assert.Equal(["another key", "no key", "wrong passphrase"], all.Values.Where(one => one.Proof == Proof.Broken).Select(one => one.Name).Order());
    }

    [Fact]
    public void A_file_that_the_vault_has_can_go_and_come_back()
    {
        byte[] file = Put("id_rsa");
        using var vault = WithKey("id_rsa");
        var there = Assert.Single(KeysOnPc.Look(vault, [Folder]));
        Assert.Equal(new KeyOnPc(File("id_rsa"), vault.Entries.Single().Id, false, true), there);

        KeysOnPc.PutAway(vault, there, Saved(vault));
        Assert.False(IO.Exists(File("id_rsa")));
        // ssh asks the agent for the key of this public file.
        Assert.Equal(own.Public.Line("me") + "\n", IO.ReadAllText(File("id_rsa.pub")));
        Assert.Empty(KeysOnPc.Look(vault, [Folder]));

        KeyExport.Write(vault, vault.Entries.Single().Current.Key!, Folder);
        Assert.Equal(file, IO.ReadAllBytes(File("id_rsa")));
    }

    [Fact]
    public void A_public_file_of_the_person_stays_as_it_is()
    {
        Put("id_rsa");
        IO.WriteAllText(File("id_rsa.pub"), own.Public.Line("written by hand") + "\r\n");
        using var vault = WithKey("id_rsa");
        KeysOnPc.PutAway(vault, Assert.Single(KeysOnPc.Look(vault, [Folder])), Saved(vault));
        Assert.Equal(own.Public.Line("written by hand") + "\r\n", IO.ReadAllText(File("id_rsa.pub")));
    }

    [Fact]
    public void The_same_key_in_another_file_is_named_and_stays()
    {
        Put("id_rsa");
        using var vault = WithKey("id_rsa");
        byte[] other = Put("id_rsa", Pass);
        var there = Assert.Single(KeysOnPc.Look(vault, [Folder]));
        Assert.Equal((true, false), (there.HasPassphrase, there.IsSame));
        Assert.Equal(Reason.NotTheSame, Fails(() => KeysOnPc.PutAway(vault, there, Saved(vault))));
        Assert.Equal(other, IO.ReadAllBytes(File("id_rsa")));
    }

    /// <summary>Another file of the key can go once the vault and a backup have exactly that file too, and not before.</summary>
    [Fact]
    public void Another_file_of_a_key_goes_only_after_it_was_kept()
    {
        Put("id_rsa");
        using var vault = WithKey("id_rsa");
        string before = Saved(vault);
        byte[] other = Put("id_rsa", Pass);
        using (var found = KeyImport.Look([File("id_rsa")], vault)) vault.Change(draft => { Assert.True(found.Keys[0].AddFileTo(draft, vault.Entries.Single().Id)); Assert.False(found.Keys[0].AddFileTo(draft, vault.Entries.Single().Id)); });
        var there = Assert.Single(KeysOnPc.Look(vault, [Folder]));
        Assert.True(there.IsSame);
        Assert.Equal(Reason.NotInBackup, Fails(() => KeysOnPc.PutAway(vault, there, before)));
        KeysOnPc.PutAway(vault, there, Saved(vault));
        Assert.False(IO.Exists(File("id_rsa")));
        var key = vault.Entries.Single().Current.Key!;
        KeyExport.Write(vault, key.With(key.Others.Single()), Folder, withPublic: false);
        Assert.Equal(other, IO.ReadAllBytes(File("id_rsa")));
        Assert.Equal(Proof.Good, KeyProof.Of(vault).Single().Proof);
    }

    /// <summary>Two PCs each take in one more file. Whichever state the person chooses, both files stay.</summary>
    [Fact]
    public void Files_from_two_PCs_and_from_a_copy_stay_together()
    {
        byte[] first = Put("id_rsa");
        using var vault = WithKey("id_rsa");
        using var copy = vault.OpenCopy(Saved(vault));
        void Take(Vault to, string name, string passphrase)
        {
            Put(name, passphrase);
            using var found = KeyImport.Look([File(name)], to);
            to.Change(draft => found.Keys[0].AddFileTo(draft, to.Entries.Single().Id));
        }
        Take(vault, "here", Pass);
        Take(copy, "there", Pass);
        var line = Assert.Single(new Comparison(vault, copy).Lines);
        Assert.Equal(Difference.Changed, line.Kind);

        vault.PutTogether(copy.Path);
        var entry = vault.Entries.Single();
        Assert.Equal(2, entry.Choices.Length);
        vault.Change(draft => draft.Change(entry, draft.Together(entry.Choices[0].Key!, entry.Choices[1].Key!)));
        Assert.Equal(["here", "id_rsa", "there"], vault.Entries.Single().Current.Key!.Originals.Select(one => one.File.Name).Order());

        // Into a vault of its own they come with their content.
        using var other = Create(File("other.sshvault"));
        var with = new Comparison(other, vault);
        with.Take(with.Lines);
        var all = other.Entries.Single().Current.Key!.Originals.ToArray();
        using (var bytes = other.Read(all[0].File.Blob)) Assert.Equal(first, bytes.Bytes.ToArray());
        Assert.Equal(3, all.Length);
        foreach (var one in all) other.Read(one.File.Blob).Dispose();
        Assert.Empty(new Comparison(other, vault).Lines);
    }

    [Fact]
    public void A_file_that_changed_after_the_look_stays()
    {
        Put("id_rsa");
        using var vault = WithKey("id_rsa");
        var there = Assert.Single(KeysOnPc.Look(vault, [Folder]));
        // As long as before, so that only its content tells.
        byte[] changed = IO.ReadAllBytes(File("id_rsa"));
        changed[^40]++;
        IO.WriteAllBytes(File("id_rsa"), changed);
        Assert.Equal(Reason.NotTheSame, Fails(() => KeysOnPc.PutAway(vault, there, Saved(vault))));
        Assert.Equal(changed, IO.ReadAllBytes(File("id_rsa")));
        Assert.False(IO.Exists(File("id_rsa.pub")));
    }

    [Fact]
    public void Nothing_goes_while_the_vault_is_not_on_its_drive()
    {
        Put("id_rsa");
        using var vault = WithKey("id_rsa");
        var there = Assert.Single(KeysOnPc.Look(vault, [Folder]));
        string backup = Saved(vault);
        IO.Move(VaultPath, VaultPath + ".away");
        Assert.Equal(Reason.CannotRead, Fails(() => KeysOnPc.PutAway(vault, there, backup)));
        IO.WriteAllText(VaultPath, "damaged");
        Assert.Equal(Reason.CannotRead, Fails(() => KeysOnPc.PutAway(vault, there, backup)));
        Assert.True(IO.Exists(File("id_rsa")));
    }

    [Fact]
    public void Nothing_goes_without_a_backup_that_has_the_key()
    {
        using var vault = Create(VaultPath);
        string early = Saved(vault);
        byte[] file = Put("id_rsa");
        using (var found = KeyImport.Look([File("id_rsa")], vault)) vault.Change(draft => found.Keys[0].AddTo(draft, "id_rsa"));
        var there = Assert.Single(KeysOnPc.Look(vault, [Folder]));
        Assert.Equal(Reason.NotInBackup, Fails(() => KeysOnPc.PutAway(vault, there, early)));
        string damaged = Saved(vault);
        byte[] bytes = IO.ReadAllBytes(damaged);
        bytes[^1]++;
        IO.WriteAllBytes(damaged, bytes);
        Assert.Equal(Reason.NotInBackup, Fails(() => KeysOnPc.PutAway(vault, there, damaged)));
        Assert.Equal(file, IO.ReadAllBytes(File("id_rsa")));
    }

    [Fact]
    public void A_key_that_nobody_opened_stays()
    {
        // This format says nothing about its public key while it is locked.
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        IO.WriteAllText(File("old"), rsa.ExportEncryptedPkcs8PrivateKeyPem(Pass, new(System.Security.Cryptography.PbeEncryptionAlgorithm.Aes256Cbc, System.Security.Cryptography.HashAlgorithmName.SHA256, 1000)));
        using var vault = WithKey("old");
        var there = Assert.Single(KeysOnPc.Look(vault, [Folder]));
        string backup = Saved(vault);
        Assert.Equal(Reason.KeyNeedsPassphrase, Fails(() => KeysOnPc.PutAway(vault, there, backup)));
        using (var wrong = Password("wrong")) Assert.Equal(Reason.WrongPassphrase, Fails(() => KeysOnPc.PutAway(vault, there, backup, wrong)));
        Assert.True(IO.Exists(File("old")));
        using var right = Password(Pass);
        KeysOnPc.PutAway(vault, there, backup, right);
        Assert.False(IO.Exists(File("old")));
        Assert.StartsWith("ssh-rsa ", IO.ReadAllText(File("old.pub")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_link_and_its_target_stay()
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("Making a link needs more rights in Windows.");
        string real = Directory.CreateDirectory(File("elsewhere")).FullName;
        Put("elsewhere/real");
        IO.CreateSymbolicLink(File("id_rsa"), Path.Combine(real, "real"));
        using var vault = WithKey("id_rsa");
        var there = Assert.Single(KeysOnPc.Look(vault, [Folder]));
        Assert.Equal(Reason.IsALink, Fails(() => KeysOnPc.PutAway(vault, there, Saved(vault))));
        Assert.True(IO.Exists(File("id_rsa")) && IO.Exists(Path.Combine(real, "real")));
    }
}
