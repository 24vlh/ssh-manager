using System.Diagnostics;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>What a person pastes, which keys a new server sees, and who somebody is in Git.</summary>
public class PlaceTests : Samples
{
    private const string Mira = @"C:\Users\mira";

    [Theory]
    [InlineData("alex@nas.example.net", "alex", "nas.example.net", 22)]
    [InlineData("alex@nas:2222", "alex", "nas", 2222)]
    [InlineData("ssh -p 2222 alex@nas", "alex", "nas", 2222)]
    [InlineData("ssh -p2222 alex@nas", "alex", "nas", 2222)]
    [InlineData("$ ssh alex@nas -p 2222", "alex", "nas", 2222)]
    [InlineData("ssh -l alex nas", "alex", "nas", 22)]
    [InlineData("ssh -l alex root@nas", "alex", "nas", 22)]
    [InlineData("ssh alex@[2001:db8::1]:2222", "alex", "2001:db8::1", 2222)]
    [InlineData("alex@2001:db8::1", "alex", "2001:db8::1", 22)]
    [InlineData("ssh://alex@nas:23/", "alex", "nas", 23)]
    [InlineData("me@corp.example@nas", "me@corp.example", "nas", 22)]
    [InlineData("nas", "", "nas", 22)]
    public void A_typed_server_is_understood(string typed, string login, string address, int port)
    {
        var read = TypedServer.Read(typed)!;
        Assert.Equal((login, address, port, false), (read.Login, read.Address, read.Port, read.IsGit));
        Assert.Empty(read.NotUsed);
    }

    [Theory]
    [InlineData("github.com", "github.com", 22)]
    [InlineData("git@GitHub.com:mira/site.git", "github.com", 22)]
    [InlineData("git clone --depth 1 git@github.com:mira/site.git site", "github.com", 22)]
    [InlineData("https://github.com/mira/site", "github.com", 22)]
    [InlineData("https://git.example/team/site.git", "git.example", 22)]
    [InlineData("ssh://git@git.example:2222/team/site.git", "git.example", 2222)]
    [InlineData("git@git.example:team/site.git", "git.example", 22)]
    public void An_address_of_a_repository_is_one(string typed, string address, int port)
    {
        var read = TypedServer.Read(typed)!;
        Assert.Equal(("git", address, port, true), (read.Login, read.Address, read.Port, read.IsGit));
    }

    /// <summary>Only four things of a line count. What could start a program, open a port or weaken the check of the server is shown and left out.</summary>
    [Fact]
    public void Other_options_of_a_line_are_only_named()
    {
        var read = TypedServer.Read(@"ssh -vA -o ProxyCommand=""evil %h"" -i """ + Mira + @"\my keys\web.pem"" -L 8080:localhost:80 -oStrictHostKeyChecking=no -F evil.conf -i second -p 22 ubuntu@203.0.113.20 -t sudo reboot")!;
        Assert.Equal(("ubuntu", "203.0.113.20", 22, Mira + @"\my keys\web.pem"), (read.Login, read.Address, read.Port, read.KeyFile));
        Assert.Equal(["-v", "-A", "-o ProxyCommand=evil %h", "-L 8080:localhost:80", "-o StrictHostKeyChecking=no", "-F evil.conf", "-i second", "-t", "sudo reboot"], read.NotUsed);
        // The first login counts, as in ssh. The other one is named, so that nobody wonders.
        Assert.Equal(["-l alex"], TypedServer.Read("ssh root@nas -l alex") is { Login: "root" } two ? two.NotUsed : []);
        Assert.Equal("~/my keys/a", TypedServer.Read(@"ssh -i ~/my\ keys/a nas")!.KeyFile);
    }

