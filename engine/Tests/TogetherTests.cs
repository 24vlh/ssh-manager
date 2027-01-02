using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>
/// SSH Manager and WSL Manager in one login of one Linux, with the real scripts of both, the real systemd, ssh, sshd and Git. Only engine/together.sh runs it, in a throwaway container without a network, because
/// it changes the login it runs in. The steps follow each other: both are set up, the Linux starts again while no app is there, and then each one goes while the other stays.
/// </summary>
public sealed class TogetherTests : Samples
{
    private const string Passphrase = "amber river stone";
    private static readonly string Home = Environment.GetEnvironmentVariable("HOME") ?? "";
    private static readonly string Theirs = Environment.GetEnvironmentVariable("SSHM_TOGETHER") ?? "";
    private static string Ssh => Path.Combine(Home, ".ssh");
    private Func<string> turnOn = () => "";

    private static void Step(string name) => Assert.SkipWhen(Theirs.Length == 0 || Environment.GetEnvironmentVariable("SSHM_STEP") != name, "Only engine/together.sh runs this, in a container.");

    private static (int Code, string Said, string Wrong) Shell(string script, params string[] words)
    {
        var start = new ProcessStartInfo("/bin/sh", ["-s", "--", .. words]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Home };
        using var run = Process.Start(start)!;
        run.StandardInput.Write(script);
        run.StandardInput.Close();
        var wrong = run.StandardError.ReadToEndAsync();
        string said = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        return (run.ExitCode, said, wrong.Result);
    }

    private static string Ours(string script)
    {
        var (code, said, wrong) = Shell(script);
        Assert.Equal((0, ""), (code, wrong));
        return said;
    }

    /// <summary>A word of WSL Manager, as its engine sends it: the secrets, then the two scripts, and a last line that shows that it came to its end.</summary>
    private static string TheirsSay(string secret, params string[] words)
    {
        static string Quoted(string text) => "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
        string Part(string name) => IO.ReadAllText(Path.Combine(Theirs, name));
        string said = Shell($"secret={Quoted(secret)}\nfresh=''\nbytes=''\nrun_text={Quoted(Part("ssh-run.sh"))}\n{Part("common.sh")}{Part("ssh.sh")}\n\necho the-end\n", words).Said;
        Assert.EndsWith("the-end\n", said, StringComparison.Ordinal);
        return said;
    }

    private static string TheirsDo(params string[] words)
    {
        string said = TheirsSay("", words);
        Assert.DoesNotContain("\nno ", "\n" + said, StringComparison.Ordinal);
        return said;
    }

    private static LinuxFacts Facts() => LinuxSetup.Read(Ours(LinuxSetup.Look("", 30)));
    private static KeyThere Key(string name) => LinuxKeys.Read(Ours(LinuxKeys.Look())).Keys.Single(key => key.Name == name);
    private static IReadOnlyList<LinuxTunnel> Tunnels => LinuxTunnels.Read(Ours(LinuxTunnels.Look()));
    private static string? Start(int number) => LinuxTunnels.WhyNot(Ours(LinuxTunnels.Start(number)));
    private static void Gets(string server)
    {
        var (code, said, _) = Shell($"ssh -o BatchMode=yes -o StrictHostKeyChecking=yes {server} echo in");
        if ((code, said) != (0, "in\n")) Assert.Fail($"{server} lets nobody in.\n{Shell($"ssh -v -o BatchMode=yes -o StrictHostKeyChecking=yes {server} true").Wrong}\n{IO.ReadAllText(Path.Combine(Ssh, "jsy-linux", "config"))}\n{IO.ReadAllText(Path.Combine(Ssh, "jsy-ssh-manager", "config"))}");
    }
    /// <summary>The identity that a server shows here, as the person has confirmed it in our app.</summary>
    private static string Shown(int port) => IO.ReadLines(Path.Combine(Ssh, "known_hosts")).Select(line => line.Split(' ')).First(part => part[0] == $"[127.0.0.1]:{port}" && part[1] == "ssh-ed25519")[2];

    private static string[] Config => IO.ReadAllLines(Path.Combine(Ssh, "config"));

