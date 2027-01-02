using System.Diagnostics;

namespace SshManager.Window.Tests;

/// <summary>What a test needs around the desk: a PC, a person, and an end that leaves nothing running.</summary>
public abstract class DeskTest : IAsyncDisposable
{
    protected const string Words = "copper lantern orbit";
    private readonly List<IAsyncDisposable> open = [];
    private readonly List<IDisposable> servers = [];

    protected string Folder { get; } = Directory.CreateTempSubdirectory("sshm-desk-").FullName;
    private protected TestPerson Person { get; } = new();
    private protected TestComputer Pc => field ??= new(Path.Combine(Folder, "pc"));

    // The person chose another language. Only the test that says so hears it, because the others run at the same time.
    private static readonly AsyncLocal<bool> elsewhere = new();
    protected static bool IsElsewhere { set => elsewhere.Value = value; }
    // Every sentence that the work of this test makes. So a test can do something in the middle of that work, always at the same place.
    private static readonly AsyncLocal<Action<string>?> hears = new();
    protected static Action<string>? Hears { set => hears.Value = value; }
    static DeskTest() => Texts.Elsewhere = (text, number, values) =>
    {
        hears.Value?.Invoke(text);
        return elsewhere.Value ? "ELSEWHERE " + string.Format(System.Globalization.CultureInfo.InvariantCulture, text.Split('|')[0], number is { } many ? [many, .. values] : values) : null;
    };

    protected static Secret Typed(string text = Words) => Secret.FromText(text);

    /// <summary>Start the app. A second call is the next start.</summary>
    private protected RealDesk Start(TestComputer? pc = null)
    {
        var desk = new RealDesk(pc ?? Pc, Person, looksByItself: false);
        open.Add(desk);
        return desk;
    }

    private protected TestServer Serve(string login, string? greeting = null)
    {
        var server = new TestServer(Path.Combine(Folder, "server" + servers.Count), login, greeting);
        servers.Add(server);
        return server;
    }

    private protected string LinuxHome => HomeOf("");
    /// <summary>The home of a login of that Linux. The usual one has no name here.</summary>
    private protected string HomeOf(string login) => Path.Combine(Folder, "linux", "home" + (login.Length == 0 ? "" : "-" + login));

