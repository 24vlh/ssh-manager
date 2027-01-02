using System.Diagnostics;
using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>The scripts for a Linux, run by a real shell in a throwaway home. systemd and the Windows side are stand-ins that write down what they were asked.</summary>
public sealed class LinuxTests : Samples
{
    private const string Link = @"C:\Users\Ana's PC\100% $me\.ssh\jsy-ssh-manager\ssh-link.exe";
    private string Home => File("home");
    private string Tools => File("tools");
    private string Own => Path.Combine(Home, ".ssh", "config");
    private string Ours => Path.Combine(Home, ".ssh", "jsy-ssh-manager");
    private string Units => Path.Combine(Home, ".config", "systemd", "user");

    public LinuxTests()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "These scripts run in Linux.");
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(Tools);
        Tool("systemctl", "echo \"$*\" >> \"$HOME/../asked\"");
        Tool("wslpath", $"case \"$2\" in 'C:\\') echo '{File("mnt")}/c/' ;; *) printf '%s' '{File("ssh-link.exe")}' ;; esac");
        Tool("../ssh-link.exe", "exit 2");
        Tool("ssh", "echo 'OpenSSH_9.6p1 Ubuntu-3ubuntu13.5, OpenSSL 3.0.13' >&2");
    }

    private void Tool(string name, string does)
    {
        IO.WriteAllText(Path.Combine(Tools, name), "#!/bin/sh\n" + does + "\n");
        if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(Path.Combine(Tools, name), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private (int Code, string Said) Run(string script)
    {
        var start = new ProcessStartInfo("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Folder };
        start.Environment["HOME"] = Home;
        start.Environment["PATH"] = Tools + ":/usr/bin:/bin";
        using var run = Process.Start(start)!;
        run.StandardInput.Write(script);
        run.StandardInput.Close();
        string said = run.StandardOutput.ReadToEnd(), wrong = run.StandardError.ReadToEnd();
        run.WaitForExit();
        Assert.Equal("", wrong);
        return (run.ExitCode, said);
    }

    private LinuxFacts Look(int patience = 0)
    {
        var (code, said) = Run(LinuxSetup.Look(Link, patience));
        Assert.Equal(0, code);
        return LinuxSetup.Read(said);
    }

    /// <summary>Windows starts a Linux only when somebody asks it something. systemd is there at once, and the session of the user comes some seconds later.</summary>
    [Fact]
    public void A_Linux_that_is_just_starting_is_waited_for_and_never_called_one_without_systemd()
    {
        // The session comes at the third question.
        Tool("systemctl", """
            if [ "$1" = is-system-running ]; then echo starting; exit 1; fi
            echo asked >> "$HOME/../asked"
            [ "$(wc -l < "$HOME/../asked")" -ge 3 ]
            """);
        Assert.Equal(LinuxSession.Ready, Look(5).Session);
        IO.Delete(File("asked"));
        var facts = Look(1);
        Assert.Equal((LinuxSession.Starting, (Reason?)Reason.NotReady), (facts.Session, facts.Lacks(LinuxWay.App)));
        using var vault = Create(VaultPath);
        Assert.Equal(Reason.NotReady, Fails(() => LinuxSetup.TurnOn(facts, "Ubuntu", vault.Entries)));
        // Without systemd nobody waits. Its command can be there all the same.
        IO.Delete(File("asked"));
        Tool("systemctl", """
            if [ "$1" = is-system-running ]; then echo offline; exit 1; fi
            echo asked >> "$HOME/../asked"; exit 1
            """);
        Assert.Equal((LinuxSession.None, (Reason?)Reason.NoSystemd), (Look(30).Session, Look(30).Lacks(LinuxWay.App)));
        Assert.Equal(2, IO.ReadAllLines(File("asked")).Length);
    }

    private static string AddServer(Vault vault, PrivateKey key)
    {
        string id = "";
        vault.Change(draft => draft.Add(new ServerEntry { Name = "home", Address = "h.example", Login = "me", Key = id = draft.Add(new KeyEntry { Name = "k", Public = key.Public.Base64, PrivateFile = new("id", draft.Store("x"u8), 1) }) }));
        return id;
    }

    [Fact]
    public void The_mark_changes_only_with_what_a_Linux_reads()
    {
        using PrivateKey key = PrivateKey.NewEd25519(), other = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        string id = AddServer(vault, key);
        string Now() => LinuxSetup.Mark("Ubuntu", vault.Entries, key.Public);
        string first = Now();
        Entry Key() => vault.Find(id)!;
        vault.Change(draft => draft.Change(Key(), Key().Current.Key! with { Name = "another name", Ask = AskWhen.EveryTime }));
        Assert.Equal(first, Now());
        Assert.NotEqual(first, LinuxSetup.Mark("Ubuntu", vault.Entries));
        Assert.NotEqual(first, LinuxSetup.Mark("Ubuntu", vault.Entries, other.Public));
        var server = vault.Entries.First(entry => entry.Current.Server is not null);
        vault.Change(draft => draft.Change(server, server.Current.Server! with { Port = 2222 }));
        Assert.NotEqual(first, Now());
    }

    [Fact]
    public void A_look_tells_what_is_there_and_changes_nothing()
    {
        var facts = Look();
        Assert.Equal((new Version(9, 6), true, LinuxSession.Ready, File("ssh-link.exe"), ""), (facts.Ssh, facts.TellsForwarding, facts.Session, facts.Link, facts.Config));
        Assert.Empty(Directory.GetFileSystemEntries(Home));
        Tool("ssh", "echo 'OpenSSH_8.7p1, OpenSSL 3.2.2' >&2");
        Assert.False(Look().TellsForwarding);
        Tool("systemctl", "exit 1");
        Tool("../ssh-link.exe", "exit 1");
        facts = Look();
        Assert.Equal((LinuxSession.None, ""), (facts.Session, facts.Link));
        using var vault = Create(VaultPath);
        Assert.Equal(Reason.NoSystemd, Fails(() => LinuxSetup.TurnOn(facts, "Ubuntu", vault.Entries)));
        Assert.Equal(Reason.LinkNotReachable, Fails(() => LinuxSetup.TurnOn(facts with { Session = LinuxSession.Ready }, "Ubuntu", vault.Entries)));
        Assert.Equal(Reason.CannotRead, Fails(() => LinuxSetup.Read("user MTAwMAo=\n")));
        // Without base64 in that Linux every line is empty, and a line can be anything.
        Assert.Equal(Reason.CannotRead, Fails(() => LinuxSetup.Read("user \nssh \nend\n")));
        Assert.Equal(Reason.CannotRead, Fails(() => LinuxSetup.Read("user ???\nend\n")));
    }

    [Fact]
    public void Turning_on_and_off_leaves_the_own_configuration_as_it_was()
    {
        byte[] own = [.. "Host a\n  User ü\n# "u8, 0xFC, 0x80, .. " $(touch x) 'an old encoding'\n"u8];
        Directory.CreateDirectory(Path.GetDirectoryName(Own)!);
        IO.WriteAllBytes(Own, own);
        using var vault = Create(VaultPath);
        using var key = PrivateKey.NewEd25519();
        string id = AddServer(vault, key);
        for (int time = 0; time < 2; time++) Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Look(), "Ubuntu-24.04", vault.Entries)));
        Assert.StartsWith("Include jsy-ssh-manager/config\n\nHost a", Encoding.UTF8.GetString(IO.ReadAllBytes(Own)));
        Assert.Equal(own, IO.ReadAllBytes(Own + ".before-ssh-manager"));
        Assert.Contains($"IdentityAgent /run/user/{Look().User}/jsy-ssh-manager.sock\n", IO.ReadAllText(Path.Combine(Ours, "config")));
        Assert.True(IO.Exists(Path.Combine(Ours, id + ".pub")));
        Assert.Equal(["jsy-ssh-manager.socket", "jsy-ssh-manager@.service"], Directory.GetFiles(Units).Select(Path.GetFileName).Order());
        Assert.Contains("enable --now jsy-ssh-manager.socket", IO.ReadAllText(File("asked")));
        if (!OperatingSystem.IsWindows())
            foreach (string path in Directory.GetFiles(Ours)) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, IO.GetUnixFileMode(path));
        IO.WriteAllText(Path.Combine(Ours, "mine.pub"), "of the person");
        vault.Change(draft => draft.Remove(vault.Find(id)!));
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Look(), "Ubuntu-24.04", vault.Entries)).Code);
        Assert.False(IO.Exists(Path.Combine(Ours, id + ".pub")));
        Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOff(Look())));
        Assert.Equal(own, IO.ReadAllBytes(Own));
        Assert.Equal(["mine.pub"], Directory.GetFiles(Ours).Select(Path.GetFileName));
        Assert.False(Directory.Exists(Units));
        Assert.False(IO.Exists(File("x")));
    }

    private string Git(params string[] words) => GitIn(File("work"), words);

    private string GitIn(string folder, params string[] words)
    {
        var start = new ProcessStartInfo("git", words) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Directory.CreateDirectory(folder).FullName };
        start.Environment["HOME"] = Home;
        start.Environment["PATH"] = Tools + ":/usr/bin:/bin";
        start.Environment.Remove("SSH_AUTH_SOCK");
        start.Environment.Remove("XDG_CONFIG_HOME");
        using var run = Process.Start(start)!;
        string said = run.StandardOutput.ReadToEnd(), wrong = run.StandardError.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, wrong);
        return said + wrong;
    }

    /// <summary>The real Git signs and checks. In place of the way to the app stands a key file, and the stand-in writes down which way Git would have gone.</summary>
    [Fact]
    public void Git_signs_there_with_the_chosen_key_and_gets_its_own_settings_back()
    {
        using PrivateKey key = PrivateKey.NewEd25519(), own = PrivateKey.NewEd25519();
        using (var file = KeyFile.Write(key, "", null)) IO.WriteAllBytes(File("private"), file.Bytes.ToArray());
        if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(File("private"), UnixFileMode.UserRead);
        Tool("ssh-keygen", "echo \"$SSH_AUTH_SOCK\" >> \"$HOME/../ways\"\nfor last; do :; done\nif [ \"$2\" = sign ]; then exec /usr/bin/ssh-keygen -Y sign -n git -f \"$HOME/../private\" \"$last\"; fi\nexec /usr/bin/ssh-keygen \"$@\"");
        // The person has a section "include" above and signs with another key so far.
        string before = $"[include]\n\tpath = ~/more\n[user]\n\tname = Mira\n\temail = mira@example.com\n\tsigningKey = key::{own.Public.Line()}\n[gpg]\n\tformat = openpgp\n";
        IO.WriteAllText(Path.Combine(Home, ".gitconfig"), before);
        using var vault = Create(VaultPath);
        var facts = Look();
        Assert.Equal((Home, true), (facts.Home, facts.CanSign));
        for (int time = 0; time < 2; time++) Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, key.Public)));
        Git("init", "-q");
        Git("commit", "-q", "--allow-empty", "-m", "first");
        Assert.Contains("Good \"git\" signature", Git("verify-commit", "-v", "HEAD"));
        Assert.Contains(key.Public.Fingerprint, Git("log", "-1", "--show-signature"));
        Assert.All(IO.ReadAllLines(File("ways")), way => Assert.Equal($"/run/user/{facts.User}/jsy-ssh-manager.sock", way));
        // The trial says what Git says, leaves nothing behind and doesn't touch the repository of the person.
        string first = Git("rev-parse", "HEAD");
        Assert.Equal((0, $"made\nG\n{key.Public.Fingerprint}\nMira\nmira@example.com\n"), Run("export TMPDIR='" + Folder + "'\n" + LinuxSetup.TrySigning()));
        Assert.Empty(Directory.GetDirectories(Folder, "ssh-manager-trial-*"));
        Assert.Equal(first, Git("rev-parse", "HEAD"));
        string settings = IO.ReadAllText(Path.Combine(Home, ".gitconfig"));
        IO.WriteAllText(Path.Combine(Home, ".gitconfig"), settings.Replace("\temail = mira@example.com\n", "", StringComparison.Ordinal));
        Assert.Equal((0, "nobody\n"), Run(LinuxSetup.TrySigning()));
        IO.WriteAllText(Path.Combine(Home, ".gitconfig"), settings);
        IO.Move(File("private"), File("hidden"));
        Assert.StartsWith("failed\n", Run(LinuxSetup.TrySigning()).Said, StringComparison.Ordinal);
        IO.Move(File("hidden"), File("private"));
        // The person doesn't want signatures any more, and the servers stay.
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries)).Code);
        Assert.Equal(before, IO.ReadAllText(Path.Combine(Home, ".gitconfig")));
        Assert.Equal(["config", "known_hosts", "made"], Directory.GetFiles(Ours).Select(Path.GetFileName).Order());
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, key.Public)).Code);
        Assert.Equal(0, Run(LinuxSetup.TurnOff(Look())).Code);
        Assert.Equal(before, IO.ReadAllText(Path.Combine(Home, ".gitconfig")));
        Assert.False(Directory.Exists(Ours));
        // An old Git can't sign with an SSH key. ssh works there all the same.
        Tool("git", "[ \"$1\" = --version ] && echo 'git version 2.25.1'");
        Assert.False(Look().CanSign);
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, key.Public)).Code);
        Assert.False(IO.Exists(Path.Combine(Ours, "git")));
        Assert.Equal(Reason.NameNotAllowed, Fails(() => LinuxSetup.TurnOn(facts with { Home = "/home/a" + "\"b" }, "Ubuntu", vault.Entries, key.Public)));
    }

    /// <summary>WSL Manager gives a folder an account with its own key. That counts there, whichever app wrote last, and everywhere else the key of the vault signs.</summary>
    [Fact]
    public void A_folder_of_WSL_Manager_keeps_its_own_key()
    {
        using PrivateKey key = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        string global = Path.Combine(Home, ".gitconfig"), theirs = Path.Combine(Home, ".ssh", "jsy-linux"), own = "[user]\n\tname = Mira\n";
        void Folder(string name)
        {
            string folder = File(name);
            Directory.CreateDirectory(theirs);
            Directory.CreateDirectory(folder);
            IO.WriteAllText(Path.Combine(theirs, name), $"[user]\n\tsigningKey = {name}\n[commit]\n\tgpgSign = false\n");
            GitIn(folder, "init", "-q");
            Git("config", "--global", $"includeIf.gitdir:{folder}/.path", Path.Combine(theirs, name));
        }
        void On() => Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, key.Public)));
        void Right(params string[] folders)
        {
            foreach (string name in folders) Assert.Equal((name, "false"), (GitIn(File(name), "config", "user.signingKey").Trim(), GitIn(File(name), "config", "commit.gpgSign").Trim()));
            Assert.Contains(key.Public.Base64, Git("config", "user.signingKey"));
            Assert.Equal("true", Git("config", "commit.gpgSign").Trim());
        }
        IO.WriteAllText(global, own);
        Git("init", "-q");
        Folder("a = b");
        On();
        Right("a = b");
        Folder("second");
        string before = IO.ReadAllText(global);
        On();
        Right("a = b", "second");
        // Everything is in order, so nothing is written.
        Assert.Equal(before, IO.ReadAllText(global));
        // The person writes a key of their own below. The choice in the app counts, and the folders stay as they are.
        IO.AppendAllText(global, "[user]\n\tsigningKey = typed\n");
        On();
        Right("a = b", "second");
        Assert.Equal(0, Run(LinuxSetup.TurnOff(Look())).Code);
        Assert.Equal("typed", Git("config", "user.signingKey").Trim());
        Assert.Equal("second", GitIn(File("second"), "config", "user.signingKey").Trim());
    }

    /// <summary>One folder lies in the Linux, one on a drive of Windows. The real Git says who the person is in each.</summary>
    [Fact]
    public void In_a_folder_with_another_account_Git_uses_its_name_and_its_key()
    {
        using PrivateKey usual = PrivateKey.NewEd25519(), company = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        string site = "";
        vault.Change(draft => site = draft.Add(new ServerEntry { Name = "client", Address = "github.com", Login = "git", Key = draft.Add(new KeyEntry { Name = "k", Public = company.Public.Base64, PrivateFile = new("id", draft.Store("x"u8), 1) }), Git = new("Mira \"N\" North", "mira@client.example") }));
        string own = "[user]\n\tname = Mira\n\temail = mira@example.com\n";
        IO.WriteAllText(Path.Combine(Home, ".gitconfig"), own);
        string here = File("cl [1]"), below = Path.Combine(here, "shop"), drive = File("mnt/d/Code/client"), strange = File("cl 1");
        LinuxFolder[] folders = [new("\\\\wsl.localhost\\ubuntu" + here.Replace('/', '\\'), site), new(@"D:\Code\Client\", site), new(@"\\wsl$\Debian\home\mira", site)];
        void On(PublicKey? signs, params LinuxFolder[] wanted) => Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, signs, wanted)));
        On(usual.Public, folders);
        // Another program adds settings below our line. The next change brings it to the end again.
        IO.AppendAllText(Path.Combine(Home, ".gitconfig"), "[user]\n\tname = Somebody\n");
        On(usual.Public, folders);
        foreach (string folder in new[] { below, drive, strange }) GitIn(folder, "init", "-q");
        string Of(string folder, string name) => GitIn(folder, "config", name).TrimEnd('\n');
        foreach (string folder in new[] { below, drive })
        {
            Assert.Equal(("Mira \"N\" North", "mira@client.example", "key::" + company.Public.Line()), (Of(folder, "user.name"), Of(folder, "user.email"), Of(folder, "user.signingkey")));
            Assert.Equal($"\"ssh\" -F \"{Ours}/git-{site}.ssh\"", Of(folder, "core.sshCommand"));
        }
        Assert.Equal(("Somebody", "key::" + usual.Public.Line()), (Of(strange, "user.name"), Of(strange, "user.signingkey")));
        Assert.Contains($"mira@client.example namespaces=\"git\" {company.Public.Line()}\n", IO.ReadAllText(Path.Combine(Ours, "allowed_signers")));
        Assert.Contains("IdentitiesOnly yes", IO.ReadAllText(Path.Combine(Ours, $"git-{site}.ssh")));
        // Without signatures the folder still has its account. Without the folder nothing of it is left.
        On(null, folders[0]);
        Assert.Equal("mira@client.example", Of(below, "user.email"));
        Assert.Equal("mira@example.com", Of(drive, "user.email"));
        Assert.DoesNotContain("signingKey", IO.ReadAllText(Path.Combine(Ours, $"git-{site}.config")));
        On(null, folders[2]);
        Assert.Equal(["config", "known_hosts", "made"], Directory.GetFiles(Ours).Select(Path.GetFileName).Where(file => !file!.EndsWith(".pub", StringComparison.Ordinal)).Order());
        On(usual.Public, folders);
        Assert.Equal(0, Run(LinuxSetup.TurnOff(Look())).Code);
        Assert.Equal(own + "[user]\n\tname = Somebody\n", IO.ReadAllText(Path.Combine(Home, ".gitconfig")));
        Assert.False(Directory.Exists(Ours));
    }

    /// <summary>The real Git signs in one folder and nowhere else, or everywhere except in one.</summary>
    [Fact]
    public void A_folder_decides_itself_whether_Git_signs_there()
    {
        using PrivateKey usual = PrivateKey.NewEd25519(), company = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        string site = "";
        vault.Change(draft => site = draft.Add(new ServerEntry { Name = "client", Address = "github.com", Login = "git", Key = draft.Add(new KeyEntry { Name = "k", Public = company.Public.Base64, PrivateFile = new("id", draft.Store("x"u8), 1) }), Git = new("Mira North", "mira@client.example") }));
        IO.WriteAllText(Path.Combine(Home, ".gitconfig"), "[user]\n\tname = Mira\n\temail = mira@example.com\n");
        string client = File("client"), other = File("other");
        foreach (string folder in new[] { client, other }) GitIn(folder, "init", "-q");
        foreach (var (everywhere, there) in new (bool, bool?)[] { (false, true), (true, false), (true, null), (false, null), (true, true), (false, false) })
        {
            LinuxFolder folder = new("\\\\wsl.localhost\\Ubuntu" + client.Replace('/', '\\'), site, there);
            Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, everywhere ? usual.Public : null, [folder])));
            string Of(string at, string name) => GitIn(at, "config", "--default", "", name).TrimEnd('\n');
            bool signs = there ?? everywhere;
            Assert.Equal((signs ? "true" : there is null ? "" : "false", signs || there is not null ? "key::" + company.Public.Line() : ""), (Of(client, "commit.gpgSign"), Of(client, "user.signingKey")));
            Assert.Equal((everywhere ? "true" : "", everywhere ? "key::" + usual.Public.Line() : ""), (Of(other, "commit.gpgSign"), Of(other, "user.signingKey")));
            if (signs) Assert.True(Of(client, "gpg.format") == "ssh" && IO.Exists(Of(client, "gpg.ssh.program")) && IO.Exists(Of(client, "gpg.ssh.allowedSignersFile")));
            Assert.Equal(signs || everywhere, IO.Exists(Path.Combine(Ours, "allowed_signers")));
            if (signs) Assert.Contains($"mira@client.example namespaces=\"git\" {company.Public.Line()}\n", IO.ReadAllText(Path.Combine(Ours, "allowed_signers")));
            if (!everywhere && signs) Assert.DoesNotContain("* namespaces", IO.ReadAllText(Path.Combine(Ours, "allowed_signers")));
        }
        // Another choice is something new to write, so a Linux hears about it.
        Assert.Equal(3, new bool?[] { null, true, false }.Select(signs => LinuxSetup.Mark("Ubuntu", vault.Entries, null, [new(@"C:\code", site, signs)])).Distinct().Count());
        Assert.Equal(0, Run(LinuxSetup.TurnOff(Look())).Code);
        Assert.False(Directory.Exists(Ours));
    }

    /// <summary>A login with key files of its own. The real Git signs with such a file, and nothing of the way to the app is written.</summary>
    [Theory]
    [InlineData(LinuxWay.EachTime)]
    [InlineData(LinuxWay.UntilItStops)]
    public void A_login_can_use_its_own_files_without_the_app(LinuxWay way)
    {
        using PrivateKey key = PrivateKey.NewEd25519(), far = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        string id = AddServer(vault, key), site = "";
        vault.Change(draft =>
        {
            draft.Add(new ServerEntry { Name = "away", Address = "away.example", Login = "me", Key = draft.Add(new KeyEntry { Name = "far", Public = far.Public.Base64, PrivateFile = new("id", draft.Store("x"u8), 1) }), MayForward = true });
            site = draft.Add(new ServerEntry { Name = "client", Address = "github.com", Login = "git", Key = id, Git = new("Mira North", "mira@client.example") });
        });
        Directory.CreateDirectory(Path.Combine(Home, ".ssh"));
        string file = Path.Combine(Home, ".ssh", "my 100% key");
        using (var bytes = KeyFile.Write(key, "", null)) IO.WriteAllBytes(file, bytes.Bytes.ToArray());
        IO.WriteAllText(file + ".pub", key.Public.Line() + "\n");
        if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(file, UnixFileMode.UserRead);
        IO.WriteAllText(Path.Combine(Home, ".gitconfig"), "[user]\n\tname = Mira\n\temail = mira@example.com\n");
        KeysOfLogin own = new(way, new Dictionary<string, string> { [id] = "my 100% key" });
        // No app is needed, so nobody asks for Windows. Without systemd only an agent of this login can't be started.
        Tool("wslpath", "case \"$2\" in 'C:\\') echo /mnt/c/ ;; *) echo asked >> \"$HOME/../windows\" ;; esac");
        LinuxFacts Facts() => LinuxSetup.Read(Run(LinuxSetup.Look("", 0)).Said);
        Assert.Null(Facts().Lacks(way));
        Assert.Equal(way == LinuxWay.EachTime ? null : Reason.NoSystemd, (Facts() with { Session = LinuxSession.None }).Lacks(way));
        Assert.Equal(Reason.NoSshThere, (Facts() with { Ssh = null }).Lacks(way));
        // The app opened the keys here until now.
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Facts() with { Link = "/x/ssh-link.exe" }, "Ubuntu", vault.Entries, key.Public)).Code);
        string here = File("client");
        for (int time = 0; time < 2; time++) Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Facts(), "Ubuntu", vault.Entries, key.Public, [new("\\\\wsl.localhost\\Ubuntu" + here.Replace('/', '\\'), site)], own)));
        Assert.False(IO.Exists(File("windows")));
        string[] units = [.. Directory.GetFiles(Units).Select(Path.GetFileName).OfType<string>()], asked = IO.ReadAllLines(File("asked"));
        Assert.Equal(way == LinuxWay.EachTime ? [] : ["jsy-ssh-manager-keys.service"], units);
        Assert.Contains("--user disable --now jsy-ssh-manager.socket", asked);
        Assert.Equal(way == LinuxWay.UntilItStops, asked.Contains("--user enable --now jsy-ssh-manager-keys.service"));
        Assert.DoesNotContain(Directory.GetFiles(Ours), path => path.EndsWith(".pub", StringComparison.Ordinal));

        // What the real ssh reads from it.
        string text = IO.ReadAllText(Path.Combine(Ours, "config")), address = $"/run/user/{Facts().User}/jsy-ssh-manager-keys.sock";
        IO.WriteAllText(File("ssh.conf"), text);
        string[] Of(string server)
        {
            var start = new ProcessStartInfo("/usr/bin/ssh", ["-F", File("ssh.conf"), "-G", server]) { RedirectStandardOutput = true };
            using var run = Process.Start(start)!;
            return [.. run.StandardOutput.ReadToEnd().Split('\n').Where(line => line.Split(' ')[0] is "identityfile" or "identityagent" or "identitiesonly" or "addkeystoagent" or "forwardagent").Select(line => line.Replace("~/.ssh/", "", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
        }
        // Fedora reads everything twice, and the second time with the address instead of the name. Another server of the person at that address keeps its own settings.
        IO.AppendAllText(File("ssh.conf"), "\nHost other\n  HostName h.example\n  Port 2022\nMatch final all\n  Compression no\n");
        Assert.DoesNotContain("identityfile my 100%% key", Of("other"));
        Assert.DoesNotContain("identitiesonly yes", Of("other"));
        Assert.Contains("identityfile my 100%% key", Of("h.example"));
        string adds = way == LinuxWay.UntilItStops ? "true" : "false";
        string[] agent = way == LinuxWay.UntilItStops ? ["identityagent " + address] : [];
        string[] home = Of("home"), away = Of("away");
        Assert.Equal([$"addkeystoagent {adds}", "forwardagent no", "identitiesonly yes", .. agent, "identityfile my 100%% key"], home);
        // Its key isn't in this login, so ssh goes on with what it finds by itself.
        Assert.Contains("identitiesonly no", away);
        Assert.DoesNotContain("my 100", string.Join('\n', away), StringComparison.Ordinal);
        Assert.Contains("forwardagent " + (way == LinuxWay.UntilItStops ? "yes" : "no"), away);

        // The real Git signs with the file, and in its folder with the name of that account.
        Git("init", "-q");
        Git("commit", "-q", "--allow-empty", "-m", "first");
        Assert.Contains(key.Public.Fingerprint, Git("log", "-1", "--show-signature"));
        GitIn(here, "init", "-q");
        GitIn(here, "commit", "-q", "--allow-empty", "-m", "first");
        Assert.Contains("mira@client.example", GitIn(here, "log", "-1", "--format=%ae %G?"));
        Assert.Contains(key.Public.Fingerprint, GitIn(here, "log", "-1", "--show-signature"));
        Assert.Equal(way == LinuxWay.UntilItStops, IO.ReadAllText(Path.Combine(Ours, "sign")).Contains(address, StringComparison.Ordinal));

        // A key that signs and has no file here signs nothing.
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Facts(), "Ubuntu", vault.Entries, far.Public, null, own)).Code);
        Assert.False(IO.Exists(Path.Combine(Ours, "git")));
        Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOff(Facts())));
        Assert.False(Directory.Exists(Ours));
        Assert.False(Directory.Exists(Units));
        Assert.True(IO.Exists(file));
        Assert.NotEqual(LinuxSetup.Mark("U", vault.Entries, null, null, own), LinuxSetup.Mark("U", vault.Entries));
    }

    /// <summary>With the real ssh-agent, in the folder that systemd gives a login. Only a box of its own has an empty one.</summary>
    [Fact]
    public void A_key_stays_open_as_long_as_the_person_says()
    {
        string user = Run("id -u\n").Said.Trim(), run = "/run/user/" + user, socket = run + "/jsy-ssh-manager-keys.sock", open = Path.Combine(Ours, "open");
        Assert.SkipWhen(Directory.Exists(run), "Here is the session of a person.");
        try { Directory.CreateDirectory(run); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Assert.Skip("No session can be made here."); }
        Tool("systemctl", $$"""
            echo "$*" >> "$HOME/../asked"
            stop() { [ ! -f "$HOME/../agent" ] || kill "$(cat "$HOME/../agent")" 2> /dev/null; rm -f "$HOME/../agent" {{socket}}; }
            case "$*" in
                *"enable --now jsy-ssh-manager-keys.service") [ ! -S {{socket}} ] || exit 0 ;;
                *"restart jsy-ssh-manager-keys.service") stop ;;
                *"disable --now jsy-ssh-manager-keys.service") stop; exit 0 ;;
                *"restart jsy-ssh-manager-open.service") exec sh "$HOME/.ssh/jsy-ssh-manager/open/run" ;;
                *) exit 0 ;;
            esac
            line=$(sed -n 's/^ExecStart=.usr.bin.env //p' "$HOME/.config/systemd/user/jsy-ssh-manager-keys.service" | sed "s|%t|{{run}}|")
            $line > /dev/null 2>&1 < /dev/null & echo $! > "$HOME/../agent"
            """);
        const string Words = "maple 'river' $HOME \"x\" \\ ăß";
        using PrivateKey work = PrivateKey.NewEd25519(), other = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        string id = AddServer(vault, work);
        Directory.CreateDirectory(Path.Combine(Home, ".ssh"));
        void Lay(PrivateKey key, string name)
        {
            string path = Path.Combine(Home, ".ssh", name);
            using (var secret = Secret.FromText(Words)) using (var bytes = KeyFile.Write(key, "", secret)) IO.WriteAllBytes(path, bytes.Bytes.ToArray());
            IO.WriteAllText(path + ".pub", key.Public.Line() + "\n");
            if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        Lay(work, "work");
        Lay(other, "my other key");
        IO.WriteAllText(Path.Combine(Home, ".gitconfig"), "[user]\n\tname = Mira\n\temail = mira@example.com\n");
        KeyThere There(string name) => LinuxKeys.Read(Run(LinuxKeys.Look()).Said).Keys.Single(key => key.Name == name);
        void Open(string name, string? words, int minutes, bool atStart)
        {
            using var typed = words is null ? null : Secret.FromText(words);
            using var script = LinuxSetup.OpenKey(There(name), typed, minutes, atStart);
            LinuxKeys.Confirm(Run(System.Text.Encoding.UTF8.GetString(script.Bytes)).Said, name);
        }
        void On(LinuxWay way, int minutes = 0) => Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, work.Public, null, new(way, new Dictionary<string, string> { [id] = "work" }) { Minutes = minutes })));
        string Agent(string server, string before = "") => Run($"{before}\n/usr/bin/ssh -T -F \"$HOME/.ssh/config\" -G {server} | sed -n 's/^identityagent //p'\n").Said.Trim();
        bool Keeps() => Directory.GetFiles(open).Any(path => path.EndsWith(".enc", StringComparison.Ordinal) || path.EndsWith(".key", StringComparison.Ordinal));
        try
        {
            On(LinuxWay.EachTime);
            Assert.Equal(new KeyOpen(false), There("work").Open);
            Assert.Equal("", Agent("elsewhere.example"));
            Assert.Equal(Reason.WrongPassphrase, Fails(() => Open("work", "maple", 60, true)));
            Assert.Equal(Reason.KeyNeedsPassphrase, Fails(() => Open("work", null, 60, false)));
            Assert.Equal(new KeyOpen(false), There("work").Open);
            Assert.False(Keeps());

            // For an hour. ssh and Git use it, and the passphrase lies nowhere.
            Open("work", Words, 60, false);
            var now = There("work").Open!;
            Assert.True(now.IsOpen && !now.AtStart);
            Assert.InRange((now.Until!.Value - DateTimeOffset.UtcNow).TotalMinutes, 58, 60);
            Assert.Equal(new KeyOpen(false), There("my other key").Open);
            Assert.Equal(socket, Agent("elsewhere.example"));
            Git("init", "-q");
            Git("commit", "-q", "--allow-empty", "-m", "first");
            Assert.Contains(work.Public.Fingerprint, Git("log", "-1", "--show-signature"));
            Assert.False(Keeps());

            // An agent of the person goes first for every server that isn't in the vault.
            string own = File("own.sock");
            Assert.Equal("", Agent("elsewhere.example", $"ssh-agent -a '{own}' > \"$HOME/../own\"\nexport SSH_AUTH_SOCK='{own}'\nssh-keygen -q -t ed25519 -N '' -f \"$HOME/../free\"\nssh-add -q \"$HOME/../free\" 2> /dev/null").Replace("SSH_AUTH_SOCK", "", StringComparison.Ordinal));
            Run("eval \"$(cat \"$HOME/../own\")\" > /dev/null\nssh-agent -k > /dev/null\n");

            // From every start. The passphrase lies there and can't be read by looking at it.
            Open("my other key", Words, 0, true);
            Assert.True(Keeps());
            foreach (string path in Directory.GetFiles(open)) Assert.DoesNotContain("maple", IO.ReadAllText(path), StringComparison.Ordinal);
            Assert.Equal(new KeyOpen(true, null, true), There("my other key").Open);
            Run("systemctl --user restart jsy-ssh-manager-keys.service\n");
            Assert.Equal((false, false), (There("my other key").Open!.IsOpen, There("work").Open!.IsOpen));
            Run("sh \"$HOME/.ssh/jsy-ssh-manager/open/run\"\n");
            Assert.Equal(new KeyOpen(true, null, true), There("my other key").Open);
            Assert.False(There("work").Open!.IsOpen);

            // Closed now, and open again at the next start.
            LinuxKeys.Confirm(Run(LinuxSetup.CloseKeys([There("my other key"), There("work")])).Said, "");
            Assert.Equal(new KeyOpen(false, null, true), There("my other key").Open);

            // Another way to open the keys leaves it, and another time for what ssh opens brings it back at once.
            On(LinuxWay.App);
            Assert.True(IO.Exists(Path.Combine(Units, "jsy-ssh-manager-keys.service")));
            On(LinuxWay.UntilItStops);
            On(LinuxWay.UntilItStops, 15);
            Assert.Equal(new KeyOpen(true, null, true), There("my other key").Open);
            Run($"SSH_AUTH_SOCK={socket} ssh-add -q \"$HOME/../free\" 2> /dev/null\n");
            IO.Copy(File("free"), Path.Combine(Home, ".ssh", "free"));
            Assert.Equal(new KeyOpen(true, UpTo: 15), There("free").Open);

            // The way back needs no passphrase and leaves none.
            Open("my other key", null, 15, false);
            Assert.InRange((There("my other key").Open!.Until!.Value - DateTimeOffset.UtcNow).TotalMinutes, 13, 15);
            Assert.False(Keeps());
            var old = There("my other key");
            IO.AppendAllText(old.Path, "\n");
            Assert.Equal(Reason.FileChanged, Fails(() => { using var script = LinuxSetup.OpenKey(old, null, 0, false); LinuxKeys.Confirm(Run(System.Text.Encoding.UTF8.GetString(script.Bytes)).Said, old.Name); }));

            Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOff(Look())));
            Assert.False(Directory.Exists(Ours));
            Assert.False(Directory.Exists(Units));
            Assert.False(IO.Exists(socket));
        }
        finally
        {
            Run("systemctl --user disable --now jsy-ssh-manager-keys.service\n");
            Directory.Delete(run, true);
        }
    }

    /// <summary>The app is asked first, and the file is there for the time when the vault is locked.</summary>
    [Fact]
    public void A_key_that_also_lies_in_the_login_comes_after_the_app()
    {
        using var key = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        string id = AddServer(vault, key);
        KeysOfLogin own = new(LinuxWay.App, new Dictionary<string, string> { [id] = "id_ed25519" });
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, null, null, own)).Code);
        Assert.Contains($"  IdentityFile ~/.ssh/jsy-ssh-manager/{id}.pub\n  IdentityFile \"~/.ssh/id_ed25519\"\n  IdentitiesOnly yes\n", IO.ReadAllText(Path.Combine(Ours, "config")));
        // A name that would become a setting is left out.
        own = new(LinuxWay.App, new Dictionary<string, string> { [id] = "a\"\n  ProxyCommand x" });
        Assert.DoesNotContain("ProxyCommand", LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, null, null, own), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"D:\Code\Client", "/mnt/d/Code/Client")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\mira\a b", "/home/mira" + "/a b")]
    [InlineData(@"\\WSL$\ubuntu\srv", "/srv")]
    [InlineData(@"\\wsl.localhost\Debian\home", null)]
    [InlineData(@"\\nas\code", null)]
    public void A_folder_is_named_as_that_Linux_sees_it(string folder, string? expected)
    {
        LinuxFacts facts = new(1000, new(9, 6), LinuxSession.Ready, "/x", "") { Drives = "/mnt/" };
        Assert.Equal(expected, LinuxSetup.FolderIn(facts, "Ubuntu", folder));
        if (folder[1] == ':') Assert.Null(LinuxSetup.FolderIn(facts with { Drives = "" }, "Ubuntu", folder));
    }

    /// <summary>The folder for systemd goes again when the app made it, and only the part that it made. What somebody else put there stays.</summary>
    [Theory]
    [InlineData("", LinuxWay.App, false, "")]
    [InlineData("", LinuxWay.UntilItStops, false, "")]
    [InlineData(".config", LinuxWay.App, false, ".config")]
    [InlineData(".config/systemd/user", LinuxWay.App, false, ".config/systemd/user")]
    [InlineData("", LinuxWay.App, true, ".config/systemd/user")]
    public void The_folder_for_systemd_goes_only_when_it_is_ours_and_empty(string before, LinuxWay way, bool somebodyElse, string after)
    {
        if (before.Length > 0) Directory.CreateDirectory(Path.Combine(Home, before));
        using var vault = Create(VaultPath);
        KeysOfLogin own = new(way, new Dictionary<string, string>());
        for (int time = 0; time < 2; time++) Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, null, null, own)));
        Assert.NotEmpty(Directory.GetFiles(Units));
        // systemd can leave the folder of its own links behind.
        Directory.CreateDirectory(Path.Combine(Units, "sockets.target.wants"));
        if (somebodyElse) IO.WriteAllText(Path.Combine(Units, "backup.service"), "of the person");
        // Another way of the keys in between forgets nothing.
        Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOn(Look(), "Ubuntu", vault.Entries, null, null, new(LinuxWay.EachTime, new Dictionary<string, string>()))));
        Assert.Equal((0, "end\n"), Run(LinuxSetup.TurnOff(Look())));
        Assert.False(Directory.Exists(Ours));
        string[] left = [.. new[] { ".config", ".config/systemd", ".config/systemd/user" }.Where(one => Directory.Exists(Path.Combine(Home, one)))];
        Assert.Equal(after, left.LastOrDefault() ?? "");
        Assert.Equal(somebodyElse, IO.Exists(Path.Combine(Units, "backup.service")));
    }

    [Fact]
    public void Without_an_own_configuration_nothing_is_left_behind()
    {
        using var vault = Create(VaultPath);
        using var key = PrivateKey.NewEd25519();
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Look(), "Debian", vault.Entries, key.Public)).Code);
        Assert.Equal("Include jsy-ssh-manager/config\n", IO.ReadAllText(Own));
        Assert.True(IO.Exists(Path.Combine(Home, ".gitconfig")));
        Assert.Equal(0, Run(LinuxSetup.TurnOff(Look())).Code);
        Assert.False(IO.Exists(Path.Combine(Home, ".gitconfig")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(Home, ".ssh")));
    }

    [Fact]
    public void A_configuration_that_changed_after_the_look_is_left_alone()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Own)!);
        IO.WriteAllText(Own, "Host a\n");
        using var vault = Create(VaultPath);
        var facts = Look();
        IO.WriteAllText(Own, "Host b\n");
        Assert.Equal(LinuxSetup.ChangedMeanwhile, Run(LinuxSetup.TurnOn(facts, "Debian", vault.Entries)).Code);
        Assert.Equal("Host b\n", IO.ReadAllText(Own));
    }

    [Fact]
    public void A_configuration_that_is_a_link_stays_one()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Own)!);
        IO.WriteAllText(File("dotfiles"), "Host a\n");
        IO.CreateSymbolicLink(Own, File("dotfiles"));
        using var vault = Create(VaultPath);
        Assert.Equal(0, Run(LinuxSetup.TurnOn(Look(), "Debian", vault.Entries)).Code);
        Assert.Equal(File("dotfiles"), new FileInfo(Own).LinkTarget);
        Assert.StartsWith("Include ", IO.ReadAllText(File("dotfiles")));
    }

    [Fact]
    public void A_path_with_signs_that_mean_something_reaches_systemd_as_it_is()
    {
        using var vault = Create(VaultPath);
        var facts = new LinuxFacts(1000, new(9, 6), LinuxSession.Ready, "/mnt/c/Users/Ana's PC/100% $me/\"x\"/ssh-link.exe", "");
        Assert.Equal(0, Run(LinuxSetup.TurnOn(facts, "My Linux", vault.Entries)).Code);
        Assert.Contains("ExecStart=\"/mnt/c/Users/Ana's PC/100%% $$me/\\\"x\\\"/ssh-link.exe\" linux \"My Linux\"\n", IO.ReadAllText(Path.Combine(Units, "jsy-ssh-manager@.service")));
        Assert.Equal(Reason.NameNotAllowed, Fails(() => LinuxSetup.TurnOn(facts with { Link = "/a\nExecStart=/bin/x" }, "My Linux", vault.Entries)));
        Assert.Equal(Reason.NameNotAllowed, Fails(() => LinuxSetup.Look("C:\\a\nrm x")));
    }

    [Theory]
    [InlineData("\"C:\\a b\\ssh-link.exe\" -Y sign -f \"C:\\x y\\\" -n git", "-Y sign -f \"C:\\x y\\\" -n git")]
    [InlineData("C:\\a\\ssh-link.exe   linux \"My Linux\"", "linux \"My Linux\"")]
    [InlineData("\"C:/a b/ssh-link.exe\" ssh -F \"C:/x y/git.ssh\" git@github.com \"git-upload-pack 'a/b.git'\"", "ssh -F \"C:/x y/git.ssh\" git@github.com \"git-upload-pack 'a/b.git'\"")]
    [InlineData("ssh-link.exe", "")]
    public void Git_gets_its_words_through_exactly_as_it_gave_them(string line, string expected) => Assert.Equal(expected, SshManager.Link.CommandLine.AfterProgram(line));
}
