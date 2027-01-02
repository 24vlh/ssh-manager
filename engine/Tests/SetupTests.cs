using System.Security.AccessControl;
using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

public class SetupTests : Samples
{
    private static readonly AgentClient Client = new("ssh", "Windows", true);

    [Fact]
    public void Turning_on_and_off_leaves_the_own_configuration_as_it_was()
    {
        string ssh = Directory.CreateDirectory(File(".ssh")).FullName, config = Path.Combine(ssh, "config"), folder = Path.Combine(ssh, "jsy-ssh-manager");
        byte[] own = [.. "\uFEFF"u8, .. "Host a\r\n  User ü\r\n# "u8, 0xFC, 0x80, .. " an old encoding\r\n"u8];
        IO.WriteAllBytes(config, own);
        using var vault = Create(VaultPath);
        using var key = PrivateKey.NewEd25519();
        string id = "";
        vault.Change(draft => draft.Add(new ServerEntry { Name = "home", Address = "h", Login = "me", Key = id = draft.Add(new KeyEntry { Name = "k", Public = key.Public.Base64, PrivateFile = new("id", draft.Store("x"u8), 1) }) }));
        var setup = new SshSetup(ssh, "//./pipe/x");
        Assert.False(setup.IsOn);
        setup.TurnOn(vault.Entries);
        setup.TurnOn(vault.Entries);
        Assert.True(setup.IsOn);
        Assert.Equal(own, IO.ReadAllBytes(setup.Kept));
        Assert.StartsWith("\uFEFFInclude jsy-ssh-manager/config\r\n\r\nHost a", Encoding.UTF8.GetString(IO.ReadAllBytes(config)));
        Assert.True(IO.Exists(Path.Combine(folder, id + ".pub")));
        IO.WriteAllText(Path.Combine(folder, "mine.pub"), "of the person");
        vault.Change(draft => draft.Remove(vault.Find(id)!));
        setup.Update(vault.Entries);
        Assert.False(IO.Exists(Path.Combine(folder, id + ".pub")));
        setup.TurnOff();
        Assert.False(setup.IsOn);
        Assert.Equal(own, IO.ReadAllBytes(config));
        Assert.Equal(["mine.pub"], Directory.GetFiles(folder).Select(path => Path.GetFileName(path)));
    }

