using System.Net;
using System.Net.Sockets;

namespace SshManager.Window.Tests;

/// <summary>The way to a server: the first time, the next time, and everything that can stand in between.</summary>
public sealed class ServerJobTests : DeskTest
{
    private async Task<RealDesk> Opened(params string[] keys)
    {
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        foreach (string key in keys) await desk.MakeKey(key, KeyKind.Usual, null);
        return desk;
    }

    /// <summary>What the person sees in the terminal that opened, when they type a command there.</summary>
    private (int Code, string Said) InTerminal(params string[] words) => Pc.Run(Pc.Ssh!, Folder, [.. words, "echo", "HERE"]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_first_time_compares_the_key_and_the_next_time_goes_straight_there(bool worksInWindows)
    {
        var server = Serve("mira");
        var desk = await Opened("Home", "Work");
        server.Let(desk.PublicLine("Work"));
        await desk.Change(desk.Now.Pc with { Windows = worksInWindows });
        using (var visit = desk.Visit($"ssh -L 8080:localhost:80 mira@127.0.0.1 -p {server.Port}"))
        {
            var first = Assert.IsType<FirstTime>(await visit.Go(default));
            Assert.Equal((server.Host.Public.Fingerprint, "-L 8080:localhost:80"), (first.Key.Value, Assert.Single(first.NotUsed)));
            Assert.Empty(desk.Now.Places);
            // Two keys, and nobody used one of them for a server. The person chooses, first the wrong one.
            Assert.Empty(Assert.IsType<NoKeyFits>(await visit.Trust(first.Key, default)).Shown);
            Assert.Equal("Home", Assert.Single(Assert.IsType<NoKeyFits>(await visit.TryKey("Home", default)).Shown));
            Assert.Empty(desk.Now.Places);
            var there = Assert.IsType<Arrived>(await visit.TryKey("Work", default)).Place;
            Assert.Equal(("127.0.0.1", "Work", PlaceState.Works), (there.Name, there.Key, there.State));
        }
        Assert.True(Pc.Terminals.TryDequeue(out string[]? words));
        Assert.Equal((0, "HERE\n"), InTerminal(words));
        // The person's own configuration has our line only when the keys shall work in Windows.
        Assert.Equal(worksInWindows, File.Exists(Path.Combine(Pc.SshFolder, "config")));
        desk.Change(desk.Now.Places[0] with { Name = "nas" });
        using (var visit = desk.Visit("nas")) Assert.IsType<Arrived>(await visit.Go(default));
        Assert.True(Pc.Terminals.TryDequeue(out words));
        Assert.Equal("nas", words[^1]);
        Assert.Equal((0, "HERE\n"), InTerminal(words));
        Assert.Contains(desk.Uses, use => use is { By: "You, with Connect", Where: "nas", Key: "Work" });
        Assert.Equal(["nas"], desk.Now.Keys.First(key => key.Name == "Work").Opens);
    }

    [Fact]
    public async Task Another_server_key_stops_everything_until_the_person_trusts_it()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        server.Let(desk.PublicLine("Home"));
        await desk.Change(desk.Now.Pc with { Windows = true });
        string line = $"mira@127.0.0.1:{server.Port}";
        using (var visit = desk.Visit(line)) Assert.IsType<Arrived>(await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default));
        await desk.Settled;
        Assert.Equal(0, InTerminal("127.0.0.1").Code);
        server.Dispose();
        using var changed = new TestServer(Path.Combine(Folder, "another"), "mira", port: server.Port);
        changed.Let(desk.PublicLine("Home"));
        // A terminal refuses as well, because ssh reads what the app trusts.
        var refused = InTerminal("127.0.0.1");
        Assert.NotEqual(0, refused.Code);
        Assert.Contains("HOST IDENTIFICATION HAS CHANGED", refused.Said, StringComparison.Ordinal);
        using (var visit = desk.Visit(desk.Now.Places[0]))
        {
            var other = Assert.IsType<OtherServerKey>(await visit.Go(default));
            Assert.Equal((server.Host.Public.Fingerprint, changed.Host.Public.Fingerprint), (other.Before.Value, other.Now.Value));
            Assert.Equal(PlaceState.Stopped, desk.Now.Places[0].State);
        }
        // It stays stopped, also after a restart.
        await desk.DisposeAsync();
        desk = Start();
        Assert.True(await desk.Open(Typed()));
        Assert.Equal(PlaceState.Stopped, desk.Now.Places[0].State);
        using (var visit = desk.Visit(desk.Now.Places[0]))
        {
            var other = Assert.IsType<OtherServerKey>(await visit.Go(default));
            Assert.IsType<Arrived>(await visit.Trust(other.Now, default));
        }
        Assert.Equal((PlaceState.Works, changed.Host.Public.Fingerprint), (desk.Now.Places[0].State, desk.Now.Places[0].Trusted!.Value.Key.Value));
        await desk.Settled;
        Assert.Equal((0, "HERE\n"), InTerminal("127.0.0.1"));
    }

    [Fact]
    public async Task No_key_fits_yet_and_the_server_waits_in_the_list()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}"))
        {
            var none = Assert.IsType<NoKeyFits>(await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default));
            Assert.Equal(("mira", false, "Home"), (none.Login, none.TakesPassword, Assert.Single(none.Shown)));
            Assert.Empty(desk.Now.Places);
            Assert.Contains("ssh can't use this name", Refused(() => visit.KeepForLater("Home", "my server")), StringComparison.Ordinal);
            visit.KeepForLater("Home", "nas");
        }
        Assert.Equal((PlaceState.NotTried, "nas"), (desk.Now.Places[0].State, desk.Now.Places[0].Name));
        server.Let(desk.PublicLine("Home"));
        using (var visit = desk.Visit(desk.Now.Places[0])) Assert.IsType<Arrived>(await visit.Go(default));
        Assert.Equal(PlaceState.Works, desk.Now.Places[0].State);
    }

    [Fact]
    public async Task An_empty_vault_goes_the_same_way_with_its_first_key()
    {
        var server = Serve("mira");
        var desk = await Opened();
        using var visit = desk.Visit($"mira@127.0.0.1:{server.Port}");
        var none = Assert.IsType<NoKeyFits>(await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default));
        Assert.Empty(none.Shown);
        await desk.MakeKey("First", KeyKind.Usual, null);
        visit.KeepForLater("First", none.Name);
        Assert.Equal("First", desk.Now.Places[0].Key);
    }

    [Fact]
    public async Task A_server_that_is_away_or_hangs_up_says_so_and_can_be_tried_again()
    {
        var desk = await Opened("Home");
        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); port = ((IPEndPoint)free.LocalEndpoint).Port; }
        using var visit = desk.Visit($"mira@127.0.0.1:{port}");
        Assert.Equal("127.0.0.1", Assert.IsType<NoAnswer>(await visit.Go(default)).Address);
        using (var rude = new TcpListener(IPAddress.Loopback, port))
        {
            rude.Start();
            _ = Task.Run(async () => { while (true) (await rude.AcceptTcpClientAsync()).Dispose(); });
            Assert.IsType<ClosedAtOnce>(await visit.Go(default));
        }
        var server = new TestServer(Path.Combine(Folder, "late"), "mira", port: port);
        try { Assert.IsType<FirstTime>(await visit.Go(default)); }
        finally { server.Dispose(); }
        Assert.Empty(desk.Now.Places);
        // The person presses Stop.
        using var stop = new CancellationTokenSource();
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        using var waiting = desk.Visit($"mira@127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}");
        var go = waiting.Go(stop.Token);
        await Task.Delay(200);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => go);
    }

    [Fact]
    public async Task A_server_that_does_not_answer_can_wait_in_the_list()
    {
        var desk = await Opened("Home");
        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); port = ((IPEndPoint)free.LocalEndpoint).Port; }
        using (var visit = desk.Visit($"mira@127.0.0.1:{port}"))
        {
            Assert.IsType<NoAnswer>(await visit.Go(default));
            Assert.Equal("127.0.0.1", visit.NewName);
            Assert.Contains("ssh can't use this name", Refused(() => visit.KeepForLater("", "my server")), StringComparison.Ordinal);
            Assert.Empty(desk.Now.Places);
            visit.KeepForLater("", "nas");
            // It is in the list now, so there is nothing more to keep.
            Assert.Equal("", visit.NewName);
        }
        var waits = Assert.Single(desk.Now.Places);
        Assert.Equal(("nas", $"mira@127.0.0.1", port, "", PlaceState.NotTried, null), (waits.Name, waits.Who, waits.Port, waits.Key, waits.State, waits.Trusted));
        // A site for Git comes with its key, and no other way.
        using (var site = desk.Visit("git@code.example")) Assert.Equal("", site.NewName);
        // Later it answers. Nobody has seen its key yet, so the first connection asks as always, and the only key of the vault is tried.
        using var server = new TestServer(Path.Combine(Folder, "late"), "mira", port: port);
        server.Let(desk.PublicLine("Home"));
        using (var visit = desk.Visit(waits))
        {
            Assert.Equal(server.Host.Public.Fingerprint, Assert.IsType<FirstTime>(await visit.Go(default)).Key.Value);
            Assert.Equal("Home", Assert.IsType<Arrived>(await visit.Trust(new("Ed25519", server.Host.Public.Fingerprint), default)).Place.Key);
        }
        Assert.Equal(("nas", "Home", PlaceState.Works), (desk.Now.Places[0].Name, desk.Now.Places[0].Key, desk.Now.Places[0].State));
    }

    [Fact]
    public async Task The_test_of_a_login_asks_nobody_and_opens_nothing()
    {
        var server = Serve("mira");
        var desk = await Opened("Home", "Work");
        server.Let(desk.PublicLine("Home"));
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}"))
        {
            await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default);
            visit.KeepForLater("Home", "nas");
        }
        Place Now() => desk.Now.Places[0];
        async Task<LoginTest> Test() => (await desk.TryLogin(Now(), default)).Kind;
        Assert.Equal(PlaceState.NotTried, Now().State);
        var works = await desk.TryLogin(Now(), default);
        Assert.Equal((LoginTest.Works, "It lets you in with the key Home."), (works.Kind, works.Words));
        Assert.Equal(PlaceState.Works, Now().State);
        Assert.Contains(desk.Uses, use => use is { Where: "nas", Key: "Home" });

        desk.Change(Now() with { Key = "Work" });
        Assert.Equal(LoginTest.TakesNoKey, await Test());
        Assert.Equal(PlaceState.NotTried, Now().State);
        desk.Change(Now() with { Key = "" });
        Assert.Equal(LoginTest.NoKey, await Test());

        // Its passphrase is nowhere. The server says that it takes the key, and nobody is asked.
        var closed = await desk.MakeKey("Guard", KeyKind.Usual, Typed("blue kettle"));
        desk.ForgetPassphrase(closed.Id);
        desk.Change(Now() with { Key = "Guard" });
        Assert.Equal(LoginTest.TakesNoKey, await Test());
        server.Let(desk.PublicLine("Guard"));
        Assert.Equal(LoginTest.KnowsKey, await Test());
        Assert.Equal(PlaceState.NotTried, Now().State);
        Assert.Empty(Person.Asked);
        Assert.Empty(Pc.Terminals);

        // Another machine answers in its place. It gets no login.
        int port = server.Port;
        server.Dispose();
        Assert.Equal(LoginTest.NoAnswer, await Test());
        using (var rude = new TcpListener(IPAddress.Loopback, port))
        {
            rude.Start();
            _ = Task.Run(async () => { while (true) (await rude.AcceptTcpClientAsync()).Dispose(); });
            Assert.Equal(LoginTest.ClosedAtOnce, await Test());
        }
        using var other = new TestServer(Path.Combine(Folder, "other"), "mira", port: port);
        other.Let(desk.PublicLine("Guard"));
        Assert.Equal(LoginTest.OtherServerKey, await Test());
        Assert.Equal(PlaceState.Stopped, Now().State);
        Assert.DoesNotContain("publickey", other.Log, StringComparison.Ordinal);
        // With another address nobody has compared anything yet, and a test is no moment to trust somebody.
        desk.Change(Now() with { Who = "mira@localhost" });
        Assert.Equal(LoginTest.NotCompared, await Test());
        Assert.Null(Now().Trusted);

        var last = Now();
        desk.Lock();
        Assert.Contains("locked", (await Assert.ThrowsAnyAsync<DeskProblem>(() => desk.TryLogin(last, default))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_test_of_a_login_names_the_server_on_the_way_and_the_account_of_a_site()
    {
        TestServer front = Serve("mira"), behind = Serve("mira"), site = Serve("git", "Hi there, mira! You are in.");
        var desk = await Opened("Home");
        foreach (var one in new[] { front, behind, site }) one.Let(desk.PublicLine("Home"));
        async Task Keep(string line, string name)
        {
            using var visit = desk.Visit(line);
            await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default);
            if (name.Length > 0) desk.Change(desk.Now.Places.First(place => place.Name != "gate" && !place.IsGit) with { Name = name });
        }
        Place Of(string name) => desk.Now.Places.First(place => place.Name == name);
        await Keep($"mira@127.0.0.1:{front.Port}", "gate");
        await Keep($"ssh -J gate mira@localhost -p {behind.Port}", "inside");
        Pc.Terminals.Clear();
        Assert.Equal(LoginTest.Works, (await desk.TryLogin(Of("inside"), default)).Kind);

        // The key of the one in front needs the person. That is said, and nobody is asked.
        var closed = await desk.MakeKey("Guard", KeyKind.Usual, Typed("blue kettle"));
        desk.ForgetPassphrase(closed.Id);
        front.Let(desk.PublicLine("Guard"));
        desk.Change(Of("gate") with { Key = "Guard" });
        Assert.Contains("Guard", await Refused(() => desk.TryLogin(Of("inside"), default)), StringComparison.Ordinal);
        Assert.Empty(Person.Asked);
        front.Dispose();
        Assert.Contains("127.0.0.1", await Refused(() => desk.TryLogin(Of("inside"), default)), StringComparison.Ordinal);

        await desk.Change(desk.Now.Pc with { Git = true });
        using (var visit = desk.Visit($"ssh://git@127.0.0.1:{site.Port}/shop.git"))
        {
            await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default);
            if (desk.Now.Places.All(place => !place.IsGit)) await visit.TryKey("Home", default);
        }
        var git = desk.Now.Places.First(place => place.IsGit);
        Assert.Equal("It knows you as mira, with the key Home.", (await desk.TryLogin(git, default)).Words);
        site.Let(desk.PublicLine("Guard"));
        Assert.Equal(LoginTest.TakesNoKey, (await desk.TryLogin(git, default)).Kind);
        desk.Use(desk.Sites.First(known => known.Address == "127.0.0.1"), "Guard", "mira");
        Assert.Equal(LoginTest.KnowsKey, (await desk.TryLogin(git, default)).Kind);
        Assert.Empty(Person.Asked);
        Assert.Empty(Pc.Terminals);
    }

    [Fact]
    public async Task The_way_goes_through_another_server()
    {
        TestServer front = Serve("mira"), behind = Serve("mira");
        var desk = await Opened("Front", "Behind");
        front.Let(desk.PublicLine("Front"));
        behind.Let(desk.PublicLine("Behind"));
        await desk.Change(desk.Now.Pc with { Windows = true });
        string line = $"ssh -J gate mira@127.0.0.1 -p {behind.Port}";
        Assert.Contains("isn't in your list", await Refused(async () => { using var early = desk.Visit(line); await early.Go(default); }), StringComparison.Ordinal);
        using (var visit = desk.Visit($"mira@127.0.0.1:{front.Port}"))
        {
            await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default);
            Assert.IsType<Arrived>(await visit.TryKey("Front", default));
        }
        desk.Change(desk.Now.Places[0] with { Name = "gate" });
        using (var visit = desk.Visit(line))
        {
            // The one key that is used for servers was tried by itself.
            Assert.Equal("Front", Assert.Single(Assert.IsType<NoKeyFits>(await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default)).Shown));
            Assert.IsType<Arrived>(await visit.TryKey("Behind", default));
        }
        var second = desk.Now.Places.First(place => place.Name != "gate");
        Assert.Equal(("gate", "Behind"), (second.Through, second.Key));
        await desk.Settled;
        Assert.Equal((0, "HERE\n"), InTerminal(second.Name));
        // A key of the first server needs its passphrase. The person is asked for that one, once on the whole way.
        var guard = await desk.MakeKey("Guard", KeyKind.Usual, Typed("blue kettle"));
        desk.ForgetPassphrase(guard.Id);
        front.Let(desk.PublicLine("Guard"));
        desk.Change(desk.Now.Places.First(place => place.Name == "gate") with { Key = "Guard" });
        Person.Phrase = ("blue kettle", false);
        using (var visit = desk.Visit(second)) Assert.IsType<Arrived>(await visit.Go(default));
        Assert.Equal([$"passphrase: SSH Manager, {second.Name}, Guard"], Person.Asked);
        // Nobody would get anywhere on a way that leads back to itself.
        Assert.Contains("nobody would get there", Refused(() => desk.Change(desk.Now.Places.First(place => place.Name == "gate") with { Through = second.Name })), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_stands_in_the_details_is_checked_and_another_address_is_another_server()
    {
        var server = Serve("mira");
        var desk = await Opened("Home", "Work");
        server.Let(desk.PublicLine("Home"));
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}"))
        {
            await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default);
            Assert.IsType<Arrived>(await visit.TryKey("Home", default));
        }
        var place = desk.Now.Places[0];
        foreach (var wrong in new[] { place with { Name = "two words" }, place with { Who = "mi ra@127.0.0.1" }, place with { Who = "mira@-oProxyCommand=x" }, place with { Name = "" }, place with { Port = 0 } })
            Refused(() => desk.Change(wrong));
        Assert.Equal(place, desk.Now.Places[0] with { Folders = place.Folders });
        desk.Change(place with { Name = "nas", Key = "Work", MayHandOn = true });
        Assert.Equal(("nas", "Work", true, PlaceState.NotTried), (desk.Now.Places[0].Name, desk.Now.Places[0].Key, desk.Now.Places[0].MayHandOn, desk.Now.Places[0].State));
        Assert.NotNull(desk.Now.Places[0].Trusted);
        // A rule of its own comes, stays over a lock, and goes again.
        Assert.Null(desk.Now.Places[0].AsksEachTime);
        foreach (bool? rule in new bool?[] { true, false, null })
        {
            desk.Change(desk.Now.Places[0] with { AsksEachTime = rule });
            Assert.Equal(rule, desk.Now.Places[0].AsksEachTime);
        }
        desk.Change(desk.Now.Places[0] with { Who = "mira@localhost" });
        Assert.Null(desk.Now.Places[0].Trusted);
        using (var visit = desk.Visit(desk.Now.Places[0])) Assert.IsType<FirstTime>(await visit.Go(default));
        var back = desk.Remove(desk.Now.Places[0].Id);
        Assert.Empty(desk.Now.Places);
        back();
        Assert.Equal("nas", desk.Now.Places[0].Name);
    }

    [Fact]
    public async Task A_key_with_a_passphrase_that_nobody_kept_asks_for_it()
    {
        var server = Serve("mira");
        var desk = await Opened();
        var made = await desk.MakeKey("Home", KeyKind.Usual, Typed("blue kettle"));
        desk.ForgetPassphrase(made.Id);
        server.Let(desk.PublicLine("Home"));
        await desk.Change(desk.Now.Pc with { Windows = true });
        ServerKey key;
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}"))
        {
            key = Assert.IsType<FirstTime>(await visit.Go(default)).Key;
            // Nobody answers, so the way ends and nothing is kept.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => visit.Trust(key, default));
        }
        Assert.Equal("passphrase: SSH Manager, 127.0.0.1, Home", Person.Asked.Last());
        Assert.Empty(desk.Now.Places);
        Person.Phrase = ("blue kettle", false);
        using (var visit = desk.Visit($"mira@127.0.0.1:{server.Port}"))
        {
            await visit.Go(default);
            Assert.IsType<Arrived>(await visit.Trust(key, default));
        }
        await desk.Settled;
        // The terminal asks for itself once, and keeps it until the vault is locked.
        Person.Asked.Clear();
        Assert.Equal((0, "HERE\n"), InTerminal("127.0.0.1"));
        Assert.Equal((0, "HERE\n"), InTerminal("127.0.0.1"));
        Assert.Single(Person.Asked);
        Assert.Equal(Protection.Asked, desk.Now.Keys[0].Protection);
        desk.Lock();
        Assert.True(await desk.Open(Typed()));
        Person.Phrase = ("blue kettle", true);
        Assert.Equal(0, InTerminal("127.0.0.1").Code);
        Assert.Equal((2, Protection.Kept), (Person.Asked.Count, desk.Now.Keys[0].Protection));
    }

    [Fact]
    public async Task A_key_that_the_line_names_has_to_be_in_the_vault()
    {
        var desk = await Opened("Home");
        using var foreign = PrivateKey.NewEd25519();
        string path = Path.Combine(Pc.Home, "key.pem");
        using (var file = KeyFile.Write(foreign, "x", null)) File.WriteAllBytes(path, file.Bytes.ToArray());
        var server = Serve("mira");
        server.Let(foreign.Public.Line("x"));
        string line = $"ssh -i ~/key.pem mira@127.0.0.1 -p {server.Port}";
        using (var visit = desk.Visit(line))
        {
            var first = Assert.IsType<FirstTime>(await visit.Go(default));
            Assert.Contains("isn't in your vault yet", await Refused(() => visit.Trust(first.Key, default)), StringComparison.Ordinal);
        }
        var found = await desk.Look([path]);
        Assert.Null(await desk.TakeIn([found[0].Id], new Dictionary<string, Secret>()));
        using (var visit = desk.Visit(line))
        {
            var first = Assert.IsType<FirstTime>(await visit.Go(default));
            Assert.Equal("key", Assert.IsType<Arrived>(await visit.Trust(first.Key, default)).Place.Key);
        }
    }
}
