using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>The agent with an application that answers as the test says.</summary>
public sealed class AgentTests : Samples, IAgentOwner
{
    private static readonly AgentClient Ssh = new("ssh", "Windows", true), Old = new("ssh", "CentOS", false), Bridge = new("", "Windows", false) { IsBridge = true };
    private readonly FakeTimeProvider time = new();
    private readonly Agent agent;
    private Vault vault;
    private readonly PrivateKey home = PrivateKey.NewEd25519(), other = Made.Rsa(3072), homeHost = PrivateKey.NewEd25519(), nasHost = Made.Ecdsa(384), strange = PrivateKey.NewEcdsa();
    private readonly string homeId, otherId;
    private string? GitKey { set => gitKeys = value is null ? [] : [value]; }
    private string[] gitKeys = [];
    private bool locked;

    public AgentView View => AgentView.Of(vault.Entries, gitKeys) with { Linux = linux };
    private Dictionary<string, bool> linux = new() { ["Ubuntu"] = true, ["CentOS"] = false };
    Vault? IAgentOwner.Vault => locked ? null : vault;
    public bool IsPaused { get; set; }
    private AgentAnswer Answer { get; set; } = AgentAnswer.Deny;
    private Queue<string?> Passphrases { get; } = new();
    private List<Judgement> Asked { get; } = [];
    private List<AgentUse> Uses { get; } = [];
    private bool unlocks;
    private int unlocked, phrases;

    Task<bool> IAgentOwner.Unlock(Judgement what, AgentClient client, CancellationToken stop) { unlocked++; if (unlocks) locked = false; return Task.FromResult(unlocks); }
    Task<bool> IAgentOwner.UnlockKey(Judgement what, AgentClient client, CancellationToken stop)
    {
        keysAsked++;
        if (unlocksKey) LockHome(false);
        return Task.FromResult(unlocksKey);
    }
    private bool unlocksKey;
    private int keysAsked;
    private void LockHome(bool isLocked) => vault.Change(draft => draft.Change(vault.Find(homeId)!, vault.Find(homeId)!.Current.Key! with { IsLocked = isLocked }));
    Task<AgentAnswer> IAgentOwner.Ask(Judgement what, AgentClient client, CancellationToken stop) { Asked.Add(what); return WhenAsked?.Invoke(stop) ?? Task.FromResult(Answer); }
    /// <summary>What happens while a question is open. Without it the answer comes at once.</summary>
    private Func<CancellationToken, Task<AgentAnswer>>? WhenAsked { get; set; }
    Task<Secret?> IAgentOwner.AskPassphrase(Judgement what, AgentClient client, bool wasWrong, CancellationToken stop) { phrases++; return Task.FromResult(Passphrases.TryDequeue(out string? next) && next is not null ? Password(next) : null); }
    void IAgentOwner.Used(AgentUse use) => Uses.Add(use);
    private List<NoKeyFits> Misses { get; } = [];
    void IAgentOwner.Missed(NoKeyFits what) => Misses.Add(what);

    public AgentTests()
    {
        agent = new(this, time);
        vault = Create(VaultPath);
        string Add(PrivateKey key, string name, string passphrase, bool keep)
        {
            string id = "";
            using var phrase = Password(passphrase);
            using var file = KeyFile.Write(key, "", phrase, 4);
            vault.Change(draft => id = draft.Add(new KeyEntry { Name = name, Public = key.Public.Base64, PrivateFile = Stored(draft, name, file.Bytes.ToArray()), Passphrase = keep ? draft.Store(phrase.Bytes) : null }));
            return id;
        }
        (homeId, otherId) = (Add(home, "home", "pass", true), Add(other, "other", "", false));
        vault.Change(draft =>
        {
            draft.Add(new ServerEntry { Name = "home", Address = "h", Login = "alex", Key = homeId, HostKeys = [new(homeHost.Public.Base64, default)] });
            draft.Add(new ServerEntry { Name = "nas", Address = "n", Login = "backup", Key = otherId, HostKeys = [new(nasHost.Public.Base64, default)], MayForward = true });
        });
    }

    // ---- The other end

    private sealed class Connection : IDisposable
    {
        private readonly Socket near;
        private readonly Task serving;
        public Connection(Agent agent, AgentClient client)
        {
            using var door = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            door.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
            door.Listen();
            near = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, ReceiveTimeout = 10000 };
            near.Connect(door.LocalEndPoint!);
            var far = door.Accept();
            serving = agent.Serve(new NetworkStream(far, true), client);
        }