    /// <summary>The first words of the ssh server at the end of a tunnel. systemd needs up to some seconds after a start of Linux.</summary>
    private static string Hears(int port)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                using var client = new TcpClient("127.0.0.1", port) { ReceiveTimeout = 5000 };
                byte[] first = new byte[4];
                client.GetStream().ReadExactly(first);
                return Encoding.ASCII.GetString(first);
            }
            catch (Exception error) when (error is SocketException or IOException && i < 100) { Thread.Sleep(300); }
        }
    }

    private static bool Listens(int port)
    {
        try { using var client = new TcpClient("127.0.0.1", port); return true; }
        catch (SocketException) { return false; }
    }

    private void SetUpOurs()
    {
        using var key = PrivateKey.NewEd25519();
        using var typed = Secret.FromText(Passphrase);
        Directory.CreateDirectory(Ssh);
        string file = Path.Combine(Ssh, "work");
        using (var bytes = KeyFile.Write(key, "", typed)) IO.WriteAllBytes(file, bytes.Bytes.ToArray());
        IO.WriteAllText(file + ".pub", key.Public.Line() + "\n");
        if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        IO.AppendAllText("/shared/listed", key.Public.Line() + "\n");
        using var vault = Create(VaultPath);
        string id = "";
        vault.Change(draft => draft.Add(new ServerEntry { Name = "shop", Address = "127.0.0.1", Port = 2201, Login = "deploy", HostKeys = [new(Shown(2201), default)], Key = id = draft.Add(new KeyEntry { Name = "work", Public = key.Public.Base64, PrivateFile = new("work", draft.Store("x"u8), 1) }) }));
        // The app looks before it writes, each time. A script from an earlier look refuses when WSL Manager has changed something since.
        var (entries, shown) = (vault.Entries, key.Public);
        turnOn = () => LinuxSetup.TurnOn(Facts(), "Debian", entries, shown, null, new(LinuxWay.UntilItStops, new Dictionary<string, string> { [id] = "work" }));
        Assert.Equal("end\n", Ours(turnOn()));
        using var script = LinuxSetup.OpenKey(Key("work"), typed, 0, true);
        LinuxKeys.Confirm(Ours(Encoding.UTF8.GetString(script.Bytes)), "work");
        if (Tunnels.All(one => one.Name != "Ours")) Assert.True(LinuxTunnels.ReadNumber(Ours(LinuxTunnels.Save(new(0, "Ours", TunnelKind.ToThere, "shop", 7001, "127.0.0.1:2202", true)))) > 0);
    }

    private static void SetUpTheirs()
    {
        Assert.Contains("ready", TheirsSay("it's a \"long\" word", "make", "ed25519", "256", "id_main", "mira@shop", "start"));
        IO.AppendAllText("/shared/listed", IO.ReadAllText(Path.Combine(Ssh, "id_main.pub")));
        TheirsDo("server", "web-1", "127.0.0.1", "deploy", "2202", "id_main", "-", "-");
        int next = Tunnels.Select(one => one.Number).DefaultIfEmpty(0).Max() + 1;
        TheirsDo("tunnel", next.ToString(CultureInfo.InvariantCulture), "Theirs", "local", "web-1", "7002", "127.0.0.1:2201", "on");
    }

    private static void BothWork()
    {
        Gets("shop");
        Gets("web-1");
        Assert.Equal("SSH-", Hears(7001));
        Assert.Equal("SSH-", Hears(7002));
        Assert.Equal(["Ours Runs", "Theirs Runs"], Tunnels.Select(one => $"{one.Name} {one.State}").Order());
        string look = TheirsDo("look");
        Assert.Equal(2, look.Split('\n').Count(line => line.StartsWith("tunnel\t", StringComparison.Ordinal) && line.Contains("\truns", StringComparison.Ordinal)));
    }

    [Fact]
    public void Step_1_Both_are_set_up_in_one_login()
    {
        Step("1");
        string before = IO.ReadAllText(Path.Combine(Ssh, "config"));
        bool oursFirst = Environment.GetEnvironmentVariable("SSHM_FIRST") != "theirs";
        if (oursFirst) { SetUpOurs(); SetUpTheirs(); } else { SetUpTheirs(); SetUpOurs(); }

        // Our line stays the first whoever came first, and what the person wrote stands below both.
        Assert.Equal(["Include jsy-ssh-manager/config", "Include jsy-linux/config"], Config.Where(line => line.StartsWith("Include", StringComparison.Ordinal)));
        Assert.EndsWith(before, IO.ReadAllText(Path.Combine(Ssh, "config")), StringComparison.Ordinal);

        // Each one starts the tunnel of the other.
        string Number(string name) => Tunnels.Single(one => one.Name == name).Number.ToString(CultureInfo.InvariantCulture);
        Assert.Null(Start(int.Parse(Number("Theirs"), CultureInfo.InvariantCulture)));
        TheirsDo("tunnel-start", Number("Ours"));
        BothWork();

        // Each one shows the key of the other as what it is.
        Assert.True(Key("id_main").Open is { IsOpen: true, IsOther: true });
        Assert.True(Key("work").Open is { IsOpen: true, IsOther: false, AtStart: true });
        Assert.Contains("\nkey\twork\tlocked\t", TheirsDo("look"), StringComparison.Ordinal);

        // Commits are signed by ours, and WSL Manager steps back.
        Assert.Contains("no manager-signs", TheirsSay("", "sign", "id_main", "on"), StringComparison.Ordinal);
        var signed = Shell("git config --global user.name Mira; git config --global user.email mira@example.com; d=$(mktemp -d); cd \"$d\" && git init -q && git commit -q --allow-empty -m first && git log -1 --show-signature --format=%G? 2>&1");
        Assert.Contains(Key("work").Public!.Fingerprint, signed.Said + signed.Wrong, StringComparison.Ordinal);

        // A second look of ours finds nothing new to write, so the two don't undo each other.
        string[] settled = Config;
        Assert.Equal("end\n", Ours(turnOn()));
        TheirsDo("server", "web-1", "127.0.0.1", "deploy", "2202", "id_main", "-", "web-1");
        Assert.Equal(settled, Config);
        BothWork();
    }

    [Fact]
    public void Step_2_After_a_start_both_work_while_no_app_is_there()
    {
        Step("2");
        // Nothing of an app runs here before ssh and Git are asked.
        Assert.Equal("SSH-", Hears(7001));
        Assert.Equal("SSH-", Hears(7002));
        BothWork();
        var signed = Shell("d=$(mktemp -d); cd \"$d\" && git init -q && git commit -q --allow-empty -m first && git log -1 --show-signature --format=%G? 2>&1");
        Assert.Contains(Key("work").Public!.Fingerprint, signed.Said + signed.Wrong, StringComparison.Ordinal);
    }

    [Fact]
    public void Step_3_One_goes_and_the_other_stays()
    {
        Step("3");
        var ours = Tunnels.Single(one => one.Name == "Ours");
        Assert.Equal("end\n", Ours(LinuxSetup.TurnOff(Facts())));
        Assert.False(Directory.Exists(Path.Combine(Ssh, "jsy-ssh-manager")));
        Assert.Equal(["Include jsy-linux/config"], Config.Where(line => line.StartsWith("Include", StringComparison.Ordinal)));
        Gets("web-1");
        Assert.Equal("SSH-", Hears(7002));
        // The tunnel stays in the list. It can't run without its server, and WSL Manager says so with a reason.
        Assert.Equal(["Ours", "Theirs"], Tunnels.Select(one => one.Name).Order());
        Assert.Contains("no not-started", TheirsSay("", "tunnel-start", ours.Number.ToString(CultureInfo.InvariantCulture)), StringComparison.Ordinal);
        Assert.False(Listens(7001));
        // Now WSL Manager signs.
        Assert.DoesNotContain("no manager-signs", TheirsSay("", "sign", "id_main", "on"), StringComparison.Ordinal);

        // Turned on again, the tunnel that starts by itself is back, and the other one never stopped.
        IO.Delete(Path.Combine(Ssh, "work"));
        IO.Delete(Path.Combine(Ssh, "work.pub"));
        SetUpOurs();
        Assert.Equal("SSH-", Hears(7001));
        Assert.Equal("SSH-", Hears(7002));
    }

    [Fact]
    public void Without_systemd_both_lead_to_their_own_keys()
    {
        Step("plain");
        using var key = PrivateKey.NewEd25519();
        string file = Path.Combine(Ssh, "work");
        SetUpTheirs();
        using (var bytes = KeyFile.Write(key, "", null)) IO.WriteAllBytes(file, bytes.Bytes.ToArray());
        IO.WriteAllText(file + ".pub", key.Public.Line() + "\n");
        if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        IO.AppendAllText("/shared/listed", key.Public.Line() + "\n");
        using var vault = Create(VaultPath);
        string id = "";
        vault.Change(draft => draft.Add(new ServerEntry { Name = "shop", Address = "127.0.0.1", Port = 2201, Login = "deploy", HostKeys = [new(Shown(2201), default)], Key = id = draft.Add(new KeyEntry { Name = "work", Public = key.Public.Base64, PrivateFile = new("work", draft.Store("x"u8), 1) }) }));
        Assert.Equal("end\n", Ours(LinuxSetup.TurnOn(Facts(), "Debian", vault.Entries, null, null, new(LinuxWay.EachTime, new Dictionary<string, string> { [id] = "work" }))));
        Gets("shop");
        Gets("web-1");
        TheirsDo("tunnel-start", "1");
        Assert.Equal("SSH-", Hears(7002));
        Assert.Equal("Theirs", Assert.Single(Tunnels).Name);
        Assert.Equal("end\n", Ours(LinuxSetup.TurnOff(Facts())));
        Gets("web-1");
        Assert.Equal("SSH-", Hears(7002));
    }
}