    [Theory]
    [InlineData("ssh -J home-server nas", "home-server", 0)]
    [InlineData("ssh -Jmira@gate.example:2222 alex@nas", "mira@gate.example:2222", 0)]
    [InlineData("ssh -J one -J two nas", "one", 1)]
    [InlineData("ssh -J one,two nas", "", 1)]
    [InlineData("ssh -J \"a b\" nas", "", 1)]
    [InlineData("ssh -J git@github.com nas", "", 1)]
    public void The_server_in_front_is_read_too(string typed, string through, int left)
    {
        var read = TypedServer.Read(typed)!;
        Assert.Equal((through, "nas", left), (read.Through, read.Address, read.NotUsed.Length));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ssh")]
    [InlineData("-oProxyCommand=evil")]
    [InlineData("alex@-evil")]
    [InlineData("-x@nas")]
    [InlineData("alex@nas:99999")]
    [InlineData("alex@nas ls")]
    [InlineData("alex@na%s")]
    [InlineData("alex@nas:")]
    [InlineData("ssh -p")]
    [InlineData("ssh -p x nas")]
    [InlineData("ssh -l -x nas")]
    [InlineData("ssh -? nas")]
    [InlineData("ssh \"nas")]
    [InlineData(@"C:\Users\mira")]
    [InlineData("C:/Users/mira")]
    [InlineData("https://nas.example/page")]
    [InlineData("file:///etc/passwd")]
    [InlineData("two words")]
    public void A_dangerous_or_unclear_one_is_not(string typed) => Assert.Null(TypedServer.Read(typed));

    [Fact]
    public void The_known_sites_have_whole_keys()
    {
        foreach (var site in GitSites.All)
        {
            Assert.Equal(3, site.HostKeys.Length);
            Assert.All(site.HostKeys, key => Assert.True(PublicKey.TryReadBase64(key, out var read) && read.IsKnown));
            Assert.Equal(site, GitSites.Find(site.Address.ToUpperInvariant() + "."));
        }
        // The fingerprint that GitHub publishes for its Ed25519 key.
        Assert.True(PublicKey.TryReadBase64(GitSites.Find("github.com")!.HostKeys[0], out var github));
        Assert.Equal("SHA256:+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU", github.Fingerprint);
        Assert.Equal("GitHub", GitSites.Of(github)!.Name);
        Assert.Null(GitSites.Find("github.com.evil.example"));
    }

    // ---- Which keys a new server sees

    private static string Key(Draft draft, string name, PrivateKey key, bool whole = true) =>
        draft.Add(new KeyEntry { Name = name, Public = key.Public.Base64, PrivateFile = whole ? new("id", draft.Store("x"u8), 1) : null });

    [Fact]
    public void A_new_server_sees_only_the_keys_for_servers()
    {
        var made = Enumerable.Range(0, 11).Select(_ => PrivateKey.NewEd25519()).ToArray();
        using var vault = Create(VaultPath);
        string signs = "", both = "";
        vault.Change(draft =>
        {
            void Server(string name, string address, string key) => draft.Add(new ServerEntry { Name = name, Address = address, Login = "a", Key = key });
            string home = Key(draft, "Home", made[0]), work = Key(draft, "Work", made[1]), github = Key(draft, "GitHub", made[2]), own = Key(draft, "Forge", made[3]);
            both = Key(draft, "Both", made[4]);
            signs = Key(draft, "Signs", made[5]);
            Key(draft, "Old", made[6]);
            Server("nas", "nas", home); Server("web", "web", home); Server("db", "192.0.2.7", work); Server("GitHub", "github.com", github); Server("one", "one", both); Server("GitLab", "gitlab.com", both); Server("two", "two", signs);
            draft.Add(new ServerEntry { Name = "forge", Address = "git.example", Login = "git", Key = own, Git = new() });
            Server("three", "three", Key(draft, "Public only", made[7], false));
            // The key of GitHub a second time, under a name that is used for a server.
            Server("four", "four", Key(draft, "GitHub again", made[2]));
        });
        string[] Names(KeyOffer offer) => [.. offer.Keys.Select(entry => entry.Current.Key!.Name)];
        var offer = KeyOffer.For(vault.Entries, [signs], "203.0.113.20");
        Assert.Equal(["Home", "Work"], Names(offer));
        Assert.Equal(["Both", "Forge", "GitHub", "GitHub again", "Old", "Signs"], offer.Others.Select(entry => entry.Current.Key!.Name).Order());
        // A key that is good for another login on the same server comes first.
        Assert.Equal(["Work", "Home"], Names(KeyOffer.For(vault.Entries, [signs], "192.0.2.7")));
        // A key that the person named goes alone, also one of Git. A key that the vault doesn't have offers nothing in its place.
        Assert.Equal(["GitHub"], Names(KeyOffer.For(vault.Entries.Where(entry => entry.Current.Key?.Name != "GitHub again"), [signs], "x", made[2].Public)));
        Assert.Empty(KeyOffer.For(vault.Entries, [signs], "x", made[10].Public).Keys);
        vault.Change(draft => { for (int i = 7; i < 11; i++) draft.Add(new ServerEntry { Name = "more" + i, Address = "more", Login = "a", Key = Key(draft, "More" + i, made[i]) }); });
        Assert.Equal(KeyOffer.Most, KeyOffer.For(vault.Entries, [signs], "x").Keys.Length);
        foreach (var key in made) key.Dispose();
    }

    [Fact]
    public void The_only_key_goes_to_a_new_server_and_among_several_the_person_chooses()
    {
        using PrivateKey first = PrivateKey.NewEd25519(), second = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        Assert.Empty(KeyOffer.For(vault.Entries, [], "x").Keys);
        string id = "";
        vault.Change(draft => { id = Key(draft, "Home", first); Key(draft, "Home again", first); });
        Assert.Equal("Home", Assert.Single(KeyOffer.For(vault.Entries, [], "x").Keys).Current.Key!.Name);
        // It signs for Git, so it could tell who somebody is.
        Assert.Empty(KeyOffer.For(vault.Entries, [id], "x").Keys);
        vault.Change(draft => Key(draft, "Work", second));
        var offer = KeyOffer.For(vault.Entries, [], "x");
        Assert.Empty(offer.Keys);
        Assert.Equal(3, offer.Others.Length);
    }

    // ---- Two people in Git

    private static readonly string Git = OperatingSystem.IsWindows() ? "git.exe" : "/usr/bin/git";

    private static string Say(string program, string[] arguments, string home, string folder)
    {
        var start = new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = folder };
        (start.Environment["HOME"], start.Environment["GIT_CONFIG_NOSYSTEM"], start.Environment["GIT_CONFIG_GLOBAL"]) = (home, "1", Path.Combine(home, ".gitconfig"));
        foreach (string name in new[] { "GIT_DIR", "GIT_SSH", "GIT_SSH_COMMAND", "SSH_AUTH_SOCK" }) start.Environment.Remove(name);
        using var run = Process.Start(start)!;
        var wrong = run.StandardError.ReadToEndAsync();
        string said = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        return (said + wrong.Result).Trim();
    }

