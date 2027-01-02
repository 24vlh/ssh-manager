using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;

[assembly: SupportedOSPlatform("linux")]

namespace SshManager.Window.Tests;

/// <summary>
/// A PC in a temporary folder. The real ssh and the real Git run on it, but they see another home folder, so the settings and keys of whoever runs the tests stay out of reach.
/// </summary>
internal sealed class TestComputer : IComputer
{
    private readonly string folder;

    public TestComputer(string folder, string name = "STUDIO-PC")
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "These tests take the tools of Linux. In Windows the real program is tested.");
        (this.folder, Name) = (folder, name);
        foreach (string part in new[] { Home, SshFolder, Tools }) Directory.CreateDirectory(part);
        // ssh asks the system for the home folder and not the environment. In a space of its own the temporary one lies there, and nothing
        // of the configuration for this computer. A server that the app doesn't name has a port where nobody listens, so no test ever reaches a real one.
        Ssh = Tool("ssh", $"exec unshare -rm sh -c 'mount --bind \"$0\" /root && mount -t tmpfs none /etc/ssh && printf \"Port 9\\n\" > /etc/ssh/ssh_config && HOME=/root exec /usr/bin/ssh \"$@\"' '{Home}' \"$@\"");
        Git = Tool("git", $"export HOME='{Home}' GIT_CONFIG_NOSYSTEM=1 GIT_TERMINAL_PROMPT=0\nunset SSH_AUTH_SOCK XDG_CONFIG_HOME GIT_CONFIG_GLOBAL GIT_DIR GIT_SSH GIT_SSH_COMMAND\nexec /usr/bin/git \"$@\"");
        // In Windows ssh-link.exe does this: it asks the app to sign.
        Link = Tool("ssh-link.exe", "if [ \"$1\" = ssh ]; then shift; exec '" + Tools + "/ssh' \"$@\"; fi\nSSH_AUTH_SOCK=\"$(cat \"$(dirname \"$0\")/agent\")\" exec /usr/bin/ssh-keygen \"$@\"");
    }

    private string Tools => Path.Combine(folder, "tools");
    public string Home => Path.Combine(folder, "home");

    public string Tool(string name, string does)
    {
        string path = Path.Combine(Tools, name);
        File.WriteAllText(path, "#!/bin/sh\n" + does + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    public string Name { get; }
    public string User => "mira";
    /// <summary>Something that happens in the middle, whenever the app looks at the folder of ssh. That is also what it does right after a vault was opened or a key taken in.</summary>
    public Action? WhenLookedAt { get; set; }
    public string SshFolder
    {
        get
        {
            WhenLookedAt?.Invoke();
            return Path.Combine(Home, ".ssh");
        }
    }
    public string DataFolder => Path.Combine(folder, "data");
    public string VaultFolder => Path.Combine(folder, "documents");
    public string? Ssh { get; set; }
    public string? Git { get; set; }
    public string? Link { get; set; }
    public string? Program { get; set; } = "/opt/SSH Manager";

    /// <summary>Which program asks, as the pipe of Windows finds it out.</summary>
    public AgentClient Client { get; set; } = new("ssh · git · Terminal", "Windows", true);
    public IDoor Open(Agent agent, string bridge) => new Door(agent, this);

    public bool IsRaised { get; set; }
    /// <summary>The socket of a real ssh-agent, in the place of the pipe of Windows. Null while none runs.</summary>
    public string? AgentOfWindows { get; set; }

    public async Task<Stream?> WindowsAgent(CancellationToken stop)
    {
        if (AgentOfWindows is null) return null;
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(AgentOfWindows), stop);
        return new NetworkStream(socket, ownsSocket: true);
    }

    // A socket in place of the pipe of Windows. Its name is another one at each start, as there.
    private sealed class Door : IDoor
    {
        private readonly CancellationTokenSource stop = new();
        private readonly Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        private readonly Task running;

        public Door(Agent agent, TestComputer pc)
        {
            Address = Path.Combine(Path.GetTempPath(), "sshm-" + Guid.NewGuid().ToString("N")[..12]);
            socket.Bind(new UnixDomainSocketEndPoint(Address));
            socket.Listen();
            running = Task.Run(async () =>
            {
                while (true)
                {
                    var one = await socket.AcceptAsync(stop.Token);
                    _ = Task.Run(async () => { using var stream = new NetworkStream(one, true); await agent.Serve(stream, pc.Client, stop.Token); });
                }
            });
        }

        public string Address { get; }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            socket.Dispose();
            File.Delete(Address);
            stop.Dispose();
        }
    }

    public List<string> Has { get; } = [];
    /// <summary>Somebody removed them all and installed them again.</summary>
    public int Installed { get; set; }
    public IReadOnlyList<LinuxHere> Linuxes => [.. Has.Select(name => new LinuxHere(name, $"{name} {Installed}"))];
    public ConcurrentQueue<(string Linux, string Script)> Ran { get; } = [];
    public Func<string, byte[], (int, byte[])> Linux { get; set; } = (_, _) => (1, []);
    /// <summary>Every Linux is busy and says nothing.</summary>
    public bool LinuxHangs { get; set; }
    public async Task<(int Code, Secret Said)> InLinux(string name, Secret script, CancellationToken stop)
    {
        byte[] bytes = script.Bytes.ToArray();
        Ran.Enqueue((name, Encoding.UTF8.GetString(bytes)));
        if (LinuxHangs) await Task.Delay(Timeout.Infinite, stop);
        var (code, said) = Linux(name, bytes);
        return (code, new(said));
    }

    /// <summary>Those that run now. Null is all of them.</summary>
    public IReadOnlyList<string>? Running { get; set; }
    public Task<IReadOnlyList<string>> RunningLinuxes(CancellationToken stop) => Task.FromResult(Running ?? [.. Linuxes.Select(one => one.Name)]);
    public ConcurrentQueue<(string Linux, string Script)> Held { get; } = [];
    public void Hold(string name, string script) => Held.Enqueue((name, script));

    public async Task<string> AskSsh(IReadOnlyList<string> words, CancellationToken stop)
    {
        var start = new ProcessStartInfo(Ssh!, words) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        using var run = Process.Start(start)!;
        run.StandardInput.Close();
        Task<string> said = run.StandardOutput.ReadToEndAsync(stop), more = run.StandardError.ReadToEndAsync(stop);
        await run.WaitForExitAsync(stop);
        return await more + await said;
    }

    public async Task<(int Code, string Said)> AskGit(string folder, IReadOnlyList<string> words, CancellationToken stop)
    {
        var start = new ProcessStartInfo(Git!, words) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = folder };
        using var run = Process.Start(start)!;
        run.StandardInput.Close();
        Task<string> said = run.StandardOutput.ReadToEndAsync(stop), more = run.StandardError.ReadToEndAsync(stop);
        try { await run.WaitForExitAsync(stop); }
        catch (OperationCanceledException) { run.Kill(true); throw; }
        return (run.ExitCode, await said + await more);
    }

    public bool Starts { get; private set; }
    public bool Waits { get; private set; }
    public void StartWithWindows(bool starts, bool waits = false) => (Starts, Waits) = (starts, starts && waits);
    public (string Name, DriveKind Kind) AppDrive { get; set; } = ("C:", DriveKind.Fixed);
    public ConcurrentQueue<string> Browsed { get; } = [];
    public void Browse(string address) => Browsed.Enqueue(address);
    public string GitHubNumber { get; set; } = GitHubSignIn.Registered;
    public HttpMessageHandler? Web { get; set; }
    public ConcurrentQueue<string[]> Terminals { get; } = [];
    public void Terminal(IReadOnlyList<string> words) => Terminals.Enqueue([.. words]);

    public bool IsLocked { get; set; }
    public TimeSpan Alone { get; set; }
    public event Action? Locked;
    public void LockWindows() => Locked?.Invoke();
    public string Stick => Path.Combine(folder, "stick");
    public string? Away(string path) => GoesAway(path) && !Directory.Exists(Stick) ? "E:" : null;
    public bool GoesAway(string path) => path.StartsWith(Stick, StringComparison.Ordinal);

    // ---- What a person does in a terminal

    public (int Code, string Said) Run(string program, string where, params string[] words)
    {
        var start = new ProcessStartInfo(program, words) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = Directory.CreateDirectory(where).FullName };
        using var run = Process.Start(start)!;
        run.StandardInput.Close();
        var wrong = run.StandardError.ReadToEndAsync();
        string said = run.StandardOutput.ReadToEnd();
        if (!run.WaitForExit(TimeSpan.FromSeconds(30))) { run.Kill(true); return (-1, "It took too long. " + said); }
        return (run.ExitCode, said + wrong.Result);
    }
}

