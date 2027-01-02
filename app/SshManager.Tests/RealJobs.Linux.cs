using System.Diagnostics;
using System.IO;

namespace SshManager.Window.Tests;

/// <summary>Keys that stay open in a real Linux for a time or from every start, and tunnels that go on without the app.</summary>
internal sealed partial class RealJobs
{
    private void Opens()
    {
        HasLinux("Ubuntu");
        string at = AddressForLinux, login = Accounts.Name, goes = $"ssh -o BatchMode=yes -o ConnectTimeout=10 {at} echo HERE";
        As("Ubuntu", "mira", "rm -rf ~/.ssh ~/.gitconfig ~/.config/systemd");
        NewVault("Home");
        File.AppendAllText(Listed, PublicOf("Home") + "\n");
        Connect($"{login}@{at}:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal of Windows is open");
        app.Press("On this PC");
        app.Choose("Where to look", "Ubuntu");
        app.Reads("No key file lies here");
        PutHome();
        app.Reads("id_ed25519 lies in Ubuntu");
        Way("Ubuntu", "mira", "ssh asks each time");
        app.Reads("Key files there. ssh asks for the passphrase each time");
        app.Escape();
        // WSL stops a Linux in which nobody does anything, and every open key goes with it. That would look like the end of a time.
        using var holds = InLinux("Ubuntu", "sleep 3000");
        bool Goes() => As("Ubuntu", "mira", goes).Code == 0;
        Must(!Goes(), "a closed key lets nobody in");

        // Open until this Linux stops, seen, and closed with all others.
        app.Press("On this PC");
        app.Press("Open…");
        app.Type("Passphrase", "not the passphrase");
        app.Press("Open it");
        Thread.Sleep(3000);
        Must(!Goes(), "a wrong passphrase opens nothing");
        app.Type("Passphrase", "green kettle");
        app.Press("Open it");
        app.Reads("id_ed25519 is open");
        app.Reads("Until this Linux stops");
        app.Picture("open");
        Must(Goes(), "ssh uses the open key without a question");
        app.Press("More for this place");
        app.Press("Close every key of this login");
        app.Reads("are closed");
        Must(!Goes(), "after Close every key ssh gets none");

        // From every start, without the app.
        app.Press("Open…");
        app.Type("Passphrase", "green kettle");
        app.Pick("Always, from every start");
        app.Press("Open it");
        app.Reads("Keep the passphrase of id_ed25519 in Ubuntu?");
        app.Picture("keep");
        app.Press("Keep it there");
        app.Reads("It opens by itself whenever Ubuntu starts.");
        RealProgram.Kill();
        Runs("wsl.exe", Work, "--terminate", "Ubuntu");
        var since = Stopwatch.StartNew();
        RealProgram.Until(Goes, "After a start of Ubuntu the key isn't open.", TimeSpan.FromSeconds(60));
        Say($"open {since.ElapsedMilliseconds} ms after the start of Ubuntu, without the app");
        Must(RealProgram.Running.Length == 0, "nobody started the app for it");

        // Fifteen minutes, and the passphrase no longer stays there.
        using var again = InLinux("Ubuntu", "sleep 3000");
        app.Start();
        UnlockAndLook();
        app.Press("On this PC");
        app.Choose("Where to look", "Ubuntu");
        app.Reads("At every start, by itself");
        app.Picture("always");
        app.Press("More for id_ed25519");
        app.Press("Change how long it stays open…");
        app.Pick("15 minutes");
        app.Press("Save");
        since.Restart();
        app.Reads("Until ");
        app.Picture("fifteen");
        Must(Goes(), "the key is open for its time");
        Thread.Sleep(TimeSpan.FromMinutes(14) - since.Elapsed);
        Must(Goes(), "after 14 minutes it is still open");
        Thread.Sleep(TimeSpan.FromMinutes(15.5) - since.Elapsed);
        Must(!again.HasExited && !Goes(), "after 15 minutes it is closed, and Ubuntu ran all the time");
        app.Press("More for this place");
        app.Press("Look again");
        app.Reads("ssh asks for its passphrase");
        app.Picture("closed");
        Runs("wsl.exe", Work, "--terminate", "Ubuntu");
        Thread.Sleep(2000);
        In("Ubuntu", "sleep 8");
        Must(!Goes(), "after another start it stays closed, because its passphrase no longer lies there");
    }