    /// <summary>In the folder of the company every way to the site leads to the company's account. A usual account that quietly steps in would show the wrong name.</summary>
    [Fact]
    public void A_folder_has_its_own_account_and_never_falls_back_to_the_other()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("The stand-in for ssh is a shell script. The turn in the VM uses the real one."); return; }
        string home = Directory.CreateDirectory(File("home")).FullName, ssh = Directory.CreateDirectory(Path.Combine(home, ".ssh")).FullName, app = Path.Combine(ssh, SshConfigWriter.Folder);
        string work = Directory.CreateDirectory(File("My [work] *")).FullName, inner = Directory.CreateDirectory(Path.Combine(work, "Alex")).FullName, beside = Directory.CreateDirectory(File("My w")).FullName, global = Path.Combine(home, ".gitconfig");
        using PrivateKey mine = PrivateKey.NewEd25519(), company = PrivateKey.NewEd25519();
        using var vault = Create(VaultPath);
        string usual = "", other = "", key = "";
        vault.Change(draft =>
        {
            usual = draft.Add(new ServerEntry { Name = "GitHub", Address = "github.com", Login = "git", Key = Key(draft, "GitHub", mine), Git = new(), IsForAddress = true });
            other = draft.Add(new ServerEntry { Name = "github-work", Address = "github.com", Login = "git", Key = key = Key(draft, "Work", company), Git = new("Mira \"M\" North", "mira@company.example") });
        });
        // The person's own rules. The second one leads around ssh for a push, as many guides advise it for the other direction.
        IO.WriteAllText(global, "[user]\n\tname = Mira\n\temail = mira@home.example\n[url \"git@github.com:\"]\n\tpushInsteadOf = https://github.com/\n");
        string before = IO.ReadAllText(global);
        IO.WriteAllText(Path.Combine(ssh, "config"), "Host nas\n  User alex\n");
        IO.WriteAllText(File("ssh"), "#!/bin/sh\necho \"ssh $*\" >&2\nexit 1\n");
        IO.SetUnixFileMode(File("ssh"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        new SshSetup(ssh, "//./pipe/x").TurnOn(vault.Entries, [other]);
        var site = vault.Find(other)!.Current.Server!;
        string configuration = Path.Combine(app, SshConfigWriter.ForFolder(other));
        var git = new GitSetup(Git, Path.Combine(app, "git.json")) { File = global };
        var wanted = GitSetup.Wanted(File("ssh"), "/link", "/allowed", mine.Public, true);
        // The window names every setting before anybody turns it on.
        Assert.Equal(GitSetup.Names.Order(), wanted.Keys.Order());
        GitFolder folder = new(work, other, GitSetup.ForFolder(site, company.Public, File("ssh"), configuration, new(true, "/link", "/allowed")));
        git.TurnOn(wanted, [folder]);
        git.TurnOn(wanted, [folder]);
        Assert.True(git.FoldersCount);

        string site1 = Path.Combine(work, "site"), site2 = Path.Combine(beside, "site");
        foreach (string place in new[] { site1, site2 }) Say(Git, ["init", "-q", place], home, File(""));
        string[] Who(string place) => [Say(Git, ["config", "user.name"], home, place), Say(Git, ["config", "user.email"], home, place), Say(Git, ["config", "user.signingKey"], home, place)];
        Assert.Equal(["Mira \"M\" North", "mira@company.example", "key::" + company.Public.Line()], Who(site1));
        Assert.Equal(["Mira", "mira@home.example", "key::" + mine.Public.Line()], Who(site2));
        // Every way of naming the repository, also while there is no repository yet.
        foreach (string address in new[] { "git@github.com:a/b.git", "ssh://git@github.com/a/b.git", "https://github.com/a/b.git" })
        {
            Assert.Contains($"-F {configuration}", Say(Git, ["clone", address, "new"], home, work));
            Assert.Contains($"-F {configuration}", Say(Git, ["push", address, "HEAD"], home, Committed(site1)));
            if (!address.StartsWith("https", StringComparison.Ordinal)) Assert.DoesNotContain("-F", Say(Git, ["clone", address, "new"], home, beside));
        }
        // And that configuration knows one key for the site, whatever the usual one says. Everything else is as always.
        IO.WriteAllText(File("folder.ssh"), IO.ReadAllText(configuration).Replace("~/.ssh", ssh).Replace("Include config", $"Include \"{Path.Combine(ssh, "config")}\""));
        IO.WriteAllText(Path.Combine(ssh, "config"), IO.ReadAllText(Path.Combine(ssh, "config")).Replace("Include jsy", $"Include {ssh}/jsy"));
        foreach (string name in new[] { "github.com", "github-work" })
            Assert.Equal([$"identityfile {ssh}/{SshConfigWriter.Folder}/{key}.pub"], Say("ssh", ["-F", File("folder.ssh"), "-G", name], home, work).Split('\n').Where(line => line.StartsWith("identityfile", StringComparison.Ordinal)));
        Assert.Contains("user alex", Say("ssh", ["-F", File("folder.ssh"), "-G", "nas"], home, work));
        // Outside, the address leads to the usual account.
        Assert.Contains("\nHost GitHub\n", IO.ReadAllText(Path.Combine(app, "config")));
        Assert.Contains("\nMatch originalhost github.com\n", IO.ReadAllText(Path.Combine(app, "config")));
        Assert.Contains("\nHost github-work\n", IO.ReadAllText(Path.Combine(app, "config")));

        // The folder has to stand below what it changes. The app sees when another program broke that.
        Say(Git, ["config", "--global", "--unset-all", "user.email"], home, home);
        Say(Git, ["config", "--global", "--remove-section", "user"], home, home);
        Say(Git, ["config", "--global", "user.email", "late@home.example"], home, home);
        Assert.False(git.FoldersCount);
        // The nearer of two folders counts, in whatever order they come.
        string third = "";
        vault.Change(draft => third = draft.Add(new ServerEntry { Name = "github-alex", Address = "github.com", Login = "git", Key = key, Git = new("Alex", "alex@club.example") }));
        git.TurnOn(wanted, [new(inner, third, GitSetup.ForFolder(vault.Find(third)!.Current.Server!, company.Public, File("ssh"), configuration, new(true, "/link", "/allowed"))), folder]);
        Assert.True(git.FoldersCount);
        Assert.Equal("mira@company.example", Who(site1)[1]);
        Say(Git, ["init", "-q", Path.Combine(inner, "x")], home, home);
        Assert.Equal("alex@club.example", Who(Path.Combine(inner, "x"))[1]);

        // Taken back, nothing of it is left.
        IO.WriteAllText(global, IO.ReadAllText(global).Replace("late@", "mira@"));
        git.TurnOff();
        Assert.DoesNotContain("includeIf", IO.ReadAllText(global), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(app, "git-*.config"));
        Assert.Equal("mira@home.example", Who(site1)[1]);
        new SshSetup(ssh, "//./pipe/x").Update(vault.Entries);
        Assert.False(IO.Exists(configuration));
        Assert.Contains("pushInsteadOf = https://github.com/", IO.ReadAllText(global));
        Assert.Contains("[url", before);

        string Committed(string place)
        {
            Say(Git, ["-c", "commit.gpgSign=false", "commit", "-q", "--allow-empty", "-m", "x"], home, place);
            return place;
        }
    }

    [Theory]
    [InlineData("Mira", "mira")]
    [InlineData("Mira", "mira@x\n[core]")]
    [InlineData("Mira\n[core]", "mira@x.example")]
    [InlineData("Mira <a>", "mira@x.example")]
    [InlineData("", "mira@x.example")]
    public void A_name_that_would_become_a_setting_is_refused(string name, string address)
    {
        using var key = PrivateKey.NewEd25519();
        var site = new ServerEntry { Name = "w", Address = "github.com", Login = "git", Git = new(name, address) };
        Assert.Equal(Reason.NameNotAllowed, Fails(() => GitSetup.ForFolder(site, key.Public, "/ssh", "/c", new(true, "/link", "/allowed"))));
    }
}