/// <summary>The person in front of the PC. Without an answer they say no, as somebody does who isn't there.</summary>
internal sealed class TestPerson : IQuestions
{
    public ConcurrentQueue<string> Asked { get; } = [];
    public Func<Task>? WhenLocked { get; set; }
    /// <summary>The question for the password stands there until this is over or the desk takes it away.</summary>
    public Func<CancellationToken, Task>? Looks { get; set; }
    public (string Text, bool Keep)? Phrase { get; set; }
    /// <summary>The person looks at the question for a passphrase and types nothing, until this is over.</summary>
    public TaskCompletionSource? Hesitates { get; set; }
    public Allowed MaySign { get; set; }
    public Allowed MayUse { get; set; }

    public async Task Locked(Asker asker, string where, string key, CancellationToken stop)
    {
        Asked.Enqueue($"locked: {asker.Words}, {where}, {key}");
        if (Looks is not null) await Looks(stop);
        if (WhenLocked is not null) await WhenLocked();
    }

    public Func<string, Task>? WhenKeyLocked { get; set; }

    public async Task LockedKey(Asker asker, string where, string key, string id, CancellationToken stop)
    {
        Asked.Enqueue($"locked key: {asker.Words}, {where}, {key}");
        if (Looks is not null) await Looks(stop);
        if (WhenKeyLocked is not null) await WhenKeyLocked(id);
    }