    private void TunnelInLinux()
    {
        HasLinux("Ubuntu");
        string at = AddressForLinux, login = Accounts.Name, curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
        As("Ubuntu", "mira", "rm -rf ~/.ssh ~/.gitconfig ~/.config/systemd");
        NewVault("Home");
        File.AppendAllText(Listed, PublicOf("Home") + "\n");
        app.Press("Servers and Git");
        app.Press("Use them here…");
        app.Tick("Ubuntu", true);
        app.Press("Use them here");
        app.Reads("Your keys work in");
        Connect($"{login}@{at}:{KeysOnly}");
        app.Reads("Is this your server?");
        app.Press("This is my server");
        HasTerminal("the terminal of Windows is open");
        // Another server of ssh says its name to everybody who connects, so it stands for the database behind this one.
        bool Reaches() => In("Ubuntu", "exec 3<>/dev/tcp/127.0.0.1/5433 && timeout 5 head -c 7 <&3").Said == "SSH-2.0";

        app.Press("Add");
        app.Press("A tunnel…");
        app.Type("To", $"127.0.0.1:{Usual}");
        app.Type("Name", "Database");
        app.Tick("Start it with Ubuntu", true);
        app.Picture("new");
        app.Press("Save and start");
        app.Reads("Database runs");
        app.Picture("runs");
        Must(Reaches(), "a program in Ubuntu reaches what is behind the server");
        string seen = "";
        using (var line = new System.Net.Sockets.TcpClient())
        {
            line.Connect("localhost", 5433);
            byte[] first = new byte[7];
            line.GetStream().ReadExactly(first);
            seen = System.Text.Encoding.ASCII.GetString(first);
        }
        Must(seen == "SSH-2.0", "a program in Windows reaches it at the same address");

        // What is mine, shown on the server. The server is this PC.
        using var site = InLinux("Ubuntu", "mkdir -p ~/site && cd ~/site && echo FROM-UBUNTU > index.html && exec python3 -m http.server 3000 --bind 127.0.0.1");
        app.Press("Add");
        app.Press("A tunnel…");
        app.Pick("Show something of mine on the server");
        app.Type("What of mine", "localhost:3000");
        app.Type("Port on the server", "8085");
        app.Type("Name", "My site");
        app.Press("Save and start");
        app.Reads("My site runs");
        Must(Runs(curl, Work, "-s", "-m", "10", "http://127.0.0.1:8085/").Said == "FROM-UBUNTU", "the server shows the site of Ubuntu");

        // The browser through the server.
        app.Press("Add");
        app.Press("A tunnel…");
        app.Pick("Browse through the server");
        app.Type("Name", "Browser");
        app.Press("Save and start");
        app.Reads("Browser runs");
        Must(Runs(curl, Work, "-s", "-m", "10", "--socks5-hostname", "127.0.0.1:1080", "http://127.0.0.1:8085/").Said == "FROM-UBUNTU", "a browser goes through the server");
        app.Picture("three");

        // Without the app, and for longer than WSL waits before it stops a Linux without work.
        RealProgram.Kill();
        site.Kill(true);
        Thread.Sleep(90000);
        Must(Reaches(), "the tunnel goes on without the app, and Ubuntu with it");

        // Another start of Ubuntu. Its key comes from the open vault.
        app.Start();
        Unlock();
        Runs("wsl.exe", Work, "--terminate", "Ubuntu");
        Thread.Sleep(3000);
        RealProgram.Until(Reaches, "After a start of Ubuntu the tunnel doesn't come back.", TimeSpan.FromSeconds(90));
        Say("the tunnel is back after a start of Ubuntu");
        app.Press("Servers and Git");
        app.Press("More for Database");
        app.Press("Details");
        app.Press("Stop");
        app.Reads("Database is stopped");
        app.Picture("stopped");
        Must(!Reaches(), "stopped, nothing goes through it");
        foreach (string name in new[] { "Database", "My site", "Browser" })
        {
            app.Escape();
            app.Press("More for " + name);
            app.Press("Remove");
            app.Reads($"{name} is removed");
        }
        Must(In("Ubuntu", "ls ~/.config/systemd/user 2>/dev/null | grep -ci tunnel").Said == "0", "no tunnel is left in Ubuntu");
    }
}