        public byte[] Say(byte[] message)
        {
            Tell(message);
            return Read();
        }

        public void Tell(byte[] message)
        {
            byte[] head = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(head, message.Length);
            near.Send([.. head, .. message]);
        }

        public byte[] Read()
        {
            using var stream = new NetworkStream(near, false);
            byte[] head = new byte[4];
            stream.ReadExactly(head);
            byte[] answer = new byte[BinaryPrimitives.ReadInt32BigEndian(head)];
            stream.ReadExactly(answer);
            return answer;
        }

        public byte[] Introduce(string linux)
        {
            using var message = new WireWriter().Byte(27).Text("linux@jsy-ssh-manager").Text(linux);
            return Say(message.ToArray());
        }

        public void Raw(byte[] bytes) => near.Send(bytes);
        public bool Ended() => serving.Wait(5000);

        public byte[] Bind(PrivateKey host, byte[] session, bool forwarding = false, byte[]? proof = null)
        {
            using var message = new WireWriter().Byte(27).Text("session-bind@openssh.com").Bytes(host.Public.Blob).Bytes(session).Bytes(proof ?? host.Sign(session)).Byte(forwarding ? (byte)1 : (byte)0);
            return Say(message.ToArray());
        }

        public byte[]? Sign(PrivateKey key, byte[] data, uint flags = 0)
        {
            using var message = new WireWriter().Byte(13).Bytes(key.Public.Blob).Bytes(data).Number(flags);
            var answer = new WireReader(Say(message.ToArray()));
            return answer.Byte() == 14 ? answer.Bytes().ToArray() : null;
        }

