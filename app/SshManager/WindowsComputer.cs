using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Jsy.Desktop;
using Microsoft.Win32;

namespace SshManager.Window;

/// <summary>This PC, with the account that runs the program.</summary>
public sealed partial class WindowsComputer : IComputer, IDisposable
{
    /// <summary>With this word Windows starts the program at the sign-in.</summary>
    public const string AtSignIn = "-signin";
    /// <summary>With this word ssh-link starts it, because a program needs a key.</summary>
    public const string WhenNeeded = "-needed";
    public string? Program => Environment.ProcessPath;
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Lxss = @"Software\Microsoft\Windows\CurrentVersion\Lxss", Us = "SSH Manager";
    private static readonly string Person = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), System32 = Environment.SystemDirectory;

    /// <param name="dataFolder">Where the program keeps what belongs to this PC.</param>
    public WindowsComputer(string dataFolder)
    {
        DataFolder = dataFolder;
        SystemEvents.SessionSwitch += Switched;
        SystemEvents.PowerModeChanged += Sleeps;
    }

    public string Name => Environment.MachineName;
    public string User => Environment.UserName;
    public string SshFolder { get; } = Path.Combine(Person, ".ssh");
    public string DataFolder { get; }
    public string VaultFolder => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    public string? Ssh => There(Path.Combine(System32, "OpenSSH", "ssh.exe"));
    public string? Link => There(Path.Combine(AppData.AppFolder, "ssh-link.exe"));

    /// <summary>Git writes its folder down when it is installed. Otherwise the one counts that a terminal finds.</summary>
    public string? Git => There(Installed(Registry.CurrentUser)) ?? There(Installed(Registry.LocalMachine))
        ?? (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Path.IsPathFullyQualified).Select(folder => There(Path.Combine(folder, "git.exe"))).FirstOrDefault(path => path is not null);

    private static string? Installed(RegistryKey root)
    {
        using var key = root.OpenSubKey(@"SOFTWARE\GitForWindows");
        return key?.GetValue("InstallPath") is string folder ? Path.Combine(folder, "cmd", "git.exe") : null;
    }

    private static string? There(string? path) => File.Exists(path) ? path : null;

    // ---- The way of other programs to the agent

    public IDoor Open(Agent agent, string bridge)
    {
        // The name is random. Should another program hold it all the same, the next one is free.
        for (int again = 0; ; again++)
        {
            var pipe = new AgentPipe(agent, AgentPipe.NewName()) { Bridge = bridge };
            try
            {
                pipe.Start();
                return new Door(pipe);
            }
            catch (Problem problem) when (problem.Reason == Reason.InUse && again < 3) { }
        }
    }

    private sealed class Door(AgentPipe pipe) : IDoor
    {
        public string Address => pipe.Address;
        public ValueTask DisposeAsync() => pipe.DisposeAsync();
    }

    // ---- Linux

    public IReadOnlyList<LinuxHere> Linuxes
    {
        get
        {
            using var all = Registry.CurrentUser.OpenSubKey(Lxss);
            if (all is null) return [];
            var found = new List<LinuxHere>();
            foreach (string id in all.GetSubKeyNames().Where(id => id.StartsWith('{')))
            {
                using var one = all.OpenSubKey(id);
                // Docker keeps its own machinery there, in which nobody works.
                if (one?.GetValue("DistributionName") is string name && !name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase)) found.Add(new(name, id));
            }
            return [.. found.OrderBy(one => one.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
    }

    /// <summary>More than this no Linux says about its keys.</summary>
    private const int MostSaid = 64 * 1024 * 1024;

    public async Task<(int Code, Secret Said)> InLinux(string name, Secret script, CancellationToken stop)
    {
        var (login, linux) = LinuxName.Parts(name);
        var start = new ProcessStartInfo(Path.Combine(System32, "wsl.exe"), ["-d", linux, .. login.Length == 0 ? Array.Empty<string>() : ["-u", login], "--exec", "/bin/sh"])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        // Its own messages would come with two bytes for each letter.
        start.Environment["WSL_UTF8"] = "1";
        using var run = Process.Start(start) ?? throw new Problem(Reason.CannotRead, name);
        try
        {
            var said = Secret.ReadAll(run.StandardOutput.BaseStream, MostSaid, stop);
            var wrong = run.StandardError.ReadToEndAsync(stop);
            try
            {
                await run.StandardInput.BaseStream.WriteAsync(script.Memory, stop).ConfigureAwait(false);
                run.StandardInput.Close();
            }
            // It ended before it had read everything. Its answer says why.
            catch (IOException) { }
            await run.WaitForExitAsync(stop).ConfigureAwait(false);
            await wrong.ConfigureAwait(false);
            return (run.ExitCode, await said.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // This ends our way into the Linux, and not the Linux.
            run.Kill();
            throw;
        }
    }

    public async Task<IReadOnlyList<string>> RunningLinuxes(CancellationToken stop)
    {
        string program = Path.Combine(System32, "wsl.exe");
        if (!File.Exists(program)) return [];
        var (_, said) = await Ask(program, System32, ["--list", "--running", "--quiet"], stop).ConfigureAwait(false);
        return said.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    public void Hold(string name, string script)
    {
        var (login, linux) = LinuxName.Parts(name);
        var start = new ProcessStartInfo(Path.Combine(System32, "wsl.exe"), ["-d", linux, .. login.Length == 0 ? Array.Empty<string>() : ["-u", login], "--cd", "~", "--exec", "/bin/sh", script]) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = System32 };
        using var _ = Process.Start(start);
    }

    public async Task<string> AskSsh(IReadOnlyList<string> words, CancellationToken stop) => (await Ask(Ssh ?? throw new Problem(Reason.Missing, Sentences.SshOfWindows), Person, words, stop).ConfigureAwait(false)).Said;

    public Task<(int Code, string Said)> AskGit(string folder, IReadOnlyList<string> words, CancellationToken stop) => Ask(Git ?? throw new Problem(Reason.Missing, "Git"), folder, words, stop);

    private static async Task<(int Code, string Said)> Ask(string program, string folder, IReadOnlyList<string> words, CancellationToken stop)
    {
        var start = new ProcessStartInfo(program, words)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = folder,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        // Nobody sees a question that Git would ask in a terminal.
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var run = Process.Start(start) ?? throw new Problem(Reason.CannotRead, Path.GetFileName(program));
        try
        {
            run.StandardInput.Close();
            Task<string> said = run.StandardOutput.ReadToEndAsync(stop), more = run.StandardError.ReadToEndAsync(stop);
            await run.WaitForExitAsync(stop).ConfigureAwait(false);
            return (run.ExitCode, await said.ConfigureAwait(false) + await more.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            run.Kill(true);
            throw;
        }
    }

    // ---- What the person sees

    public void StartWithWindows(bool starts)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (starts) key.SetValue(Us, $"\"{Environment.ProcessPath}\" {AtSignIn}");
            else key.DeleteValue(Us, false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or IOException) { throw new Problem(Reason.CannotWrite, Sentences.StartList, error); }
    }

    public void Browse(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps) throw new Problem(Reason.NameNotAllowed, "address");
        Begin(new(page.AbsoluteUri) { UseShellExecute = true });
    }

    /// <summary>The terminal stays open after the end of ssh, so that its last words can be read.</summary>
    public void Terminal(IReadOnlyList<string> words)
    {
        if (Ssh is not { } ssh) throw new Problem(Reason.Missing, Sentences.SshOfWindows);
        // cmd takes the outer quotes away and leaves the rest as it is. A quote or a percent sign inside would change the line, and no name or path of ours needs one.
        if (words.Any(word => word.AsSpan().ContainsAny("\"%\r\n"))) throw new Problem(Reason.NameNotAllowed, "path");
        Begin(new(Path.Combine(System32, "cmd.exe")) { Arguments = $"/k \"\"{ssh}\" {string.Join(' ', words.Select(word => $"\"{word}\""))}\"", UseShellExecute = true, WorkingDirectory = Person });
    }

    private static void Begin(ProcessStartInfo what)
    {
        try { Process.Start(what)?.Dispose(); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException) { throw new Problem(Reason.CannotRead, Sentences.ItsProgram, error); }
    }

    // ---- Is anybody there

    public bool IsLocked { get; private set; }
    public event Action? Locked;

    private void Switched(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            // Another account at the same screen, or a connection from far away that ended: nobody sits here any more.
            case SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect:
                IsLocked = true;
                Locked?.Invoke();
                break;
            case SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect or SessionSwitchReason.SessionLogon: IsLocked = false; break;
        }
    }

    // Not every PC asks for the password of Windows when it wakes up.
    private void Sleeps(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Locked?.Invoke();
    }

    public TimeSpan Alone
    {
        get
        {
            var last = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            // Both numbers begin again after 49 days, and their difference stays right.
            return GetLastInputInfo(ref last) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - last.At)) : TimeSpan.Zero;
        }
    }

    public bool IsRaised { get; } = IsRaisedNow();

    private static bool IsRaisedNow()
    {
        // 18 asks for the kind of elevation. 2 is a token with all rights beside a smaller one, which the other programs have. Without that split everything runs alike, and nothing is in the way.
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        return GetTokenInformation(me.Token, 18, out int kind, sizeof(int), out _) && kind == 2;
    }

    public async Task<Stream?> WindowsAgent(CancellationToken stop)
    {
        // It may learn who asks, and gets no right to act as this person.
        var pipe = new System.IO.Pipes.NamedPipeClientStream(".", "openssh-ssh-agent", System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(TimeSpan.FromMilliseconds(300), stop);
            return pipe;
        }
        // The service is switched off, as on most PCs, or it lets this account not in.
        catch (Exception error) when (error is TimeoutException or IOException or UnauthorizedAccessException)
        {
            await pipe.DisposeAsync();
            return null;
        }
    }

    public bool GoesAway(string path)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } root && (root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType is DriveType.Removable or DriveType.Network or DriveType.CDRom); }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= Switched;
        SystemEvents.PowerModeChanged -= Sleeps;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size, At;
    }

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInput last);

    [DllImport("advapi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, int what, out int value, int size, out int needed);
}