    /// <summary>A program that holds the configuration for a moment delays the change. One that keeps it stops the change, and then nothing is different and nothing is left.</summary>
    [Theory]
    [InlineData(500, true)]
    [InlineData(5000, false)]
    public async Task A_configuration_that_another_program_holds(int milliseconds, bool comesThrough)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a file that somebody reads.");
        string ssh = Directory.CreateDirectory(File(".ssh")).FullName, config = Path.Combine(ssh, "config");
        IO.WriteAllText(config, "Host a\n");
        using var vault = Create(VaultPath);
        var setup = new SshSetup(ssh, "//./pipe/x");
        using var held = new FileStream(config, FileMode.Open, FileAccess.Read, FileShare.Read);
        var turning = Task.Run(() => setup.TurnOn(vault.Entries), TestContext.Current.CancellationToken);
        await Task.WhenAny(turning, Task.Delay(milliseconds, TestContext.Current.CancellationToken));
        Assert.Equal(!comesThrough, turning.IsCompleted);
        held.Dispose();
        if (comesThrough) await turning;
        else Assert.Equal(Reason.CannotWrite, (await Assert.ThrowsAsync<Problem>(() => turning)).Reason);
        Assert.Equal(comesThrough ? "Include jsy-ssh-manager/config\n\nHost a\n" : "Host a\n", IO.ReadAllText(config));
        Assert.False(IO.Exists(config + ".ssh-manager-new"));
    }

    /// <summary>The rights that the person gave the file and its signs stay, because ssh looks at the rights.</summary>
    [Fact]
    public void A_replaced_configuration_keeps_its_rights_and_signs()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Only Windows has such rights."); return; }
        string ssh = Directory.CreateDirectory(File(".ssh")).FullName, config = Path.Combine(ssh, "config");
        IO.WriteAllText(config, "Host a\n");
        new FileInfo(config).SetAccessControl(KeyExport.OnlyMine());
        IO.SetAttributes(config, FileAttributes.Hidden);
        string Rights() => new FileInfo(config).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        string before = Rights();
        using var vault = Create(VaultPath);
        var setup = new SshSetup(ssh, "//./pipe/x");
        setup.TurnOn(vault.Entries);
        setup.RemoveLine();
        setup.TurnOn(vault.Entries);
        Assert.True(setup.IsOn);
        Assert.Equal(before, Rights());
        Assert.True(IO.GetAttributes(config).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void Without_an_own_configuration_nothing_is_left_behind()
    {
        string ssh = Directory.CreateDirectory(File(".ssh")).FullName;
        var setup = new SshSetup(ssh, "//./pipe/x");
        setup.TurnOn([]);
        Assert.True(setup.IsOn);
        setup.TurnOff();
        Assert.Empty(Directory.GetFileSystemEntries(ssh));
    }

    [Fact]
    public void A_configuration_that_is_a_link_stays_one()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Links need more rights in Windows."); return; }
        string ssh = Directory.CreateDirectory(File(".ssh")).FullName, real = File("dotfiles-config");
        IO.WriteAllText(real, "Host a\n");
        IO.CreateSymbolicLink(Path.Combine(ssh, "config"), real);
        new SshSetup(ssh, "//./pipe/x").TurnOn([]);
        Assert.NotNull(new FileInfo(Path.Combine(ssh, "config")).LinkTarget);
        Assert.StartsWith("Include", IO.ReadAllText(real));
    }

    [Fact]
    public void Git_gets_its_earlier_settings_back()
    {
        string file = File("gitconfig");
        string git = OperatingSystem.IsWindows() ? "git.exe" : "/usr/bin/git";
        IO.WriteAllText(file, "[core]\n\tsshCommand = my own ssh\n[user]\n\temail = me@example.net\n");
        string before = IO.ReadAllText(file);
        var setup = new GitSetup(git, File("git.json")) { File = file };
        using var key = PrivateKey.NewEd25519();
        var wanted = GitSetup.Wanted(@"C:\Windows\System32\OpenSSH\ssh.exe", @"C:\Users\me" + @"\.ssh\jsy-ssh-manager\ssh-link.exe", "C:/a/allowed_signers", key.Public, true);
        try { setup.TurnOn(wanted); }
        catch (Problem problem) when (problem.Reason == Reason.Missing) { Assert.Skip("no Git here"); return; }
        Assert.True(setup.IsOn);
        Assert.Equal("\"C:/Windows/System32/OpenSSH/ssh.exe\"", setup.Get("core.sshCommand"));
        Assert.Equal("key::" + key.Public.Line(), setup.Get("user.signingKey"));
        setup.TurnOn(GitSetup.Wanted("/s", "/l", "/a", null, false));
        Assert.Null(setup.Get("gpg.format"));
        setup.TurnOn(wanted);
        setup.TurnOff();
        Assert.False(setup.IsOn);
        Assert.Equal("my own ssh", setup.Get("core.sshCommand"));
        Assert.Null(setup.Get("commit.gpgSign"));
        Assert.Equal("me@example.net", setup.Get("user.email"));
        Assert.Equal(before.Replace("\t", ""), IO.ReadAllText(file).Replace("\t", ""));
        // What the person chose in the meantime stays.
        setup.TurnOn(wanted);
        IO.WriteAllText(file, IO.ReadAllText(file).Replace("format = ssh", "format = x509"));
        setup.TurnOff();
        Assert.Equal("x509", setup.Get("gpg.format"));
        Assert.Equal("\"C:/b/ssh-link.exe\" ssh -F \"C:/c/git.ssh\"", GitSetup.Wanted("C:/a/ssh.exe", "C:\\b\\ssh-link.exe", "", null, false, "C:\\c\\git.ssh", starts: true)["core.sshCommand"]);
        Assert.Equal(Reason.NameNotAllowed, Fails(() => GitSetup.Wanted("C:/a\"; evil", "", "", null, false)));
    }

    [Fact]
    public void Git_that_can_not_change_its_settings_says_why()
    {
        var (setup, file) = WithGit("[user]\n\tname = Mira\n");
        var wanted = GitSetup.Wanted("/s", "/l", "/a", null, false);
        IO.WriteAllText(file + ".lock", "");
        Problem held = Assert.Throws<Problem>(() => setup.TurnOn(wanted));
        Assert.Equal((Reason.InUse, "git"), (held.Reason, held.Detail));
        IO.Delete(file + ".lock");
        setup.TurnOn(wanted);
        IO.WriteAllText(file, "[user\n\tname = Mira\n");
        Problem wrong = Assert.Throws<Problem>(() => setup.TurnOff());
        Assert.Equal((Reason.CannotRead, "git"), (wrong.Reason, wrong.Detail));
        Assert.Equal("[user\n\tname = Mira\n", IO.ReadAllText(file));
    }

    private (GitSetup Setup, string File) WithGit(string own)
    {
        string file = File("gitconfig"), git = OperatingSystem.IsWindows() ? "git.exe" : "/usr/bin/git";
        IO.WriteAllText(file, own);
        var setup = new GitSetup(git, File("git.json")) { File = file };
        try { setup.Get("user.name"); }
        catch (Problem problem) when (problem.Reason == Reason.Missing) { Assert.Skip("no Git here"); }
        return (setup, file);
    }

    [Fact]
    public void Git_settings_that_somebody_makes_while_the_app_signs_nothing_are_theirs()
    {
        var (setup, _) = WithGit("[user]\n\tsigningKey = OLD\n");
        using var key = PrivateKey.NewEd25519();
        var signs = GitSetup.Wanted("/s", "/l", "/a", key.Public, true);
        var logins = GitSetup.Wanted("/s", "/l", "/a", null, false);
        setup.TurnOn(signs);
        setup.TurnOn(logins);
        Assert.Equal(("OLD", null, null), (setup.Get("user.signingKey"), setup.Get("gpg.format"), setup.Get("commit.gpgSign")));
        // The person signs in another way now. The app comes back at each start and with each server.
        foreach (var (name, value) in new[] { ("user.signingKey", "0xNEW"), ("gpg.format", "x509"), ("commit.gpgSign", "true") }) SetIt(name, value);
        for (int start = 0; start < 2; start++) setup.TurnOn(logins);
        Assert.Equal(("0xNEW", "x509", "true"), (setup.Get("user.signingKey"), setup.Get("gpg.format"), setup.Get("commit.gpgSign")));
        // The app signs once more, and what comes back is the newest of the person.
        setup.TurnOn(signs);
        Assert.Equal("ssh", setup.Get("gpg.format"));
        SetIt("core.sshCommand", "mine now");
        setup.TurnOn(signs);
        Assert.Equal("\"/s\"", setup.Get("core.sshCommand"));
        setup.TurnOff();
        Assert.Equal(("0xNEW", "x509", "true", "mine now"), (setup.Get("user.signingKey"), setup.Get("gpg.format"), setup.Get("commit.gpgSign"), setup.Get("core.sshCommand")));

        void SetIt(string name, string value)
        {
            using var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsWindows() ? "git.exe" : "/usr/bin/git", ["config", "--file", File("gitconfig"), "--replace-all", name, value]))!;
            run.WaitForExit();
            Assert.Equal(0, run.ExitCode);
        }
    }

    /// <summary>The PC or Git can stop before every single change. Whatever is there then, the next start finishes it, and switching off gives back what the person had.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void After_a_stop_in_the_middle_Git_gets_what_the_person_had(bool wasOn)
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("The stand-in is a script."); return; }
        const string own = "[core]\n\tsshCommand = my own ssh\n[gpg]\n\tformat = x509\n";
        var (setup, file) = WithGit(own);
        using var key = PrivateKey.NewEd25519();
        var first = GitSetup.Wanted("/first", "/l", "/a", key.Public, false);
        var second = GitSetup.Wanted("/second", "/l", "/a", null, false);
        string left = File("left"), tool = File("git-that-stops");
        IO.WriteAllText(tool, $"#!/bin/sh\ncase \" $* \" in *' --replace-all '*|*' --unset-all '*) n=$(cat '{left}'); [ \"$n\" = 0 ] && exit 9; echo $((n - 1)) > '{left}' ;; esac\nexec /usr/bin/git \"$@\"\n");
        IO.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        for (int changes = 0; ; changes++)
        {
            IO.WriteAllText(file, own);
            if (wasOn) setup.TurnOn(first);
            IO.WriteAllText(left, changes.ToString(System.Globalization.CultureInfo.InvariantCulture));
            bool isDone = Record.Exception(() => new GitSetup(tool, File("git.json")) { File = file }.TurnOn(wasOn ? second : first)) is null;
            // Every second time the person ends it at once, and otherwise the next start goes on.
            if (changes % 2 == 0) setup.TurnOn(second);
            setup.TurnOff();
            Assert.Equal(("my own ssh", "x509", null), (setup.Get("core.sshCommand"), setup.Get("gpg.format"), setup.Get("user.signingKey")));
            if (isDone) { Assert.True(changes > 1); return; }
        }
    }

    /// <summary>Many people have such letters in their name, and so in every path. In Windows a program with a window reads another program in old letters unless it says what they are.</summary>
    [Fact]
    public void Letters_of_every_language_in_a_path_and_a_name_come_back_whole()
    {
        string folder = Directory.CreateDirectory(File("Jörg Șerban 山田")).FullName;
        var (_, file) = WithGit("[core]\n\tsshCommand = my own ssh\n");
        var setup = new GitSetup(OperatingSystem.IsWindows() ? "git.exe" : "/usr/bin/git", Path.Combine(folder, "git.json")) { File = file };
        using var key = PrivateKey.NewEd25519();
        var wanted = GitSetup.Wanted(Path.Combine(folder, "ssh"), Path.Combine(folder, "link"), Path.Combine(folder, "allowed"), key.Public, true);
        var place = new GitFolder(folder, "0123456789abcdef01234567", "[user]\n\tname = Jörg\n");
        for (int start = 0; start < 3; start++) setup.TurnOn(wanted, [place]);
        Assert.Contains("Șerban", setup.Get("core.sshCommand"), StringComparison.Ordinal);
        Assert.Single(IO.ReadAllLines(file), line => line.Contains("[includeIf", StringComparison.OrdinalIgnoreCase));
        setup.TurnOff();
        Assert.Equal("my own ssh", setup.Get("core.sshCommand"));
        Assert.DoesNotContain("Șerban", IO.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_its_settings_file_Git_is_turned_off_all_the_same()
    {
        var (setup, file) = WithGit("");
        setup.TurnOn(GitSetup.Wanted("/s", "/l", "/a", null, false));
        IO.Delete(file);
        setup.TurnOff();
        Assert.False(setup.IsOn);
        Assert.False(IO.Exists(file));
    }

    [Fact]
    public void A_Git_that_hangs_is_ended()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("The stand-in is a script."); return; }
        string tool = File("git");
        IO.WriteAllText(tool, "#!/bin/sh\nexec sleep 60\n");
        IO.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(Reason.NotReady, Fails(() => new GitSetup(tool, File("git.json")) { Patience = TimeSpan.FromMilliseconds(300) }.Get("user.name")));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void The_list_of_uses_is_encrypted_and_never_stops_the_vault()
    {
        using var vault = Create(VaultPath);
        string folder = File("data"), path = Path.Combine(folder, "uses-" + vault.Id);
        var log = new UseLog(folder);
        var use = new AgentUse(DateTimeOffset.UtcNow, Client, new(AgentVerdict.Quiet, AgentReason.OwnServer) { Login = "marker-of-this-test" }, true);
        log.Add(use);
        log.Open(vault);
        log.Add(use with { WasSigned = false });
        log.Add(use with { At = DateTimeOffset.UtcNow.AddDays(-40) });
        log.Save(vault);
        Assert.Equal(-1, IO.ReadAllBytes(path).AsSpan().IndexOf("marker"u8));
        log.Close(vault);
        Assert.Empty(log.Lines);
        log.Add(use);
        log.Open(vault);
        Assert.Equal(3, log.Lines.Count);
        IO.WriteAllBytes(path, Some(100));
        var other = new UseLog(folder);
        other.Open(vault);
        Assert.Empty(other.Lines);
        other.Add(use);
        other.Save(vault);
        var third = new UseLog(folder);
        third.Open(vault);
        Assert.Single(third.Lines);
    }

    /// <summary>The lock waits for no drive. What it could not write comes back with the next opening, and the names of the servers lie nowhere open meanwhile.</summary>
    [Fact]
    public void The_list_of_a_locked_vault_waits_for_a_drive_that_takes_nothing()
    {
        using var vault = Create(VaultPath);
        string folder = File("data");
        var log = new UseLog(folder);
        var use = new AgentUse(DateTimeOffset.UtcNow, Client, new(AgentVerdict.Quiet, AgentReason.OwnServer), true);
        log.Open(vault);
        log.Add(use);
        log.Save(vault);
        Directory.Move(folder, folder + ".away");
        IO.WriteAllText(folder, "a file where the folder was");
        log.Add(use);
        Assert.Equal(Reason.CannotWrite, Fails(() => log.Save(vault)));
        log.Close(vault);
        Assert.Empty(log.Lines);
        Assert.Equal(Reason.CannotWrite, Fails(log.WriteOwed));
        log.Open(vault);
        Assert.Equal(2, log.Lines.Count);
        log.Close(vault);
        IO.Delete(folder);
        Directory.Move(folder + ".away", folder);
        log.WriteOwed();
        var next = new UseLog(folder);
        next.Open(vault);
        Assert.Equal(2, next.Lines.Count);
    }

    [Fact]
    public void Each_vault_has_its_own_list_and_a_new_password_from_another_PC_keeps_it()
    {
        string folder = File("data");
        var log = new UseLog(folder);
        var use = new AgentUse(DateTimeOffset.UtcNow, Client, new(AgentVerdict.Quiet, AgentReason.OwnServer), true);
        using (var vault = Create(VaultPath))
        {
            log.Open(vault);
            log.Add(use);
            log.Save(vault);
            log.Close(vault);
            // The other PC. Here nobody knows of it before the vault is opened again.
            using Secret now = Password(), next = Password("another good password");
            vault.ChangePassword(now, next, false, Cheap);
        }
        using (var second = Create(File("second.sshvault")))
        {
            log.Open(second);
            Assert.Empty(log.Lines);
            log.Add(use);
            log.Add(use);
            log.Save(second);
            log.Close(second);
        }
        using var again = Open(VaultPath, "another good password");
        log.Open(again);
        Assert.Single(log.Lines);
        // A save of another vault that comes late puts nothing of this list into its file, and nothing of its file into this list.
        using (var second = Open(File("second.sshvault")))
        {
            log.Add(use);
            log.Save(second);
            log.Close(again);
            log.Add(use);
            log.Save(second);
            Assert.Single(log.Lines);
            log.Open(second);
            Assert.Equal(3, log.Lines.Count);
        }
    }
}
