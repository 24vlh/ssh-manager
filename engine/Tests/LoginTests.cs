using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Renci.SshNet;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>Getting onto a server, with a real sshd that only this PC can reach. Its keys, its list of keys and the folder where it lets people in are throwaway ones.</summary>
public sealed class LoginTests : Samples
{
    private const string Sshd = "/usr/sbin/sshd";
    private static readonly string Me = Environment.UserName;
    private readonly List<Process> servers = [];
    private string log = "";

    protected override void End()
    {
        foreach (var server in servers)
        {
            if (!server.HasExited) { server.Kill(true); server.WaitForExit(); }
            server.Dispose();
        }
    }

    private string Home => Directory.CreateDirectory(File("home of the server")).FullName;
    private string Listed => Path.Combine(Home, ".ssh", "authorized_keys");

    private void List(params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Listed)!);
        IO.WriteAllText(Listed, string.Join('\n', lines));
    }

    /// <summary>Start it and wait until it answers.</summary>
    private int Start(PrivateKey[] hosts, string more = "")
    {
        if (!IO.Exists(Sshd)) Assert.Skip("There is no sshd here.");
        using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); Port = ((IPEndPoint)free.LocalEndpoint).Port; }
        string config = more + $"\nListenAddress 127.0.0.1\nPort {Port}\nPidFile none\nUsePAM no\nStrictModes no\nPasswordAuthentication no\nKbdInteractiveAuthentication no\nAuthorizedKeysFile \"{Listed}\"\nMaxAuthTries 6\nLogLevel VERBOSE\nSubsystem sftp internal-sftp\nForceCommand internal-sftp -d \"{Home}\"\n";
        for (int i = 0; i < hosts.Length; i++)
        {
            using var file = KeyFile.Write(hosts[i], "", null);
            string path = File($"host{servers.Count}-{i}");
            IO.WriteAllBytes(path, file.Bytes.ToArray());
            if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            config += $"HostKey {path}\n";
        }
        string settings = File("sshd" + servers.Count);
        IO.WriteAllText(settings, config);
        var server = Process.Start(new ProcessStartInfo(Sshd, ["-D", "-e", "-f", settings]) { RedirectStandardError = true, RedirectStandardInput = true })!;
        servers.Add(server);
        server.ErrorDataReceived += (_, line) => { lock (this) log += line.Data + "\n"; };
        server.BeginErrorReadLine();
        for (int i = 0; i < 100; i++)
        {
            try { using var client = new TcpClient("127.0.0.1", Port); return Port; }
            catch (SocketException) { Thread.Sleep(50); }
        }
        throw new InvalidOperationException(log);
    }

    private int Port { get; set; }
    private ServerLogin Login => new("127.0.0.1", Port, Me) { Patience = TimeSpan.FromSeconds(8) };

    private static Entry[] Entries(Vault vault, params (string Name, PrivateKey Key)[] keys)
    {
        vault.Change(draft => { foreach (var (name, key) in keys) draft.Add(new KeyEntry { Name = name, Public = key.Public.Base64, PrivateFile = new("id", draft.Store("x"u8), 1) }); });
        return [.. keys.Select(key => vault.Entries.First(entry => entry.Current.Key!.Name == key.Name))];
    }

    [Theory]
    [InlineData("echo 'Hi there, mira! You are in.'")]
    [InlineData("echo 'Hi mira! You are in.' >&2; exit 1")]
    public async Task A_Git_site_says_who_the_person_is(string greets)
    {
        using PrivateKey host = PrivateKey.NewEd25519(), right = PrivateKey.NewEd25519(), wrong = PrivateKey.NewEd25519();
        Start([host], "ForceCommand " + greets);
        List(right.Public.Line("right"));
        using var vault = Create(VaultPath);
        var keys = Entries(vault, ("right", right), ("wrong", wrong));
        Assert.Equal("mira", await Login.Greet(host.Public, keys[0], _ => Copy(right)));
        Assert.Null(await Login.Greet(host.Public, keys[1], _ => Copy(wrong)));
        Assert.Equal(Reason.KeyNeedsPassphrase, (await Assert.ThrowsAsync<Problem>(() => Login.Greet(host.Public, keys[0], _ => throw new Problem(Reason.KeyNeedsPassphrase)))).Reason);
        Assert.Equal(Reason.OtherServerKey, (await Assert.ThrowsAsync<Problem>(() => Login.Greet(wrong.Public, keys[0], _ => Copy(right)))).Reason);
    }

    [Fact]
    public async Task The_key_that_a_server_takes_is_found_and_only_that_one_is_opened()
    {
        using PrivateKey host = PrivateKey.NewEd25519(), first = PrivateKey.NewEd25519(), right = Made.Rsa(3072), third = PrivateKey.NewEcdsa();
        List("# a comment", right.Public.Line("me"));
        Start([host]);
        using var vault = Create(VaultPath);
        var entries = Entries(vault, ("first", first), ("right", right), ("third", third));
        var seen = await Login.Look(TestContext.Current.CancellationToken);
        Assert.Equal(host.Public, seen.Key);
        Assert.StartsWith("SSH-2.0-OpenSSH", seen.Software);
        Assert.False(seen.IsWindows);
        var opened = new List<string>();
        var answer = await Login.Try(seen.Key, entries, entry => { opened.Add(entry.Current.Key!.Name); return Copy(right); }, TestContext.Current.CancellationToken);
        Assert.Equal((LoginFound.Works, "right"), (answer.Found, answer.Key!.Current.Key!.Name));
        Assert.Equal(["right"], opened);
        // A key that is alone is asked about as well.
        foreach (string name in new[] { "first", "right" })
        {
            opened.Clear();
            answer = await Login.Try(seen.Key, [entries.First(entry => entry.Current.Key!.Name == name)], entry => { opened.Add(entry.Current.Key!.Name); return Copy(right); }, TestContext.Current.CancellationToken);
            Assert.Equal((name == "right" ? LoginFound.Works : LoginFound.NoKeyFits, name == "right" ? 1 : 0), (answer.Found, opened.Count));
        }
        // It would take the key, but the passphrase is missing. The person is asked for that one and no other.
        answer = await Login.Try(seen.Key, entries, _ => throw new Problem(Reason.KeyNeedsPassphrase), TestContext.Current.CancellationToken);
        Assert.Equal((LoginFound.NeedsPassphrase, "right"), (answer.Found, answer.Key!.Current.Key!.Name));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    public async Task Keys_that_nobody_takes_are_never_opened(int count)
    {
        using var host = PrivateKey.NewEcdsa();
        var keys = Enumerable.Range(0, count).Select(i => ("k" + i, PrivateKey.NewEd25519())).ToArray();
        Start([host]);
        using var vault = Create(VaultPath);
        var answer = await Login.Try(host.Public, Entries(vault, keys), _ => throw new InvalidOperationException("opened"), TestContext.Current.CancellationToken);
        Assert.Equal((LoginFound.NoKeyFits, null, false), (answer.Found, answer.Key, answer.TakesPassword));
        foreach (var (_, key) in keys) key.Dispose();
    }

    [Fact]
    public async Task Another_server_key_ends_it_before_anything_is_shown()
    {
        using PrivateKey host = PrivateKey.NewEd25519(), other = PrivateKey.NewEd25519(), key = PrivateKey.NewEd25519();
        List(key.Public.Line());
        Start([host]);
        using var vault = Create(VaultPath);
        var entries = Entries(vault, ("k", key));
        using var password = Password("secret of the person");
        bool asked = false;
        async Task Refused(Func<Task> work) => Assert.Equal(Reason.OtherServerKey, (await Assert.ThrowsAsync<Problem>(work)).Reason);
        await Refused(() => Login.Try(other.Public, entries, _ => { asked = true; return Copy(key); }));
        await Refused(() => Login.PutKey(other.Public, password, key.Public, ""));
        Assert.False(asked);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        // The server saw no attempt at all, not even a public key or the login name.
        lock (this) Assert.DoesNotContain(Me, log.Replace(Folder, "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    /// <summary>With the usual settings four failed logins in a row are too many. One is enough here.</summary>
    [Fact]
    public async Task A_server_that_turns_this_PC_away_is_told_apart_from_a_silent_one()
    {
        var stop = TestContext.Current.CancellationToken;
        if (!Punishes()) Assert.Skip("sshd does this since 9.8.");
        using PrivateKey host = PrivateKey.NewEd25519(), key = PrivateKey.NewEd25519();
        Start([host], "PerSourcePenalties authfail:30s min:1s");
        using var vault = Create(VaultPath);
        var entries = Entries(vault, ("k", key));
        Assert.Equal(LoginFound.NoKeyFits, (await Login.Try(host.Public, entries, _ => throw new InvalidOperationException(), stop)).Found);
        await Task.Delay(300, stop);
        Assert.Equal(Reason.ClosedAtOnce, (await Assert.ThrowsAsync<Problem>(() => Login.Look(stop))).Reason);
    }

    /// <summary>What sshd of several years sends to an address after failed logins, or while too many others wait at its door. It then closes, politely or not. The last one never says a word.</summary>
    [Theory]
    [InlineData("", false, Reason.ClosedAtOnce)]
    [InlineData("", true, Reason.ClosedAtOnce)]
    [InlineData("Exceeded MaxStartups\r\n", false, Reason.ClosedAtOnce)]
    [InlineData("Not allowed at this time\r\n", false, Reason.ClosedAtOnce)]
    [InlineData("Not allowed at this time\r\n", true, Reason.ClosedAtOnce)]
    [InlineData(null, false, Reason.NoAnswer)]
    public async Task Every_way_of_turning_a_PC_away_is_told_apart_from_silence(string? says, bool cuts, Reason expected)
    {
        var stop = TestContext.Current.CancellationToken;
        using var door = new TcpListener(IPAddress.Loopback, 0);
        door.Start();
        Port = ((IPEndPoint)door.LocalEndpoint).Port;
        var turnsAway = Task.Run(async () =>
        {
            using var visitor = await door.AcceptTcpClientAsync(stop);
            if (says is null) { await Task.Delay(TimeSpan.FromSeconds(4), stop); return; }
            await visitor.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(says), stop);
            await Task.Delay(100, stop);
            if (cuts) visitor.LingerState = new(true, 0);
        }, stop);
        var login = new ServerLogin("127.0.0.1", Port, Me) { Patience = TimeSpan.FromSeconds(says is null ? 1 : 8) };
        var problem = await Assert.ThrowsAsync<Problem>(() => login.Look(stop));
        Assert.True(expected == problem.Reason, $"{problem.Reason}\n{problem.InnerException}");
        await turnsAway;
    }

    private static bool Punishes()
    {
        using var run = Process.Start(new ProcessStartInfo("ssh", ["-V"]) { RedirectStandardError = true })!;
        return System.Text.RegularExpressions.Regex.Match(run.StandardError.ReadToEnd(), @"OpenSSH_(\d+\.\d+)") is { Success: true } found && Version.Parse(found.Groups[1].Value) >= new Version(9, 8);
    }

    /// <summary>The first server lets nobody through but to the second one. Without the way through it this would work as well, so the last part closes the way.</summary>
    [Fact]
    public async Task A_server_behind_another_one_is_reached_and_checked_like_every_other_one()
    {
        var stop = TestContext.Current.CancellationToken;
        using PrivateKey host = PrivateKey.NewEd25519(), front = PrivateKey.NewEcdsa(), other = PrivateKey.NewEd25519(), key = PrivateKey.NewEd25519(), gate = PrivateKey.NewEd25519(), added = PrivateKey.NewEd25519();
        List(key.Public.Line(), gate.Public.Line());
        int behind = Start([host]), first = Start([front], $"PermitOpen 127.0.0.1:{behind}"), closed = Start([front], "AllowTcpForwarding no");
        using var vault = Create(VaultPath);
        var entries = Entries(vault, ("gate", gate), ("key", key), ("added", added));
        int asked = 0;
        ServerLogin Behind(int through, PublicKey trusted) => new("127.0.0.1", behind, Me)
        {
            Patience = TimeSpan.FromSeconds(8),
            Through = new(new("localhost", through, Me) { Patience = TimeSpan.FromSeconds(8) }, trusted, entries[0], _ => { asked++; return Copy(gate); })
        };
        using (var login = Behind(first, front.Public))
        {
            Assert.Equal(host.Public, (await login.Look(stop)).Key);
            Assert.Empty(await login.LookAtOthers(host.Public, stop));
            Assert.Equal((LoginFound.Works, "key"), await login.Try(host.Public, [entries[1]], _ => Copy(key), stop) is var one ? (one.Found, one.Key!.Current.Key!.Name) : default);
            using var opened = KeyFile.Write(key, "", null);
            using var source = new PrivateKeyFile(new MemoryStream(opened.Bytes.ToArray()));
            using var door = new PrivateKeyAuthenticationMethod(Me, source);
            Assert.True(await login.PutKey(host.Public, added.Public, "added", false, () => door, stop));
            Assert.Equal(LoginFound.Works, (await login.Try(host.Public, [entries[2]], _ => Copy(added), stop)).Found);
            // Another key of the server behind ends it, although the one in front is right.
            var wrong = await Assert.ThrowsAsync<Problem>(() => login.Try(other.Public, [entries[1]], _ => Copy(key), stop));
            Assert.Equal((Reason.OtherServerKey, "127.0.0.1"), (wrong.Reason, wrong.Detail));
            // Nobody is asked for each connection, only once for the way.
            Assert.Equal(1, asked);
        }
        async Task<Problem> Fails(int through, PublicKey trusted) { using var login = Behind(through, trusted); return await Assert.ThrowsAsync<Problem>(() => login.Look(stop)); }
        var front2 = await Fails(first, other.Public);
        Assert.Equal((Reason.OtherServerKey, "localhost", 1), (front2.Reason, front2.Detail, asked));
        var shut = await Fails(closed, front.Public);
        Assert.Equal((Reason.NoAnswer, "127.0.0.1", 2), (shut.Reason, shut.Detail, asked));
    }

    /// <summary>A server has several keys. The one that the person trusts counts, not the one that the server would like best.</summary>
    [Fact]
    public async Task A_server_with_several_keys_is_known_by_each_of_them()
    {
        using PrivateKey one = PrivateKey.NewEd25519(), two = PrivateKey.NewEcdsa(), three = Made.Rsa(3072);
        Start([one, two, three]);
        foreach (var host in new[] { one, two, three }) Assert.Equal(LoginFound.NoKeyFits, (await Login.Try(host.Public, [], _ => throw new InvalidOperationException(), TestContext.Current.CancellationToken)).Found);
        // Someone who compares with the page of a provider may find any of them there.
        Assert.Equal(one.Public, (await Login.Look(TestContext.Current.CancellationToken)).Key);
        Assert.Equal([two.Public, three.Public], await Login.LookAtOthers(one.Public, TestContext.Current.CancellationToken));
        Assert.Equal([one.Public, two.Public], await Login.LookAtOthers(three.Public, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_kind_that_the_server_does_not_have_is_no_failure()
    {
        using var host = Made.Rsa(3072);
        Start([host]);
        Assert.Equal(host.Public, (await Login.Look(TestContext.Current.CancellationToken)).Key);
        Assert.Empty(await Login.LookAtOthers(host.Public, TestContext.Current.CancellationToken));
    }

    /// <summary>The answer is complete or there is none. A kind that is missing in silence would later look like an attack.</summary>
    [Fact]
    public async Task A_server_that_stops_answering_halfway_gives_no_half_answer()
    {
        using PrivateKey one = PrivateKey.NewEd25519(), two = PrivateKey.NewEcdsa();
        int port = Start([one, two]);
        using var door = new TcpListener(IPAddress.Loopback, 0);
        door.Start();
        // The first connection reaches the server, the next ones are closed at once, as a server does that has locked out an address.
        var way = Task.Run(async () =>
        {
            using var near = await door.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
            using var far = new TcpClient("127.0.0.1", port);
            var both = Task.WhenAny(near.GetStream().CopyToAsync(far.GetStream()), far.GetStream().CopyToAsync(near.GetStream()));
            while (true) (await door.AcceptTcpClientAsync(TestContext.Current.CancellationToken)).Dispose();
        }, TestContext.Current.CancellationToken);
        var login = new ServerLogin("127.0.0.1", ((IPEndPoint)door.LocalEndpoint).Port, Me) { Patience = TimeSpan.FromSeconds(3) };
        Assert.Equal(Reason.ClosedAtOnce, (await Assert.ThrowsAsync<Problem>(() => login.LookAtOthers(one.Public, TestContext.Current.CancellationToken))).Reason);
        door.Stop();
        await Assert.ThrowsAnyAsync<Exception>(() => way);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl without an end")]
    [InlineData("# of the person\r\nssh-rsa AAAA old\r\n")]
    public async Task A_key_is_added_to_the_list_and_everything_in_it_stays(string? before)
    {
        using PrivateKey host = PrivateKey.NewEd25519(), way = PrivateKey.NewEd25519(), key = PrivateKey.NewEd25519();
        // The test logs in with a key where the person uses a password. Only a list in another place tells the server about it.
        IO.WriteAllText(File("door"), way.Public.Line() + "\n");
        Start([host], $"AuthorizedKeysFile \"{File("door")}\" \"{Listed}\"");
        using var opened = KeyFile.Write(way, "", null);
        using var source = new PrivateKeyFile(new MemoryStream(opened.Bytes.ToArray()));
        using var door = new PrivateKeyAuthenticationMethod(Me, source);
        // Never the real list of this account: the server must begin in the throwaway folder.
        using (var look = new SftpClient(new ConnectionInfo("127.0.0.1", Port, Me, door))) { await look.ConnectAsync(TestContext.Current.CancellationToken); Assert.Equal(Home, look.WorkingDirectory); }
        if (before is not null) List(before);
        using var second = new PrivateKeyAuthenticationMethod(Me, source);
        Assert.True(await Login.PutKey(host.Public, key.Public, "Home\nssh-rsa evil", false, () => second, TestContext.Current.CancellationToken));
        string expected = (before is null or "" ? "" : before + (before.EndsWith('\n') ? "" : "\n")) + key.Public.Line("Homessh-rsa evil") + "\n";
        Assert.Equal(expected, IO.ReadAllText(Listed));
        if (before is null && !OperatingSystem.IsWindows()) Assert.Equal((UnixFileMode.UserRead | UnixFileMode.UserWrite, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute), (IO.GetUnixFileMode(Listed), IO.GetUnixFileMode(Path.GetDirectoryName(Listed)!)));
        using var vault = Create(VaultPath);
        Assert.Equal(LoginFound.Works, (await Login.Try(host.Public, Entries(vault, ("k", key)), _ => Copy(key), TestContext.Current.CancellationToken)).Found);
        // Again adds nothing.
        using var third = new PrivateKeyAuthenticationMethod(Me, source);
        Assert.False(await Login.PutKey(host.Public, key.Public, "", false, () => third, TestContext.Current.CancellationToken));
        Assert.Equal(expected, IO.ReadAllText(Listed));
    }

    [Fact]
    public async Task A_server_without_passwords_is_told_apart_from_a_wrong_one()
    {
        using PrivateKey host = PrivateKey.NewEd25519(), key = PrivateKey.NewEd25519();
        Start([host]);
        using var password = Password("secret of the person");
        var problem = await Assert.ThrowsAsync<Problem>(() => Login.PutKey(host.Public, password, key.Public, ""));
        Assert.Equal(Reason.TakesNoPassword, problem.Reason);
        Assert.False(IO.Exists(Listed));
    }

    /// <summary>This server can't check a password, because it runs without the rights for it. It says that it takes one, gets it once and refuses it.</summary>
    [Fact]
    public async Task A_server_that_takes_a_password_says_so_and_gets_it_only_once()
    {
        using PrivateKey host = PrivateKey.NewEd25519(), key = PrivateKey.NewEd25519();
        Start([host], "PasswordAuthentication yes");
        using var vault = Create(VaultPath);
        var entries = Entries(vault, ("k", key));
        // Also somebody without any key has to learn that a password would do.
        Assert.True((await Login.Try(host.Public, [], _ => throw new InvalidOperationException(), TestContext.Current.CancellationToken)).TakesPassword);
        Assert.True((await Login.Try(host.Public, entries, _ => throw new InvalidOperationException(), TestContext.Current.CancellationToken)).TakesPassword);
        lock (this) Assert.DoesNotContain("password", log, StringComparison.OrdinalIgnoreCase);
        using var password = Password("secret of the person");
        Assert.Equal(Reason.LoginRefused, (await Assert.ThrowsAsync<Problem>(() => Login.PutKey(host.Public, password, key.Public, ""))).Reason);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        lock (this) Assert.Single(log.Split('\n'), line => line.StartsWith("Failed password for ", StringComparison.Ordinal));
        Assert.False(IO.Exists(Listed));
    }

    [Fact]
    public async Task Nobody_there_and_something_else_there_end_soon()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        int silent = ((IPEndPoint)other.LocalEndpoint).Port;
        var clock = Stopwatch.StartNew();
        // It takes the connection and says nothing.
        Assert.Equal(Reason.NoAnswer, (await Assert.ThrowsAsync<Problem>(() => new ServerLogin("127.0.0.1", silent, "a") { Patience = TimeSpan.FromSeconds(1) }.Look())).Reason);
        other.Stop();
        Assert.Equal(Reason.NoAnswer, (await Assert.ThrowsAsync<Problem>(() => new ServerLogin("127.0.0.1", silent, "a") { Patience = TimeSpan.FromSeconds(1) }.Look())).Reason);
        Assert.Equal(Reason.NoAnswer, (await Assert.ThrowsAsync<Problem>(() => new ServerLogin("nobody.invalid", 22, "a") { Patience = TimeSpan.FromSeconds(3) }.Look())).Reason);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(12));
        using var stop = new CancellationTokenSource(100);
        using var again = new TcpListener(IPAddress.Loopback, 0);
        again.Start();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ServerLogin("127.0.0.1", ((IPEndPoint)again.LocalEndpoint).Port, "a").Look(stop.Token));
    }

    // The caller disposes the key that it is given.
    private static PrivateKey Copy(PrivateKey key)
    {
        using var file = KeyFile.Write(key, "", null);
        return KeyFile.Read(file.Bytes)!.Open();
    }
}
