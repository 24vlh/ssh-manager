using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace SshManager.CommandLine;

/// <summary>The agent with questions in the console.</summary>
internal sealed class Serving(Vault vault, string? gitKey) : IAgentOwner, IDisposable
{
    private readonly SemaphoreSlim one = new(1);

    public AgentView View => AgentView.Of(vault.Entries, gitKey is null ? [] : [gitKey]);
    public Vault? Vault => vault;
    public bool IsPaused => false;
    public void Dispose() => one.Dispose();

    // The vault is open as long as this program runs.
    public Task<bool> Unlock(Judgement what, AgentClient client, CancellationToken stop) => Task.FromResult(false);

    public async Task<AgentAnswer> Ask(Judgement what, AgentClient client, CancellationToken stop)
    {
        await one.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            bool longer = what.IsGit || what.CanBeAllowedUntilLocked;
            Console.WriteLine($"\n{Words.Of(client)} wants to use {what.Key!.Name}: {Words.Of(what.Reason)}.");
            if (what.Login.Length > 0) Console.WriteLine($"Login {what.Login}{(what.Server is { } server ? " on " + server.Name : what.Host is { } host ? $" on a server with the key {host.Fingerprint}" : "")}{(what.From is { } from ? ", handed on by " + from.Name : "")}");
            Console.Write(longer ? "Allow? o = once, u = until this program ends, anything else = no: " : "Allow once? o = once, anything else = no: ");
            string answer = (await Keyboard.Line(stop).ConfigureAwait(false)).Trim().ToLowerInvariant();
            return answer switch { "o" => AgentAnswer.Once, "u" when longer => AgentAnswer.UntilLocked, _ => AgentAnswer.Deny };
        }
        finally { one.Release(); }
    }

    public async Task<Secret?> AskPassphrase(Judgement what, AgentClient client, bool wasWrong, CancellationToken stop)
    {
        await one.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if (wasWrong) Console.Error.WriteLine(Words.Of(new Problem(Reason.WrongPassphrase)));
            var typed = Keyboard.Secret($"Passphrase of {what.Key!.Name}, or nothing");
            if (typed.Length > 0) return typed;
            typed.Dispose();
            return null;
        }
        finally { one.Release(); }
    }

    public void Used(AgentUse use) =>
        Console.WriteLine($"{use.At.LocalDateTime:HH:mm:ss}  {(use.WasSigned ? "used" : "refused")}  {use.What.Key?.Name}  {(use.What.IsGit ? "Git" : use.What.Server?.Name ?? use.What.Host?.Fingerprint)}  {Words.Of(use.Client)}  {Words.Of(use.What.Reason)}");

    public void Missed(NoKeyFits what) =>
        Console.WriteLine($"{what.At.LocalDateTime:HH:mm:ss}  no key fits  {GitSites.Of(what.Host)?.Name ?? View.Servers.FirstOrDefault(server => server.HostKeys.Contains(what.Host))?.Name ?? what.Host.Fingerprint}  {Words.Of(what.Client)}  It took none of the {what.Shown} keys.");

    public static async Task<int> Run(Vault vault, string? git, string ssh)
    {
        using (vault)
        {
            using var stop = new CancellationTokenSource();
            using var done = new ManualResetEventSlim();
            // Ctrl+C, a closed console window and signing out all end here, so the configuration is always taken back. When a window closes, Windows ends the
            // program as soon as this returns, or after five seconds.
            void End(PosixSignalContext signal) { signal.Cancel = true; stop.Cancel(); done.Wait(TimeSpan.FromSeconds(4)); }
            using PosixSignalRegistration one = PosixSignalRegistration.Create(PosixSignal.SIGINT, End), two = PosixSignalRegistration.Create(PosixSignal.SIGTERM, End), three = PosixSignalRegistration.Create(PosixSignal.SIGHUP, End);
            using var serving = new Serving(vault, git is null ? null : Program.FindKey(vault, git).Id);
            var agent = new Agent(serving);
            Directory.CreateDirectory(ssh);
            if (await Answers(new SshSetup(ssh, "").Told).ConfigureAwait(false))
            {
                // Two of them would write the same files, and the first that ends would take ssh away from the other.
                Console.Error.WriteLine(Words.SomebodyServes);
                done.Set();
                return 1;
            }
            try { await Serve(vault, agent, ssh, stop).ConfigureAwait(false); }
            finally { agent.Forget(); done.Set(); }
        }
        return 0;
    }

    /// <summary>A program still listens at this address. What a program left that ended without cleaning up doesn't count.</summary>
    private static async Task<bool> Answers(string address)
    {
        if (address.Length == 0) return false;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                const string start = "//./pipe/";
                if (!address.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return false;
                await using var pipe = new NamedPipeClientStream(".", address[start.Length..], PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
                await pipe.ConnectAsync(1000).ConfigureAwait(false);
                return true;
            }
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(address)).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (error is TimeoutException or IOException or SocketException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private static async Task Serve(Vault vault, Agent agent, string ssh, CancellationTokenSource stop)
    {
        if (OperatingSystem.IsWindows())
        {
            _ = ProcessGuard.StarterEnded(stop.Token).ContinueWith(_ => stop.Cancel(), stop.Token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            await using var pipe = new AgentPipe(agent, AgentPipe.NewName());
            pipe.Start();
            await Until(vault, new SshSetup(ssh, pipe.Address), stop.Token).ConfigureAwait(false);
        }
        else
        {
            string path = Path.Combine(ssh, "ssh-manager.sock");
            File.Delete(path);
            using var door = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            door.Bind(new UnixDomainSocketEndPoint(path));
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            door.Listen();
            // Nobody checks here which program it is, so the agent asks before every login.
            var someone = new AgentClient("", "Linux", false);
            var accept = Task.Run(async () => { try { while (true) _ = agent.Serve(new NetworkStream(await door.AcceptAsync(stop.Token).ConfigureAwait(false), true), someone, stop.Token); } catch (OperationCanceledException) { } });
            try { await Until(vault, new SshSetup(ssh, path), stop.Token).ConfigureAwait(false); }
            finally
            {
                await stop.CancelAsync().ConfigureAwait(false);
                await accept.ConfigureAwait(false);
                File.Delete(path);
            }
        }
    }

    private static async Task Until(Vault vault, SshSetup setup, CancellationToken stop)
    {
        setup.TurnOn(vault.Entries);
        string ours = setup.Told;
        vault.Changed += () => setup.Update(vault.Entries);
        Console.WriteLine($"Ready. Servers in the vault: {vault.Entries.Count(entry => entry.Current.Server is not null)}. ssh can use them until you press Ctrl+C.");
        try
        {
            for (var before = OnDrive.Same; ;)
            {
                // Another PC may have saved something. If it chose a new password, serving ends here with that reason.
                await Task.Delay(TimeSpan.FromSeconds(5), stop).ConfigureAwait(false);
                var now = vault.Refresh();
                now = now == OnDrive.Changed ? OnDrive.Same : now;
                if (now != before) Console.Error.WriteLine(Words.Of(now));
                before = now;
                if (setup.Told == ours) continue;
                Console.Error.WriteLine(Words.SomebodyTookOver);
                return;
            }
        }
        catch (OperationCanceledException) { }
        // Whatever another program wrote meanwhile is its own.
        finally { if (setup.Told == ours) setup.TurnOff(); }
    }
}