        public void Dispose() { near.Dispose(); Assert.True(Ended()); }
    }

    private Connection Connect(AgentClient? client = null) => new(agent, client ?? Ssh);

    private static byte[] Login(byte[] session, PrivateKey key, string user, PrivateKey? host = null, string? algorithm = null, string service = "ssh-connection")
    {
        using var data = new WireWriter().Bytes(session).Byte(50).Text(user).Text(service).Text(host is null ? "publickey" : "publickey-hostbound-v00@openssh.com").Byte(1)
            .Text(algorithm ?? (key.Public.Type == "ssh-rsa" ? "rsa-sha2-512" : key.Public.Type)).Bytes(key.Public.Blob);
        if (host is not null) data.Bytes(host.Public.Blob);
        return data.ToArray();
    }

    private static byte[] Git(string purpose = "git")
    {
        using var data = new WireWriter().Raw("SSHSIG"u8).Text(purpose).Text("").Text("sha512").Bytes(Some(64));
        return data.ToArray();
    }

    // A login as ssh does it. True when it was signed, and then the signature is good.
    private bool LogsIn(PrivateKey host, PrivateKey key, string user, AgentClient? client = null, bool named = true)
    {
        using var connection = Connect(client);
        byte[] session = Some(32), data = Login(session, key, user, named ? host : null);
        Assert.Equal([6], connection.Bind(host, session));
        byte[]? signature = connection.Sign(key, data, key.Public.Type == "ssh-rsa" ? 4u : 0);
        if (signature is not null) Assert.True(key.Public.Verify(data, signature));
        return signature is not null;
    }

    private AgentReason Last => Uses[^1].What.Reason;

    // ---- The rules

    [Fact]
    public void At_its_own_server_a_key_works_without_a_question()
    {
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.True(LogsIn(homeHost, home, "alex", named: false));
        Assert.True(LogsIn(nasHost, other, "backup"));
        Assert.Empty(Asked);
        Assert.Equal(0, phrases);
        Assert.Equal(AgentReason.OwnServer, Last);
        Assert.Equal("nas", Uses[^1].What.Server!.Name);
    }

    [Theory]
    [InlineData("Ubuntu", true)]
    [InlineData("CentOS", false)]
    public void The_bridge_speaks_for_the_Linux_that_it_names(string linux, bool isQuiet)
    {
        using var connection = Connect(Bridge);
        byte[] session = Some(32), data = Login(session, home, "alex", homeHost);
        Assert.Equal([6], connection.Introduce(linux));
        Assert.Equal([6], connection.Bind(homeHost, session));
        Assert.Equal(isQuiet, connection.Sign(home, data) is not null);
        Assert.Equal((linux, isQuiet ? 0 : 1), (Uses[^1].Client.Place, Asked.Count));
    }

    [Fact]
    public void A_Linux_that_is_switched_off_gets_nothing_more_also_on_a_connection_that_is_open()
    {
        using var connection = Connect(Bridge);
        Assert.Equal([6], connection.Introduce("Ubuntu"));
        Assert.Equal(12, connection.Say([11])[0]);
        linux = new() { ["CentOS"] = false };
        connection.Tell([11]);
        Assert.True(connection.Ended());
        // It goes while a question is open. The yes comes too late.
        using var asks = Connect(Bridge);
        byte[] session = Some(32);
        Assert.Equal([6], asks.Introduce("CentOS"));
        Assert.Equal([6], asks.Bind(homeHost, session));
        WhenAsked = _ => { linux = []; return Task.FromResult(AgentAnswer.Once); };
        Assert.Null(asks.Sign(home, Login(session, home, "alex", homeHost)));
        Assert.Equal(AgentReason.SwitchedOff, Last);
    }

    [Fact]
    public void A_bridge_without_a_connected_Linux_gets_nothing_not_even_the_names()
    {
        using var unknown = Connect(Bridge);
        unknown.Raw([0, 0, 0, 40, 27, 0, 0, 0, 21, .. "linux@jsy-ssh-manager"u8, 0, 0, 0, 10, .. "Not-chosen"u8]);
        Assert.True(unknown.Ended());
        using var silent = Connect(Bridge);
        silent.Raw([0, 0, 0, 1, 11]);
        Assert.True(silent.Ended());
        // Nobody else can speak for a Linux, also not later on.
        using var ssh = Connect();
        Assert.Equal([5], ssh.Introduce("Ubuntu"));
    }

    [Fact]
    public void Another_server_login_or_key_asks_and_no_means_no()
    {
        Assert.False(LogsIn(strange, home, "alex"));
        Assert.False(LogsIn(homeHost, home, "root"));
        Assert.False(LogsIn(nasHost, home, "backup"));
        Assert.Equal([AgentReason.OtherServer, AgentReason.OtherLogin, AgentReason.OtherKey], Asked.Select(what => what.Reason));
        Assert.Equal(AgentReason.Denied, Last);
        Assert.All(Asked, what => Assert.True(what.CanBeAllowedUntilLocked));
    }

    [Fact]
    public void Once_means_once_and_until_locked_ends_with_the_lock()
    {
        Answer = AgentAnswer.Once;
        Assert.True(LogsIn(strange, home, "alex"));
        Assert.True(LogsIn(strange, home, "alex"));
        Assert.Equal(2, Asked.Count);
        Answer = AgentAnswer.UntilLocked;
        Assert.True(LogsIn(strange, home, "alex"));
        Assert.True(LogsIn(strange, home, "alex"));
        Assert.Equal(3, Asked.Count);
        Assert.Equal(AgentReason.AllowedUntilLocked, Last);
        // Another login or another program is another question.
        Assert.True(LogsIn(strange, home, "root"));
        Assert.True(LogsIn(strange, home, "alex", new("Editor", "Windows", true)));
        Assert.Equal(5, Asked.Count);
        agent.Forget();
        Assert.True(LogsIn(strange, home, "alex"));
        Assert.Equal(6, Asked.Count);
    }

    [Fact]
    public void After_a_no_the_same_request_is_quiet_for_ten_minutes()
    {
        Assert.False(LogsIn(strange, home, "alex"));
        Assert.False(LogsIn(strange, home, "alex"));
        Assert.Single(Asked);
        Assert.Equal(AgentReason.AskedRecently, Last);
        Assert.Equal(1, agent.Silenced);
        Assert.False(LogsIn(strange, home, "alex", new("Git", "Windows", true)));
        Assert.Equal(2, Asked.Count);
        time.Advance(TimeSpan.FromMinutes(10.1));
        Assert.False(LogsIn(strange, home, "alex"));
        Assert.Equal(3, Asked.Count);
        agent.AskAgain();
        Assert.False(LogsIn(strange, home, "alex"));
        Assert.Equal(4, Asked.Count);
    }

    [Fact]
    public void An_old_ssh_and_a_program_without_the_name_of_the_server_always_ask()
    {
        Answer = AgentAnswer.UntilLocked;
        for (int i = 0; i < 2; i++) Assert.True(LogsIn(homeHost, home, "alex", Old));
        using var connection = Connect();
        for (int i = 0; i < 2; i++) Assert.NotNull(connection.Sign(home, Login(Some(32), home, "alex")));
        Assert.Equal([AgentReason.OldProgram, AgentReason.OldProgram, AgentReason.ServerNotNamed, AgentReason.ServerNotNamed], Asked.Select(what => what.Reason));
        Assert.All(Asked, what => Assert.False(what.CanBeAllowedUntilLocked));
    }

    /// <summary>What ssh does on a server: it says where it is, looks at the keys, perhaps wants a signature, leaves and ends.</summary>
    private void Visits(int? end, bool looks = true, bool signs = false, bool forwards = false, bool isFalse = false)
    {
        using var connection = Connect(Ssh with { Exit = _ => Task.FromResult(end) });
        byte[] session = Some(32);
        connection.Bind(strange, session, forwards);
        // One false proof is enough, also after a good one.
        if (isFalse) connection.Bind(strange, Some(32), proof: other.Sign(session));
        if (looks) Assert.Equal(12, connection.Say([11])[0]);
        if (signs) connection.Sign(home, Login(session, home, "git", strange));
    }

    [Fact]
    public void A_server_that_takes_no_key_is_told_once_and_every_other_end_is_quiet()
    {
        // A login with a password or a key file ends well or goes on. A key that was wanted fitted. The rest never came to the keys or can't be believed.
        Visits(0);
        Visits(null);
        Visits(255, signs: true);
        Visits(255, looks: false);
        Visits(255, forwards: true);
        Visits(255, isFalse: true);
        IsPaused = true;
        Visits(255);
        IsPaused = false;
        Assert.Empty(Misses);
        locked = true;
        Visits(255);
        Assert.Equal((strange.Public, 2, "ssh"), (Misses.Single().Host, Misses[0].Shown, Misses[0].Client.Program));
        Visits(255);
        Assert.Single(Misses);
        // Nobody said no to anything, so there is nothing to ask again.
        Assert.Equal(1, agent.Silenced);
        time.Advance(TimeSpan.FromMinutes(10.1));
        Visits(255);
        Assert.Equal(2, Misses.Count);
        agent.AskAgain();
        Visits(255);
        Assert.Equal(3, Misses.Count);
    }

    [Fact]
    public void A_key_can_ask_every_time()
    {
        vault.Change(draft => draft.Change(vault.Find(homeId)!, vault.Find(homeId)!.Current.Key! with { Ask = AskWhen.EveryTime }));
        Answer = AgentAnswer.Once;
        for (int i = 0; i < 2; i++) Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Equal(2, Asked.Count);
        Assert.Equal(AgentReason.KeyAsksEveryTime, Asked[0].Reason);
    }

    /// <summary>A rule at one server counts there and nowhere else, in both directions.</summary>
    [Fact]
    public void A_server_can_have_a_rule_of_its_own()
    {
        void Rule(AskWhen ofKey, AskWhen? ofServer)
        {
            vault.Change(draft => draft.Change(vault.Find(homeId)!, vault.Find(homeId)!.Current.Key! with { Ask = ofKey }));
            var at = vault.Entries.First(entry => entry.Current.Server is { Login: "alex" } server && server.Key == homeId);
            vault.Change(draft => draft.Change(at, at.Current.Server! with { Ask = ofServer }));
            Asked.Clear();
        }
        Answer = AgentAnswer.Once;
        Rule(AskWhen.ElsewhereOnly, AskWhen.EveryTime);
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Equal(AgentReason.KeyAsksEveryTime, Assert.Single(Asked).Reason);
        Rule(AskWhen.EveryTime, AskWhen.ElsewhereOnly);
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Empty(Asked);
        // The same server under a second name, without a rule: the key asks everywhere, so this asks too.
        vault.Change(draft => draft.Add(vault.Entries.First(entry => entry.Current.Server is { Login: "alex" } server && server.Key == homeId).Current.Server! with { Name = "second", Ask = null }));
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Single(Asked);
        Rule(AskWhen.ElsewhereOnly, null);
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Empty(Asked);
    }

    [Fact]
    public void Through_another_server_it_needs_the_permission_of_that_server_and_asks_every_time()
    {
        Answer = AgentAnswer.UntilLocked;
        bool Goes(PrivateKey way)
        {
            using var connection = Connect();
            byte[] first = Some(32), second = Some(32);
            Assert.Equal([6], connection.Bind(way, first, forwarding: true));
            // On the way itself nothing is signed.
            Assert.Null(connection.Sign(home, Login(first, home, "alex", way)));
            Assert.Equal([6], connection.Bind(homeHost, second));
            return connection.Sign(home, Login(second, home, "alex", homeHost)) is not null;
        }
        Assert.False(Goes(strange));
        Assert.Equal(AgentReason.NotAllowedToForward, Last);
        // A server of the list that has no permission is refused as well.
        Assert.False(Goes(homeHost));
        Assert.Equal((AgentReason.NotAllowedToForward, "home"), (Last, Uses[^1].What.From!.Name));
        Assert.Empty(Asked);
        Assert.True(Goes(nasHost));
        Assert.True(Goes(nasHost));
        Assert.Equal([AgentReason.Forwarded, AgentReason.Forwarded], Asked.Select(what => what.Reason));
        Assert.Equal(("nas", "home"), (Asked[0].From!.Name, Asked[0].Server!.Name));
        // The person has just denied nothing, so another key of that way asks too.
        Answer = AgentAnswer.Deny;
        Assert.False(Goes(nasHost));
    }

    [Fact]
    public void After_a_false_proof_nothing_on_that_connection_is_signed()
    {
        Answer = AgentAnswer.Once;
        byte[] session = Some(32);
        foreach (var attack in new Func<Connection, byte[]>[]
        {
            connection => connection.Bind(homeHost, session, proof: strange.Sign(session)),
            connection => connection.Bind(homeHost, session, proof: homeHost.Sign(Some(32))),
            connection => connection.Bind(homeHost, session, proof: []),
            connection => { connection.Bind(strange, Some(32)); return connection.Bind(homeHost, session); },
            connection => { connection.Bind(homeHost, session, forwarding: true); return connection.Bind(homeHost, session); }
        })
        {
            using var connection = Connect();
            Assert.Equal([5], attack(connection));
            Assert.Null(connection.Sign(home, Login(session, home, "alex", homeHost)));
            Assert.Equal(AgentReason.BrokenConnection, Last);
            connection.Bind(homeHost, session);
            Assert.Null(connection.Sign(home, Login(session, home, "alex", homeHost)));
        }
        Assert.Empty(Asked);
    }

    [Fact]
    public void Nothing_but_a_login_and_a_Git_signature_is_signed()
    {
        Answer = AgentAnswer.UntilLocked;
        GitKey = homeId;
        byte[] session = Some(32), good = Login(session, home, "alex", homeHost);
        using var connection = Connect();
        connection.Bind(homeHost, session);
        foreach (var (data, reason) in new (byte[], AgentReason)[]
        {
            ("a letter in your name"u8.ToArray(), AgentReason.NotALogin), ([], AgentReason.NotALogin), ([.. good, 0], AgentReason.NotALogin), (good[..^1], AgentReason.NotALogin),
            (Login(session, other, "alex", homeHost), AgentReason.NotALogin), (Login(session, home, "alex", service: "ssh-userauth"), AgentReason.NotALogin), (Login(session, home, "al\nex"), AgentReason.NotALogin),
            (Login(session, home, "alex", algorithm: "ssh-rsa"), AgentReason.TooWeak), (Login(Some(32), home, "alex", homeHost), AgentReason.WrongSession), (Login(session, home, "alex", strange), AgentReason.WrongSession),
            (Git("file"), AgentReason.NotForGit), (Git(""), AgentReason.NotForGit), ([.. Git(), 1], AgentReason.NotForGit), (Git()[..40], AgentReason.NotForGit)
        })
        {
            Assert.Null(connection.Sign(home, data));
            Assert.Equal(reason, Last);
        }
        Assert.Null(connection.Sign(other, Login(session, other, "backup", homeHost, "ssh-rsa")));
        Assert.Equal(AgentReason.TooWeak, Last);
        Assert.Null(connection.Sign(strange, Login(session, strange, "alex", homeHost)));
        Assert.Equal(AgentReason.UnknownKey, Last);
        Assert.Empty(Asked);
        Assert.NotNull(connection.Sign(home, good));
    }

    [Fact]
    public void Only_the_chosen_key_signs_for_Git_and_each_place_asks_once()
    {
        using var connection = Connect();
        Assert.Null(connection.Sign(home, Git()));
        GitKey = homeId;
        Assert.Null(connection.Sign(other, Git()));
        Assert.Empty(Asked);
        Answer = AgentAnswer.UntilLocked;
        for (int i = 0; i < 3; i++) Assert.NotNull(connection.Sign(home, Git()));
        Assert.Single(Asked);
        using var linux = Connect(Old);
        Assert.NotNull(linux.Sign(home, Git()));
        Assert.Equal(2, Asked.Count);
        agent.Forget();
        Assert.NotNull(connection.Sign(home, Git()));
        Assert.Equal(3, Asked.Count);
    }

    [Fact]
    public void A_yes_for_one_signing_key_says_nothing_about_another()
    {
        gitKeys = [homeId, otherId];
        vault.Change(draft => draft.Change(vault.Find(otherId)!, vault.Find(otherId)!.Current.Key! with { Ask = AskWhen.EveryTime }));
        using var connection = Connect();
        Answer = AgentAnswer.UntilLocked;
        Assert.NotNull(connection.Sign(home, Git()));
        Assert.NotNull(connection.Sign(home, Git()));
        Assert.Equal(AgentReason.FirstGitSignature, Assert.Single(Asked).Reason);
        Answer = AgentAnswer.Once;
        Assert.NotNull(connection.Sign(other, Git(), 4));
        Assert.NotNull(connection.Sign(other, Git(), 4));
        Assert.Equal([AgentReason.KeyAsksEveryTime, AgentReason.KeyAsksEveryTime], Asked.Skip(1).Select(what => what.Reason));
    }

    [Fact]
    public async Task A_yes_after_the_lock_counts_for_nothing()
    {
        var asked = new TaskCompletionSource();
        var answers = new TaskCompletionSource<AgentAnswer>();
        // A window that doesn't close by itself, so the late yes really comes.
        WhenAsked = _ => { asked.SetResult(); return answers.Task; };
        var login = Task.Run(() => LogsIn(strange, home, "alex"));
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        locked = true;
        agent.Forget();
        locked = false;
        answers.SetResult(AgentAnswer.UntilLocked);
        Assert.False(await login);
        Assert.Equal(AgentReason.Locked, Last);
        (WhenAsked, Answer) = (null, AgentAnswer.Once);
        // It is a new question, and nobody has said no to it.
        Assert.True(LogsIn(strange, home, "alex"));
        Assert.Equal(2, Asked.Count);
    }

    [Fact]
    public async Task The_lock_closes_a_question_and_so_does_the_end_of_the_program()
    {
        var asked = new SemaphoreSlim(0);
        WhenAsked = async stop => { asked.Release(); await Task.Delay(Timeout.Infinite, stop); return AgentAnswer.UntilLocked; };
        var login = Task.Run(() => LogsIn(strange, home, "alex"));
        Assert.True(await asked.WaitAsync(10000));
        agent.Forget();
        Assert.False(await login.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(AgentReason.Locked, Last);

        using (var connection = Connect())
        {
            byte[] session = Some(32), data = Login(session, home, "alex", strange);
            connection.Bind(strange, session);
            using var message = new WireWriter().Byte(13).Bytes(home.Public.Blob).Bytes(data).Number(0);
            connection.Tell(message.ToArray());
            Assert.True(await asked.WaitAsync(10000));
        }
        Assert.Equal(AgentReason.GaveUp, Last);
        Assert.Equal(0, agent.Silenced);

        // A program may send its next message already. That is no end.
        WhenAsked = async stop => { await Task.Delay(100, stop); return AgentAnswer.Once; };
        using var both = Connect();
        byte[] here = Some(32);
        both.Bind(strange, here);
        using var sign = new WireWriter().Byte(13).Bytes(home.Public.Blob).Bytes(Login(here, home, "alex", strange)).Number(0);
        both.Tell(sign.ToArray());
        both.Tell([11]);
        Assert.Equal([14, 12], new[] { both.Read()[0], both.Read()[0] });
    }

    /// <summary>Nobody can lock a single key. So the lock of the vault has to count for each one, also for a key that is in use.</summary>
    [Fact]
    public void The_lock_takes_every_key_at_once()
    {
        PrivateKey[] keys = [PrivateKey.NewEd25519(), PrivateKey.NewEcdsa(), Made.Rsa(2048)];
        try
        {
            Answer = AgentAnswer.UntilLocked;
            foreach (var key in keys)
            {
                using var file = KeyFile.Write(key, "", null);
                vault.Change(draft => draft.Add(new KeyEntry { Name = key.Public.Fingerprint, Public = key.Public.Base64, PrivateFile = Stored(draft, "id", file.Bytes.ToArray()) }));
            }
            Assert.All(keys, key => Assert.True(LogsIn(strange, key, "alex")));
            locked = true;
            agent.Forget();
            Assert.All(keys, key => Assert.False(LogsIn(strange, key, "alex")));
            locked = false;
            // Each was refused a moment ago, and that would count for ten minutes.
            agent.AskAgain();
            Asked.Clear();
            // The yes from before the lock counts for none of them any more.
            Assert.All(keys, key => Assert.True(LogsIn(strange, key, "alex")));
            Assert.Equal(keys.Length, Asked.Count);
        }
        finally { foreach (var key in keys) key.Dispose(); }
    }

    [Fact]
    public void While_locked_the_request_asks_for_the_password_and_goes_on()
    {
        locked = true;
        Assert.False(LogsIn(homeHost, home, "alex"));
        Assert.Equal((AgentReason.Locked, 1), (Last, unlocked));
        Assert.False(LogsIn(homeHost, home, "alex"));
        Assert.Equal((AgentReason.AskedRecently, 1), (Last, unlocked));
        // Whoever said "not now" and then opens the vault in the window expects the next try to work. It needs no question any more.
        locked = false;
        Assert.True(LogsIn(homeHost, home, "alex"));
        // Another server still needs one, and that question was not refused before.
        Assert.False(LogsIn(strange, home, "alex"));
        Assert.Single(Asked);
        Asked.Clear();
        locked = true;
        agent.AskAgain();
        unlocks = true;
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Empty(Asked);
        IsPaused = true;
        Assert.False(LogsIn(homeHost, home, "alex"));
        Assert.Equal(AgentReason.Paused, Last);
        using var connection = Connect();
        Assert.Equal([12, 0, 0, 0, 0], connection.Say([11]));
    }

    [Fact]
    public void A_key_locked_by_itself_signs_nothing_until_it_is_unlocked()
    {
        // It was in use a moment ago, so an opened copy of it lies in memory.
        Assert.True(LogsIn(homeHost, home, "alex"));
        LockHome(true);
        Assert.False(LogsIn(homeHost, home, "alex"));
        Assert.Equal((AgentReason.KeyLocked, 1), (Last, keysAsked));
        Assert.False(LogsIn(homeHost, home, "alex"));
        Assert.Equal((AgentReason.AskedRecently, 1), (Last, keysAsked));
        // The other key goes on as before.
        Answer = AgentAnswer.Once;
        Assert.True(LogsIn(strange, other, "alex"));
        // The vault was closed and opened in between.
        vault.Dispose();
        vault = Open(VaultPath);
        agent.Forget();
        agent.AskAgain();
        Assert.False(LogsIn(homeHost, home, "alex"));
        Assert.Equal((AgentReason.KeyLocked, 2), (Last, keysAsked));
        agent.AskAgain();
        unlocksKey = true;
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Equal(3, keysAsked);
    }

    [Fact]
    public void A_key_that_is_locked_during_a_question_signs_nothing()
    {
        Answer = AgentAnswer.Once;
        WhenAsked = _ => { LockHome(true); return Task.FromResult(AgentAnswer.Once); };
        Assert.False(LogsIn(strange, home, "alex"));
        Assert.Equal(AgentReason.KeyLocked, Last);
    }

    [Fact]
    public void A_key_without_a_kept_passphrase_asks_once_until_the_vault_is_locked()
    {
        vault.Change(draft => draft.Change(vault.Find(homeId)!, vault.Find(homeId)!.Current.Key! with { Passphrase = null }));
        Assert.False(LogsIn(homeHost, home, "alex"));
        Assert.Equal(AgentReason.NoPassphrase, Last);
        agent.AskAgain();
        foreach (string word in new[] { "wrong", "", "pass" }) Passphrases.Enqueue(word);
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Equal(4, phrases);
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Equal(4, phrases);
        agent.Forget();
        Assert.False(LogsIn(homeHost, home, "alex"));
        Assert.Equal(5, phrases);
    }

    [Fact]
    public void After_a_new_password_a_key_without_a_kept_passphrase_asks_once_more_and_signs()
    {
        vault.Change(draft => draft.Change(vault.Find(homeId)!, vault.Find(homeId)!.Current.Key! with { Passphrase = null }));
        Passphrases.Enqueue("pass");
        Assert.True(LogsIn(homeHost, home, "alex"));
        // The vault gets a new key with it, and nobody locked it. What was sealed with the old one is worth nothing now.
        using Secret now = Password(), next = Password("another good password");
        vault.ChangePassword(now, next, false, Cheap);
        Passphrases.Enqueue("pass");
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.True(LogsIn(homeHost, home, "alex"));
        Assert.Equal(2, phrases);
    }

    // ---- Protocol

    [Fact]
    public void Other_messages_are_refused_and_broken_ones_end_the_connection()
    {
        using (var connection = Connect())
        {
            foreach (byte type in new byte[] { 0, 1, 9, 17, 18, 19, 20, 22, 23, 25, 26, 27, 255 }) Assert.Equal([5], connection.Say([type, 0, 0, 0, 0]));
            Assert.Equal(2, new WireReaderCount(connection.Say([11])).Count);
        }
        foreach (byte[] bad in new byte[][] { [0, 0, 0, 0], [255, 255, 255, 255], [0, 5, 0, 0] })
        {
            using var connection = Connect();
            connection.Raw(bad);
            Assert.True(connection.Ended());
        }
        var random = new Random(3);
        for (int i = 0; i < 300; i++)
        {
            using var connection = Connect();
            byte[] message = Some(random.Next(1, 300));
            message[0] = (byte)(i % 3 == 0 ? 13 : i % 3 == 1 ? 27 : 11);
            Assert.True(connection.Say(message)[0] is 5 or 12);
        }
        Assert.Empty(Asked);
    }

    private readonly struct WireReaderCount(byte[] answer)
    {
        public int Count => BinaryPrimitives.ReadInt32BigEndian(answer.AsSpan(1));
    }

    [Fact]
    public async Task The_tools_of_OpenSSH_work_with_it()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Windows uses a pipe. That is tried in the test computer."); return; }
        string path = File("a.sock");
        using var door = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        door.Bind(new UnixDomainSocketEndPoint(path));
        door.Listen();
        using var stop = new CancellationTokenSource();
        var accept = Task.Run(async () => { try { while (true) _ = agent.Serve(new NetworkStream(await door.AcceptAsync(stop.Token), true), Ssh, stop.Token); } catch (OperationCanceledException) { } });
        async Task<(int Code, string Said)> Run(string tool, params string[] arguments)
        {
            var start = new ProcessStartInfo(tool, arguments) { RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["SSH_AUTH_SOCK"] = path;
            using var run = Process.Start(start)!;
            string said = await run.StandardOutput.ReadToEndAsync() + await run.StandardError.ReadToEndAsync();
            await run.WaitForExitAsync();
            return (run.ExitCode, said);
        }
        var (code, list) = await Run("ssh-add", "-l");
        Assert.Equal(0, code);
        Assert.Contains(home.Public.Fingerprint + " home", list);
        Assert.Contains(other.Public.Fingerprint + " other", list);
        GitKey = homeId;
        Answer = AgentAnswer.UntilLocked;
        IO.WriteAllText(File("home.pub"), home.Public.Line());
        IO.WriteAllText(File("text"), "a commit");
        (code, string said) = await Run("ssh-keygen", "-Y", "sign", "-n", "git", "-f", File("home.pub"), File("text"));
        Assert.True(code == 0, said);
        IO.WriteAllText(File("allowed"), SshConfigWriter.AllowedSigners([("me@example.net", home.Public)]));
        var check = new ProcessStartInfo("ssh-keygen", ["-Y", "verify", "-f", File("allowed"), "-I", "me@example.net", "-n", "git", "-s", File("text.sig")]) { RedirectStandardInput = true, RedirectStandardOutput = true };
        using var verify = Process.Start(check)!;
        await verify.StandardInput.WriteAsync("a commit");
        verify.StandardInput.Close();
        Assert.Contains("Good \"git\" signature", await verify.StandardOutput.ReadToEndAsync());
        Assert.NotEqual(0, (await Run("ssh-keygen", "-Y", "sign", "-n", "file", "-f", File("home.pub"), File("allowed"))).Code);
        Assert.NotEqual(0, (await Run("ssh-add", "-D")).Code);
        await stop.CancelAsync();
        await accept;
    }
}