    public async Task Passphrase(Asker asker, string? where, string key, Func<Secret, bool, Task<bool>> isRight, CancellationToken stop)
    {
        Asked.Enqueue($"passphrase: {asker.Words}, {where}, {key}");
        if (Hesitates is { } until) await until.Task.WaitAsync(stop);
        if (Phrase is not { } typed) return;
        using var secret = Secret.FromText(typed.Text);
        await isRight(secret, typed.Keep);
    }

    public Task<Allowed> Use(Asker asker, string where, string proof, string key, WhyAsked why, bool mayStay, CancellationToken stop)
    {
        Asked.Enqueue($"use: {asker.Words}, {where}, {key}, {why}, {mayStay}");
        return Task.FromResult(MayUse);
    }

    public Task<Allowed> Sign(Asker asker, string key, string person, WhyAsked why, CancellationToken stop)
    {
        Asked.Enqueue($"sign: {asker.Words}, {key}, {person}");
        return Task.FromResult(MaySign);
    }

    public void NoKey(Asker asker, GitSite site) => Asked.Enqueue($"no key: {asker.Words}, {site.Name}");
}

/// <summary>A server that only this PC can reach: the real sshd, with keys, accounts and folders that exist only for one test.</summary>
internal sealed class TestServer : IDisposable
{
    private const string Sshd = "/usr/sbin/sshd";
    private readonly Process process;
    private readonly StringBuilder log = new();
    private readonly string folder;

