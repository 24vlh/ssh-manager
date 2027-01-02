namespace SshManager.Window.Tests;

/// <summary>Tunnels from the window's side. ssh and systemd are stand-ins, because the engine's own tests have the real ssh.</summary>
public sealed class TunnelJobTests : DeskTest
{
    private string Saved => Path.Combine(LinuxHome, ".ssh", "jsy-linux", "tunnels");

    private void Tool(string name, string does)
    {
        string path = Path.Combine(Folder, "linux", "bin", name);
        File.WriteAllText(path, "#!/bin/sh\n" + does + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>An open vault whose keys work in an Ubuntu that lets itself be asked about tunnels.</summary>
    private async Task<RealDesk> Connected()
    {
        HaveLinux("Ubuntu");
        Tool("systemctl", """
            at="$HOME/../on"
            case "$*" in
                *" show jsy-tunnel"*) if [ -s "$at" ]; then printf 'ActiveState=active\nSubState=%s\nExecMainStartTimestamp=\n' "$(cat "$at")"; fi ;;
                *" start jsy-tunnel"*) echo running > "$at" ;;
                *" stop jsy-tunnel"* | *"disable --now jsy-tunnel"*) : > "$at" ;;
            esac
            """);
        Tool("journalctl", "echo 'ssh: connect to host web-1 port 22: Connection refused'");
        Tool("ssh", "case \"$*\" in -V) echo 'OpenSSH_9.6p1' >&2 ;; *) cat \"$HOME/../says\" >&2 ;; esac");
        Says("Authenticated to web-1 ([203.0.113.20]:22) using \"publickey\".");
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        await desk.Change(desk.Now.Pc with { Linux = [new LinuxNow("Ubuntu", true)] });
        await desk.Settled;
        return desk;
    }

    private void Says(string words) => File.WriteAllText(Path.Combine(Folder, "linux", "says"), words + "\n");

    // This kind begins on the server, so nothing here has to listen.
    private static Tunnel Mine => new("", "My site", TunnelKind.FromHere, "web-1", 8080, "localhost:3000", "Ubuntu", true, null);

    [Fact]
    public async Task A_tunnel_is_saved_runs_holds_its_Linux_and_goes_again()
    {
        var desk = await Connected();
        var saved = await desk.Save(Mine);
        Assert.Equal(Mine with { Id = saved.Id }, saved);
        Assert.Equal(saved, Assert.Single(desk.Now.Tunnels));
        Assert.Empty(Pc.Held);
        await desk.Start(saved);
        Assert.NotNull(desk.Now.Tunnels[0].Since);
        Assert.Contains(("Ubuntu", ".ssh/jsy-ssh-manager/stay"), Pc.Held);
        Assert.True(File.Exists(Path.Combine(LinuxHome, ".ssh", "jsy-ssh-manager", "stay")));
        await desk.StartWithLinux(saved, false);
        Assert.True(desk.Now.Tunnels[0] is { StartsWithLinux: false, IsOn: true });

        // The connection breaks. The row says why, in words.
        await File.WriteAllTextAsync(Path.Combine(Folder, "linux", "on"), "auto-restart");
        Tool("systemctl", "printf 'ActiveState=activating\\nSubState=auto-restart\\nExecMainStartTimestamp=\\n'");
        await desk.LookAtTunnels();
        Assert.Contains("web-1 doesn't answer", desk.Now.Tunnels[0].Trouble, StringComparison.Ordinal);
        Assert.True(desk.Now.Tunnels[0].IsOn);

        // A Linux that stands still is not started to ask it, and its tunnel is off.
        Pc.Running = [];
        int ran = Pc.Ran.Count;
        await desk.LookAtTunnels();
        Assert.Equal(ran, Pc.Ran.Count);
        Assert.False(desk.Now.Tunnels[0].IsOn);

        // The next start of the app knows the list, and a locked vault shows none of it.
        await desk.DisposeAsync();
        desk = Start();
        Assert.Empty(desk.Now.Tunnels);
        Assert.True(await desk.Open(Typed()));
        Assert.Equal("My site", Assert.Single(desk.Now.Tunnels).Name);
        await desk.Remove(desk.Now.Tunnels[0]);
        Assert.Empty(desk.Now.Tunnels);
        Assert.False(File.Exists(Saved));
    }

    [Theory]
    [InlineData("mira@web-1: Permission denied (publickey).", "takes none of the keys")]
    [InlineData("debug1: Server accepts key: /root/.ssh/work ED25519 SHA256:x\nmira@web-1: Permission denied (publickey).", "is closed in Ubuntu. Open it there first")]
    [InlineData("No ED25519 host key is known for web-1 and you have requested strict checking.\nHost key verification failed.", "Nobody has compared the key of web-1")]
    public async Task A_login_that_does_not_work_is_named_before_anything_starts(string says, string told)
    {
        var desk = await Connected();
        var saved = await desk.Save(Mine);
        Says(says);
        Assert.Contains(told, await Refused(() => desk.Start(saved)), StringComparison.Ordinal);
        Assert.False(desk.Now.Tunnels[0].IsOn);
        Assert.Empty(Pc.Held);
    }

    [Fact]
    public async Task What_WSL_Manager_saved_is_there_and_what_it_took_out_is_gone()
    {
        var desk = await Connected();
        Directory.CreateDirectory(Path.GetDirectoryName(Saved)!);
        await File.WriteAllTextAsync(Saved, "4\tShop database\tlocal\tweb-1\t5433\tdb.internal:5432\toff\n");
        await desk.LookAtTunnels();
        var theirs = Assert.Single(desk.Now.Tunnels);
        Assert.Equal(("Shop database", TunnelKind.ToThere, "localhost:5433", "db.internal:5432"), (theirs.Name, theirs.Kind, theirs.Address, theirs.Goal));
        Assert.Equal("Port 5433 is already in use. Choose another one.", await Refused(() => desk.Save(Mine with { Kind = TunnelKind.Browse, Goal = "", Port = 5433 })));
        await File.WriteAllTextAsync(Saved, "");
        Assert.Contains("isn't there any more", await Refused(() => desk.Start(theirs)), StringComparison.Ordinal);
        Assert.Empty(desk.Now.Tunnels);
        Assert.Contains("don't work in Debian yet", await Refused(() => desk.Save(Mine with { Linux = "Debian" })), StringComparison.Ordinal);
    }
}