    /// <summary>A Linux in a folder: the scripts of the engine run in the real shell, and small stand-ins answer for what only a WSL has.</summary>
    private protected void HaveLinux(string name, bool hasSystemd = true, bool hasSsh = true)
    {
        string tools = Path.Combine(Folder, "linux", "bin");
        Directory.CreateDirectory(LinuxHome);
        if (Directory.Exists(tools)) Directory.Delete(tools, true);
        Directory.CreateDirectory(tools);
        void Tool(string tool, string does)
        {
            File.WriteAllText(Path.Combine(tools, tool), "#!/bin/sh\n" + does + "\n");
            File.SetUnixFileMode(Path.Combine(tools, tool), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        Tool("systemctl", hasSystemd ? "exit 0" : "exit 1");
        Tool("ssh-link.exe", "exit 2");
        Tool("wslpath", $"case \"$2\" in 'C:\\') echo '{Folder}/linux/c/' ;; *) printf '%s' '{tools}/ssh-link.exe' ;; esac");
        foreach (string usual in new[] { "sh", "base64", "cat", "mkdir", "rm", "mv", "cp", "chmod", "sed", "grep", "printf", "id", "ls", "head", "cut", "tr", "test", "readlink", "dirname", "cmp", "mktemp", "sha256sum", "git", "ssh-keygen", "awk", "uname", "rmdir", "touch", "sort", "find", "ln", "env", "timeout", "sleep", "date", "stat", "od", "tail", "wc", "env", "ssh-agent", "ssh-add" }.Distinct())
            if (File.Exists("/usr/bin/" + usual)) File.CreateSymbolicLink(Path.Combine(tools, usual), "/usr/bin/" + usual);
        if (hasSsh) Tool("ssh", "echo 'OpenSSH_9.6p1 Ubuntu-3ubuntu13.5, OpenSSL 3.0.13' >&2");
        if (!Pc.Has.Contains(name)) Pc.Has.Add(name);
        // The accounts are invented. Those of the computer that tests never appear.
        Tool("getent", $"echo 'root:x:0:0:root:{HomeOf("root")}:/bin/bash'; echo 'daemon:x:1:1:daemon:/usr/sbin:/usr/sbin/nologin'; echo \"mira:x:$(id -u):1000::{LinuxHome}:/bin/bash\"");
        Pc.Linux = (who, script) =>
        {
            string home = HomeOf(LinuxName.Parts(who).Login);
            Directory.CreateDirectory(home);
            var start = new ProcessStartInfo("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = home };
            (start.Environment["HOME"], start.Environment["PATH"]) = (home, tools);
            start.Environment.Remove("XDG_CONFIG_HOME");
            using var run = Process.Start(start)!;
            run.StandardInput.BaseStream.Write(script);
            run.StandardInput.Close();
            var wrong = run.StandardError.ReadToEndAsync();
            using var said = new MemoryStream();
            run.StandardOutput.BaseStream.CopyTo(said);
            run.WaitForExit();
            return (run.ExitCode, said.ToArray());
        };
    }

    private protected static async Task<string> Refused(Func<Task> what) => (await Assert.ThrowsAsync<DeskProblem>(what)).Message;
    private protected static string Refused(Action what) => Assert.Throws<DeskProblem>(what).Message;

    public async ValueTask DisposeAsync()
    {
        foreach (var one in open) await one.DisposeAsync();
        foreach (var one in servers) one.Dispose();
        Directory.Delete(Folder, true);
        GC.SuppressFinalize(this);
    }
}

/// <summary>The most important job from its beginning to its end: a vault, a key, Git signs in with it, and after the lock nothing gets a key any more.</summary>
public sealed class FirstJobTests : DeskTest
{
    [Fact]
    public async Task Git_logs_in_with_a_key_of_the_vault_until_it_is_locked()
    {
        var site = Serve("git", "Hi there, mira! You've successfully authenticated, but there is no shell.");
        Pc.Run("/usr/bin/git", site.Home, "init", "-q", "--bare", "-b", "main", "shop.git");
        var desk = Start();
        Assert.Null(desk.Now.Vault);

        // A vault and a key.
        await desk.Create(desk.FreePath("My keys"), Typed());
        Assert.True(desk.Now.IsOpen);
        var key = await desk.MakeKey("My site", KeyKind.Usual, null);
        Assert.Equal("Ed25519", key.Kind);

        // The keys work for ssh and Git on this PC. The first signature for Git needs a yes.
        await desk.Change(desk.Now.Pc with { Windows = true, Git = true, SignsWith = "My site" });
        await desk.Settled;
        Assert.Equal(["Windows", "Git"], desk.Now.WorksIn);
        Assert.Equal("", desk.Now.Trouble);
        // Linux needs a mark that a program may run, which a copy in Windows doesn't.
        File.SetUnixFileMode(Path.Combine(Pc.SshFolder, "jsy-ssh-manager", "ssh-link.exe"), UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);

        // The site: its key is compared, then it doesn't know the key yet, then it does.
        using (var visit = desk.Visit($"ssh://git@127.0.0.1:{site.Port}/shop.git"))
        {
            var first = Assert.IsType<FirstTime>(await visit.Go(default));
            Assert.Equal(site.Host.Public.Fingerprint, first.Key.Value);
            var none = Assert.IsType<NoKeyFits>(await visit.Trust(first.Key, default));
            Assert.Equal(("git", false), (none.Login, none.TakesPassword));
            var there = new GitSite("My-site", "127.0.0.1");
            Assert.Null(await desk.AskSite(there, "My site", default));
            site.Let(desk.PublicLine("My site"));
            Assert.Equal("mira", await desk.AskSite(there, "My site", default));
            desk.Use(there, "My site", "mira");
        }
        await desk.Settled;
        var place = Assert.Single(desk.Now.Places);
        Assert.Equal(("My-site", "mira", "My site", PlaceState.Works, true, site.Port), (place.Name, place.Who, place.Key, place.State, place.IsGit, place.Port));
        Assert.Equal(["My-site"], desk.Now.Keys[0].Opens);
        Assert.True(desk.Now.Keys[0].Signs);

        // Git gets a project, signs a commit and sends it. Nobody is asked for the login.
        string work = Path.Combine(Folder, "work"), shop = Path.Combine(work, "shop");
        (int Code, string Said) Git(params string[] words) => Pc.Run(Pc.Git!, Directory.Exists(shop) ? shop : work, words);
        Assert.Equal((0, ""), (Git("config", "--global", "user.name", "Mira North").Code, ""));
        Git("config", "--global", "user.email", "mira@example.com");
        var cloned = Git("clone", "-q", "git@127.0.0.1:shop.git");
        Assert.True(cloned.Code == 0, cloned.Said + site.Log);
        File.WriteAllText(Path.Combine(shop, "a.txt"), "one");
        Git("add", ".");
        Assert.NotEqual(0, Git("commit", "-q", "-m", "one").Code);
        Assert.Equal(["sign: Git, My site, Mira North"], Person.Asked);
        desk.AskAgain();
        Person.MaySign = Allowed.UntilLocked;
        var made = Git("commit", "-q", "-m", "one");
        Assert.True(made.Code == 0, made.Said);
        Assert.Contains("Good \"git\" signature", Git("log", "--show-signature", "-1").Said, StringComparison.Ordinal);
        var sent = Git("push", "-q", "origin", "HEAD");
        Assert.True(sent.Code == 0, sent.Said);

        // Locked: Git gets nothing, and the person is asked for the password.
        Person.Asked.Clear();
        desk.Lock();
        Assert.False(desk.Now.IsOpen);
        Assert.Empty(desk.Now.Keys);
        Assert.NotEqual(0, Git("fetch", "-q").Code);
        Assert.Equal(["locked: Git, My-site, My site"], Person.Asked);
        File.WriteAllText(Path.Combine(shop, "a.txt"), "two");
        desk.AskAgain();
        Assert.NotEqual(0, Git("commit", "-q", "-am", "two").Code);
        Assert.Equal(2, Person.Asked.Count);

        // With the password it goes on where it stood.
        desk.AskAgain();
        Person.WhenLocked = async () => Assert.True(await desk.Open(Typed()));
        var again = Git("fetch", "-q");
        Assert.True(again.Code == 0, again.Said);
        Assert.True(desk.Now.IsOpen);
        Assert.Contains(desk.Uses, use => use is { Key: "My site", Where: "My-site", By: "Git", Refused: "" });
        Assert.Contains(desk.Uses, use => use is { Where: "Signed a commit", Refused: "" });
    }
}
