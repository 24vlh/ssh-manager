using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>What the window needs beyond the vault itself: a way back, names of what is gone, and names while the vault is locked.</summary>
public class DeskNeedsTests : Samples
{
    [Fact]
    public void A_removed_key_comes_back_with_its_files()
    {
        byte[] file = Some(700);
        using var vault = Create(VaultPath);
        string id = AddKey(vault, "home", file, "blue kettle");
        var entry = vault.Find(id)!;
        var back = vault.ChangeWithReturn([entry], draft => draft.Remove(entry));
        Assert.Null(vault.Find(id));
        Assert.Equal(new RemovedEntry("home", true), vault.Data.Entries.Single().Current.Was);
        vault.Change(draft => draft.Add(new ServerEntry { Name = "nas", Address = "nas.example", Login = "mira" }));
        back();
        using var again = Again(vault, VaultPath);
        Assert.Equal(file, FileOf(again, id));
        using var passphrase = again.Read(again.Find(id)!.Current.Key!.Passphrase!);
        Assert.Equal("blue kettle"u8, passphrase.Bytes);
        Assert.Null(again.Find(id)!.Current.Was);
    }

    [Fact]
    public void After_a_new_password_nothing_that_was_removed_comes_back()
    {
        using var vault = Create(VaultPath);
        string id = AddKey(vault, "home");
        var entry = vault.Find(id)!;
        var back = vault.ChangeWithReturn([entry], draft => draft.Remove(entry));
        var since = vault.Data.PasswordSince;
        using Secret now = Password(), next = Password("another long enough one");
        vault.ChangePassword(now, next, false, Cheap);
        Assert.True(vault.Data.PasswordSince > since);
        Assert.Equal(Reason.KeyChangedElsewhere, Fails(back));
        Assert.Null(vault.Find(id));
    }

    [Fact]
    public void Ending_the_recovery_code_leaves_the_day_of_the_password()
    {
        using var vault = Create(VaultPath);
        var since = vault.Data.PasswordSince;
        Assert.NotEqual(default, since);
        using var password = Password();
        CodeOf(vault, password);
        vault.EndRecoveryCode(password);
        Assert.Equal(since, vault.Data.PasswordSince);
    }

    [Fact]
    public void A_backup_opens_with_the_open_vault_until_the_password_changes()
    {
        string folder = Directory.CreateDirectory(File("Backups")).FullName;
        using var vault = Create(VaultPath);
        AddKey(vault, "home");
        var backup = Backups.Make(vault, folder, new(2026, 12, 25, 9, 0, 0), isAutomatic: true);
        Assert.Equal(("Personal keys", new DateTime(2026, 12, 25, 9, 0, 0), true), Backups.Read(backup.Path));
        Assert.Null(Backups.Read(VaultPath));
        using (var copy = vault.OpenCopy(backup.Path)) Assert.Equal(["home"], Names(copy));
        using Secret now = Password(), next = Password("another long enough one");
        vault.ChangePassword(now, next, false, Cheap);
        Assert.Equal(Reason.KeyChangedElsewhere, Fails(() => vault.OpenCopy(backup.Path)));
    }

    [Fact]
    public void The_public_part_has_names_and_no_secret()
    {
        using var vault = Create(VaultPath);
        using var key = PrivateKey.NewEd25519();
        vault.Change(draft =>
        {
            string id = draft.Add(new KeyEntry { Name = "home", Public = key.Public.Base64, Comment = "mira at the old laptop", Note = "a note", PrivateFile = new("id_home", draft.Store(Some(50)), 50), Passphrase = draft.Store("blue kettle"u8) });
            draft.Add(new ServerEntry { Name = "nas", Address = "nas.example", Login = "mira", Key = id, Note = "a note", HostKeys = [new(key.Public.Base64, DateTimeOffset.UtcNow)] });
        });
        string text = PublicPart.Write(vault.Entries);
        foreach (string hidden in vault.Data.Blobs.Concat(["passphrase", "a note", "id_home", "old laptop"])) Assert.DoesNotContain(hidden, text, StringComparison.OrdinalIgnoreCase);
        AgentView locked = AgentView.Of(PublicPart.Read(text)!, []), open = AgentView.Of(vault.Entries, []);
        Assert.Equal(open.Keys.Select(own => (own.Id, own.Name, own.Public)), locked.Keys.Select(own => (own.Id, own.Name, own.Public)));
        Assert.Equal(open.Servers.Select(own => (own.Id, own.Name, own.Login, own.Key)), locked.Servers.Select(own => (own.Id, own.Name, own.Login, own.Key)));
        Assert.Equal(SshConfigWriter.Build(vault.Entries, "//./pipe/x", "~/.ssh/y"), SshConfigWriter.Build(PublicPart.Read(text)!, "//./pipe/x", "~/.ssh/y"));
        // Not known is something else than a vault without entries, or ssh would lose every server.
        Assert.Null(PublicPart.Read("{ broken"));
        Assert.Null(PublicPart.Read(""));
        Assert.Empty(PublicPart.Read(PublicPart.Write([]))!);
    }

    [Theory]
    [InlineData("Hi mira-north! You've successfully authenticated, but GitHub does not provide shell access.", "mira-north")]
    [InlineData("Hi mira/notes! You've successfully authenticated", "mira/notes")]
    [InlineData("Welcome to GitLab, @mira.north!", "mira.north")]
    [InlineData("Hi there, mira! You've successfully authenticated with the key named laptop, but Forgejo does not provide shell access.", "mira")]
    [InlineData("authenticated via ssh key.\n\nYou can use git to connect to Bitbucket. Shell access is disabled", "")]
    public void The_account_is_read_from_the_greeting(string said, string account) => Assert.Equal(account, GitSites.AccountIn(said));

    [Fact]
    public void Git_can_use_the_app_while_the_terminal_does_not()
    {
        string ssh = Directory.CreateDirectory(File(".ssh")).FullName;
        IO.WriteAllText(Path.Combine(ssh, "config"), "Host own\n  Port 1\n");
        using var vault = Create(VaultPath);
        using var key = PrivateKey.NewEd25519();
        var setup = new SshSetup(ssh, "//./pipe/x");
        setup.TurnOn(vault.Entries);
        setup.Allow(key.Public, [("mira@client.example", key.Public)]);
        setup.RemoveLine();
        Assert.False(setup.IsOn);
        Assert.Equal("Host own\n  Port 1\n", IO.ReadAllText(Path.Combine(ssh, "config")));
        Assert.Contains("Include jsy-ssh-manager/config\nInclude config\n", IO.ReadAllText(setup.ForGit), StringComparison.Ordinal);
        Assert.Contains("* namespaces=\"git\" ssh-ed25519", IO.ReadAllText(setup.AllowedSigners), StringComparison.Ordinal);
        setup.TurnOff();
        Assert.False(Directory.Exists(Path.Combine(ssh, SshConfigWriter.Folder)));
    }
}