    /// <param name="login">The only account. Its number is that of whoever runs the test, and its home folder is a temporary one.</param>
    /// <param name="greeting">What it says to somebody who wants a terminal, as the sites for Git do. Null gives a real shell.</param>
    public TestServer(string folder, string login, string? greeting = null, PrivateKey? host = null, int port = 0)
    {
        Assert.SkipUnless(File.Exists(Sshd), "There is no sshd here.");
        this.folder = Directory.CreateDirectory(folder).FullName;
        Directory.CreateDirectory(Path.Combine(Home, ".ssh"));
        if (port == 0)
        {
            using var free = new TcpListener(System.Net.IPAddress.Loopback, 0);
            free.Start();
            port = ((System.Net.IPEndPoint)free.LocalEndpoint).Port;
        }
        Port = port;
        Host = host ?? PrivateKey.NewEd25519();
        using (var file = KeyFile.Write(Host, "", null)) File.WriteAllBytes(Path.Combine(folder, "host"), file.Bytes.ToArray());
        File.SetUnixFileMode(Path.Combine(folder, "host"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        string shell = Path.Combine(folder, "shell");
        File.WriteAllText(shell, "#!/bin/sh\nif [ \"$1\" = -c ]; then exec /bin/sh -c \"$2\"; fi\n" + (greeting is null ? "exec /bin/sh\n" : $"echo \"{greeting}\"\n"));
        File.SetUnixFileMode(shell, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(folder, "passwd"), $"root:x:0:0::/root:/bin/sh\n{login}:x:1000:1000::{Home}:{shell}\nsshd:x:100:65534::/run/sshd:/usr/sbin/nologin\n");
        File.WriteAllText(Path.Combine(folder, "settings"), $"ListenAddress 127.0.0.1\nPort {Port}\nPidFile none\nUsePAM no\nStrictModes no\nPasswordAuthentication no\nKbdInteractiveAuthentication no\nHostKey {folder}/host\nAuthorizedKeysFile {Listed}\nMaxAuthTries 6\nLogLevel VERBOSE\n" + (Punishes ? "PerSourcePenalties no\n" : ""));
        // Two spaces, one in the other: the outer one may lay the list of accounts over the real one, the inner one has the number of an ordinary account again.
        process = Process.Start(new ProcessStartInfo("unshare", ["-rm", "sh", "-c", "mount --bind \"$0/passwd\" /etc/passwd && exec unshare -U --map-user=1000 --map-group=1000 " + Sshd + " -D -e -f \"$0/settings\"", this.folder]) { RedirectStandardError = true, RedirectStandardInput = true })!;
        process.ErrorDataReceived += (_, line) => { lock (log) log.AppendLine(line.Data); };
        process.BeginErrorReadLine();
        for (int i = 0; i < 100; i++)
        {
            try { using var client = new TcpClient("127.0.0.1", Port); return; }
            catch (SocketException) { Thread.Sleep(50); }
        }
        throw new InvalidOperationException(Log);
    }

    // From 9.8 on it makes somebody wait who came and left without a login. A test does that often.
    private static readonly bool Punishes = SaysVersion() is { } version && version >= new Version(9, 8);
    private static Version? SaysVersion()
    {
        using var run = Process.Start(new ProcessStartInfo("ssh", ["-V"]) { RedirectStandardError = true })!;
        string said = run.StandardError.ReadToEnd();
        return System.Text.RegularExpressions.Regex.Match(said, @"OpenSSH_(\d+\.\d+)") is { Success: true } found ? Version.Parse(found.Groups[1].Value) : null;
    }

    public int Port { get; }
    public PrivateKey Host { get; }
    public string Home => Path.Combine(folder, "home");
    private string Listed => Path.Combine(Home, ".ssh", "authorized_keys");
    public string Log { get { lock (log) return log.ToString(); } }
    public void Let(params string[] lines) => File.WriteAllLines(Listed, lines);

    private bool isGone;

    public void Dispose()
    {
        if (isGone) return;
        isGone = true;
        if (!process.HasExited) { process.Kill(true); process.WaitForExit(); }
        process.Dispose();
    }
}
