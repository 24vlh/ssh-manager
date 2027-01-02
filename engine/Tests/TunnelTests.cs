using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>Tunnels with the real ssh and a real sshd that only this box can reach. systemd is a stand-in that starts what our service names, and starts it again when it ends.</summary>
public sealed class TunnelTests : Samples
{
    private const string Sshd = "/usr/sbin/sshd";
    private readonly List<Process> servers = [];
    private string Home => File("home");
    private string Tools => File("tools");
    private string Saved => Path.Combine(Home, ".ssh", "jsy-linux", "tunnels");
    private string Ours => Path.Combine(Home, ".ssh", "jsy-ssh-manager");
    private string Service => Path.Combine(Home, ".config", "systemd", "user", "jsy-tunnel@.service");

    public TunnelTests()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "These scripts run in Linux.");
        foreach (string folder in new[] { Home, Tools, Path.Combine(Home, ".ssh"), File("run") }) Directory.CreateDirectory(folder);
        // A tunnel that is wanted has a file "on" with something in it, and a running one has its number in "pid". An empty file means no.
        Tool("systemctl", """
            at="$HOME/../run"
            echo "$*" >> "$HOME/../asked"
            unit=none
            for word in "$@"; do case $word in jsy-tunnel@*) unit=${word#jsy-tunnel@}; unit=${unit%.service} ;; esac; done
            lives() { [ -s "$at/$unit.pid" ] && kill -0 "$(cat "$at/$unit.pid")" 2> /dev/null; }
            end() { : > "$at/$unit.on"; if lives; then kill "$(cat "$at/$unit.pid")" 2> /dev/null; fi; : > "$at/$unit.pid"; }
            begin() {
                [ ! -s "$at/$unit.on" ] || return 0
                echo yes > "$at/$unit.on"
                line=$(sed -n 's/^ExecStart=//p' "$HOME/.config/systemd/user/jsy-tunnel@.service" | sed "s|%h|$HOME|; s|%i|$unit|")
                ( while [ -s "$at/$unit.on" ]; do
                    $line >> "$at/$unit.log" 2>&1 < /dev/null & echo $! > "$at/$unit.pid"
                    wait $!; sleep 1
                done ) > /dev/null 2>&1 < /dev/null &
                # systemd answers when the process is there. An answer before that looks like one that ended.
                until [ -s "$at/$unit.pid" ]; do sleep 0.02; done
            }
            case "$*" in
                *" show jsy-tunnel"*)
                    if lives; then printf 'ActiveState=active\nSubState=running\nExecMainStartTimestamp=Sat 2027-01-02 07:38:00 UTC\n'
                    elif [ -s "$at/$unit.on" ]; then printf 'ActiveState=activating\nSubState=auto-restart\nExecMainStartTimestamp=\n'
                    else printf 'ActiveState=inactive\nSubState=dead\nExecMainStartTimestamp=\n'; fi ;;
                *is-enabled*) [ -s "$at/$unit.on" ]; exit ;;
                *list-units*) for unit in 1 2 3; do if [ -s "$at/$unit.on" ]; then echo "jsy-tunnel@$unit.service loaded active running"; fi; done ;;
                *"disable --now jsy-tunnel"* | *" stop jsy-tunnel"*) end ;;
                *"enable --now jsy-tunnel"* | *" start jsy-tunnel"*) begin ;;
            esac
            """);
        Tool("journalctl", "for word in \"$@\"; do case $word in jsy-tunnel@*) unit=${word#jsy-tunnel@}; tail -n 6 \"$HOME/../run/${unit%.service}.log\" ;; esac; done");
        Tool("ssh", "exec /usr/bin/ssh -F \"$HOME/.ssh/config\" \"$@\"");
    }

    protected override void End()
    {
        if (Directory.Exists(File("run")))
        {
            foreach (string path in Directory.GetFiles(File("run"), "*.on")) IO.WriteAllText(path, "");
            foreach (string path in Directory.GetFiles(File("run"), "*.pid"))
            {
                if (!int.TryParse(IO.ReadAllText(path), NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out int id)) continue;
                try { using var one = Process.GetProcessById(id); one.Kill(); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException) { }
            }
        }
        foreach (var server in servers)
        {
            if (!server.HasExited) { server.Kill(true); server.WaitForExit(); }
            server.Dispose();
        }
    }

    private void Tool(string name, string does)
    {
        IO.WriteAllText(Path.Combine(Tools, name), "#!/bin/sh\n" + does + "\n");
        if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(Path.Combine(Tools, name), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private string Run(string script)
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
        return said;
    }

    private static int Free()
    {
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        return ((IPEndPoint)free.LocalEndpoint).Port;
    }

    private void Serve(int port)
    {
        servers.Add(Process.Start(new ProcessStartInfo(Sshd, ["-D", "-f", File("sshd")]) { RedirectStandardInput = true })!);
        for (int i = 0; i < 100; i++)
        {
            try { using var client = new TcpClient("127.0.0.1", port); return; }
            catch (SocketException) { Thread.Sleep(50); }
        }
        throw new InvalidOperationException("sshd doesn't answer.");
    }

    /// <summary>A server that lets the key in, and the configuration with which ssh finds it under the name "web-1".</summary>
    private int Server()
    {
        if (!IO.Exists(Sshd)) Assert.Skip("There is no sshd here.");
        using PrivateKey host = PrivateKey.NewEd25519(), key = PrivateKey.NewEd25519();
        void Lay(PrivateKey one, string path)
        {
            using (var file = KeyFile.Write(one, "", null)) IO.WriteAllBytes(path, file.Bytes.ToArray());
            if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        int port = Free();
        Lay(host, File("host"));
        Lay(key, File("key"));
        IO.WriteAllText(File("listed"), key.Public.Line() + "\n");
        IO.WriteAllText(File("sshd"), $"ListenAddress 127.0.0.1\nPort {port}\nPidFile none\nUsePAM no\nStrictModes no\nPasswordAuthentication no\nKbdInteractiveAuthentication no\nAuthorizedKeysFile \"{File("listed")}\"\nHostKey {File("host")}\n");
        IO.WriteAllText(File("known"), $"[127.0.0.1]:{port} {host.Public.Line()}\n");
        IO.WriteAllText(Path.Combine(Home, ".ssh", "config"), $"Host web-1\n    HostName 127.0.0.1\n    Port {port}\n    IdentityFile \"{File("key")}\"\n    IdentitiesOnly yes\n    IdentityAgent none\n    UserKnownHostsFile \"{File("known")}\"\n");
        Serve(port);
        return port;
    }

    private IReadOnlyList<LinuxTunnel> All => LinuxTunnels.Read(Run(LinuxTunnels.Look()));
    private int Save(LinuxTunnel tunnel) => LinuxTunnels.ReadNumber(Run(LinuxTunnels.Save(tunnel)));
    private string? Start(int number) => LinuxTunnels.WhyNot(Run(LinuxTunnels.Start(number)));
    private void Stop(int number) => LinuxTunnels.Confirm(Run(LinuxTunnels.Stop(number)));

    /// <summary>What comes out at the end of a tunnel: the first words of the ssh server behind it.</summary>
    /// <param name="wanted">What a browser says to a SOCKS proxy to get there.</param>
    private static string Hears(int port, byte[]? wanted = null)
    {
        using var client = new TcpClient("127.0.0.1", port) { ReceiveTimeout = 5000 };
        var stream = client.GetStream();
        if (wanted is not null)
        {
            stream.Write([5, 1, 0]);
            stream.ReadExactly(new byte[2]);
            stream.Write(wanted);
            stream.ReadExactly(new byte[10]);
        }
        byte[] heard = new byte[8];
        stream.ReadExactly(heard);
        return Encoding.ASCII.GetString(heard);
    }

    [Fact]
    public void Each_kind_of_tunnel_carries_something_and_ends_when_it_is_stopped()
    {
        int server = Server(), here = Free(), there = Free(), proxy = Free();
        Assert.Empty(All);
        Assert.Equal(1, Save(new(0, "Shop 'database' $HOME ăß", TunnelKind.ToThere, "web-1", here, $"localhost:{server}", true)));
        Assert.Equal(2, Save(new(0, "My site", TunnelKind.FromHere, "web-1", there, $"localhost:{server}", false)));
        Assert.Equal(3, Save(new(0, "Browse", TunnelKind.Browse, "web-1", proxy, "", false)));
        Assert.All(All, one => Assert.Equal(TunnelState.Stopped, one.State));
        foreach (int number in new[] { 1, 2, 3 }) Assert.Null(Start(number));
        var all = All;
        Assert.Equal(new LinuxTunnel(1, "Shop 'database' $HOME ăß", TunnelKind.ToThere, "web-1", here, $"localhost:{server}", true) { State = TunnelState.Runs, Since = new DateTimeOffset(2027, 1, 2, 7, 38, 0, TimeSpan.Zero) }, all[0]);
        Assert.Equal(("", TunnelKind.Browse, TunnelState.Runs), (all[2].Goal, all[2].Kind, all[2].State));
        Assert.Equal("SSH-2.0-", Hears(here));
        Assert.Equal("SSH-2.0-", Hears(there));
        Assert.Equal("SSH-2.0-", Hears(proxy, [5, 1, 0, 1, 127, 0, 0, 1, (byte)(server >> 8), (byte)server]));
        // Once more changes nothing.
        Assert.Null(Start(1));
        // While one runs, the program that holds this Linux goes on. It ends by itself after the last one.
        using var holds = Process.Start(new ProcessStartInfo("/bin/sh", [Path.Combine(Ours, "stay")]) { Environment = { ["HOME"] = Home, ["PATH"] = Tools + ":/usr/bin:/bin", ["JSY_PAUSE"] = "0.2" } })!;
        Assert.False(holds.WaitForExit(1500));
        foreach (int number in new[] { 1, 2, 3 }) Stop(number);
        Assert.True(holds.WaitForExit(5000));
        Assert.All(All, one => Assert.Equal(TunnelState.Stopped, one.State));
        Assert.Throws<SocketException>(() => Hears(here));
        LinuxTunnels.Confirm(Run(LinuxTunnels.Remove(2)));
        Assert.Equal([1, 3], All.Select(one => one.Number));
        foreach (int number in new[] { 1, 3 }) LinuxTunnels.Confirm(Run(LinuxTunnels.Remove(number)));
        // The folder belongs to WSL Manager. Empty it would only be in the way.
        Assert.False(Directory.Exists(Path.GetDirectoryName(Saved)));
    }

    [Fact]
    public void A_tunnel_that_cannot_start_says_why_and_does_not_go_on_trying()
    {
        Server();
        int taken = Free(), both = Free();
        using TcpListener other = new(IPAddress.Loopback, taken), old = new(IPAddress.Loopback, both), six = new(IPAddress.IPv6Loopback, both);
        other.Start();
        old.Start();
        if (Socket.OSSupportsIPv6) six.Start();
        int first = Save(new(0, "first", TunnelKind.ToThere, "web-1", taken, "localhost:5432", false));
        Assert.Equal(Reason.PortTaken, Fails(() => Start(first)));
        // The port on the server is taken there, by address 4 and 6. Only ssh can know that.
        int second = Save(new(0, "second", TunnelKind.FromHere, "web-1", both, "localhost:3000", false));
        Assert.Contains("remote port forwarding failed", Start(second), StringComparison.Ordinal);
        Assert.All(All, one => Assert.Equal(TunnelState.Stopped, one.State));
        // One port here begins only one tunnel. On a server the same number is another port.
        Assert.Equal(Reason.PortTaken, Fails(() => Save(new(0, "third", TunnelKind.Browse, "web-1", taken, "", false))));
        int third = Save(new(0, "third", TunnelKind.FromHere, "web-1", taken, "localhost:3000", false));
        Assert.Equal(third, Save(new(third, "third again", TunnelKind.FromHere, "web-1", taken, "localhost:3001", false)));
        Assert.Equal("third again", All.Single(one => one.Number == third).Name);
        Assert.Equal(Reason.Missing, Fails(() => Start(99)));
        foreach (string goal in new[] { "", "5432", "db.internal", "db.internal:0", "a b:5432", "x;y:1", "-oProxy:1" })
            Assert.Equal(Reason.NameNotAllowed, Fails(() => LinuxTunnels.Save(new(0, "x", TunnelKind.ToThere, "web-1", 5000, goal, false))));
        Assert.Equal(Reason.NameNotAllowed, Fails(() => LinuxTunnels.Save(new(0, "a\tb", TunnelKind.Browse, "web-1", 5000, "", false))));
    }

    [Fact]
    public void A_broken_connection_comes_back_and_its_reason_is_there_meanwhile()
    {
        int port = Server(), here = Free();
        int number = Save(new(0, "database", TunnelKind.ToThere, "web-1", here, $"localhost:{port}", true));
        Assert.Null(Start(number));
        servers[0].Kill(true);
        servers[0].WaitForExit();
        string said = "";
        for (int i = 0; i < 60 && !said.Contains("refused", StringComparison.OrdinalIgnoreCase); i++) { Thread.Sleep(100); said = All[0].Said; }
        Assert.Contains("refused", said, StringComparison.OrdinalIgnoreCase);
        Serve(port);
        for (int i = 0; i < 100 && All[0].State != TunnelState.Runs; i++) Thread.Sleep(100);
        Assert.Equal("SSH-2.0-", Hears(here));
    }

    /// <summary>Both apps show one list. What the other one made stays as it is, and its service runs the tunnels.</summary>
    [Fact]
    public void The_list_and_the_service_of_WSL_Manager_are_used_and_never_replaced()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Saved)!);
        Directory.CreateDirectory(Path.GetDirectoryName(Service)!);
        IO.WriteAllText(Saved, "4\tTheirs\tlocal\tweb-1\t5001\tdb:5432\ton\n");
        IO.WriteAllText(Service, "[Service]\nExecStart=%h/.ssh/jsy-linux/run tunnel %i\n");
        Assert.Equal(new LinuxTunnel(4, "Theirs", TunnelKind.ToThere, "web-1", 5001, "db:5432", true), All.Single());
        Assert.Equal(5, Save(new(0, "Mine", TunnelKind.Browse, "web-1", 5002, "", false)));
        Assert.Equal(["4\tTheirs\tlocal\tweb-1\t5001\tdb:5432\ton", "5\tMine\tsocks\tweb-1\t5002\t-\toff"], IO.ReadAllLines(Saved));
        Assert.StartsWith("[Service]", IO.ReadAllText(Service), StringComparison.Ordinal);
        Assert.False(IO.Exists(Path.Combine(Ours, "tunnel")));
        // Without it ours is there, and it goes again when SSH Manager is taken out of this Linux. The list stays.
        IO.Move(Service, File("theirs"));
        Save(new(5, "Mine", TunnelKind.Browse, "web-1", 5003, "", true));
        Assert.StartsWith("# Written by SSH Manager.", IO.ReadAllText(Service), StringComparison.Ordinal);
        Run(LinuxSetup.TurnOff(LinuxSetup.Read(Run(LinuxSetup.Look("", 0)))));
        Assert.False(IO.Exists(Service) || Directory.Exists(Ours));
        Assert.Equal(2, IO.ReadAllLines(Saved).Length);
        Assert.Contains("disable --now jsy-tunnel@5.service", IO.ReadAllText(File("asked")), StringComparison.Ordinal);
    }
}
