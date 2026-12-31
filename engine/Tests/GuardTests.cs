using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>The command line as a program of its own, while it holds an open vault. The other programs of the account stay out, and it always cleans up.</summary>
public sealed partial class GuardTests : Samples
{
    private const string Before = "Host *\n  ServerAliveInterval 30\n";
    private readonly string ssh;
    private readonly StringBuilder said = new();
    /// <summary>Each program, and its two streams. In Windows the guarded one is a second program that writes into the same streams, so they end only when both have ended.</summary>
    private readonly List<(Process Own, CountdownEvent Open)> started = [];

    public GuardTests()
    {
        ssh = Directory.CreateDirectory(File("ssh")).FullName;
        IO.WriteAllText(Path.Combine(ssh, "config"), Before);
        Create(VaultPath).Dispose();
    }

    /// <summary>The start is refused for a moment, or for good.</summary>
    [Fact]
    public void A_refused_start_is_tried_again_and_then_named()
    {
        int tries = 0;
        Assert.Equal("started", ProcessGuard.Patiently(() => ++tries < 4 ? throw new System.ComponentModel.Win32Exception(731) : "started", 1));
        Assert.Equal(4, tries);
        tries = 0;
        var problem = Assert.Throws<Problem>(() => ProcessGuard.Patiently<string>(() => { tries++; throw new System.ComponentModel.Win32Exception(5); }, 1));
        Assert.Equal((Reason.CannotStart, "5", 10), (problem.Reason, problem.Detail, tries));
        // Any other fault is no reason to start a second time.
        tries = 0;
        Assert.Throws<InvalidOperationException>(() => ProcessGuard.Patiently<string>(() => { tries++; throw new InvalidOperationException(); }, 1));
        Assert.Equal(1, tries);
    }

    private string Config => IO.ReadAllText(Path.Combine(ssh, "config"));

    /// <summary>Start to serve and wait until the vault is open. A program that finds its environment already clean doesn't start itself again.</summary>
    private Process Serve(bool isClean = false, string? setting = null)
    {
        var program = Start(isClean, setting);
        Wait(() => Said.Contains("Ready."), "the program is ready");
        Assert.NotEqual(Before, Config);
        return program;
    }

    private Process Start(bool isClean = false, string? setting = null)
    {
        var start = Sshm("serve", VaultPath);
        (start.RedirectStandardInput, start.RedirectStandardOutput, start.RedirectStandardError, start.CreateNoWindow) = (true, true, true, true);
        if (isClean)
        {
            foreach (string name in start.Environment.Keys.Where(name => name.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase)).ToArray()) start.Environment.Remove(name);
            start.Environment["DOTNET_EnableDiagnostics"] = "0";
        }
        if (setting is not null) start.Environment["DOTNET_STARTUP_HOOKS"] = setting;
        start.Environment["SSHM_SSH_FOLDER"] = ssh;
        var program = Process.Start(start)!;
        // A handle of its own, because the test closes the one that it gets.
        var open = new CountdownEvent(2);
        started.Add((Process.GetProcessById(program.Id), open));
        void Hear(string? line)
        {
            if (line is null) { open.Signal(); return; }
            lock (said) said.AppendLine(line);
        }
        program.OutputDataReceived += (_, line) => Hear(line.Data);
        program.ErrorDataReceived += (_, line) => Hear(line.Data);
        program.BeginOutputReadLine();
        program.BeginErrorReadLine();
        program.StandardInput.WriteLine(Words);
        return program;
    }

    private string Said { get { lock (said) return said.ToString(); } }

    private void Wait(Func<bool> until, string what, int seconds = 30)
    {
        var limit = Stopwatch.StartNew();
        while (!until()) { Assert.True(limit.Elapsed.TotalSeconds < seconds, $"Not in {seconds} seconds: {what}. It said: {Said}"); Thread.Sleep(20); }
    }

    /// <summary>A test that fails halfway leaves nothing running.</summary>
    protected override void End()
    {
        foreach (var (program, open) in started)
            using (program)
            {
                if (!program.HasExited)
                {
                    program.Kill(true);
                    program.WaitForExit();
                }
                // The second one takes its files back before it ends. The folder goes only after that.
                if (open.Wait(TimeSpan.FromSeconds(10))) open.Dispose();
            }
    }

    /// <summary>The program was ended from outside. The configuration is read when the second one has ended too, because Windows refuses a file while it is being replaced.</summary>
    private void Ended(Process program)
    {
        Assert.True(program.WaitForExit(10000));
        var open = started.Single(one => one.Own.Id == program.Id).Open;
        Wait(() => open.IsSet, "nothing of the program runs any more", 10);
        Assert.Equal(Before, Config);
    }

    /// <summary>End it as the system does it at sign-out, or on Windows as the Task Manager does it.</summary>
    private static void End(Process program)
    {
        if (OperatingSystem.IsWindows()) program.Kill();
        else Assert.Equal(0, Kill(program.Id, 15));
    }

    private static bool HasDoor(int id) => OperatingSystem.IsWindows()
        ? Directory.GetFiles(@"\\.\pipe\").Any(pipe => Path.GetFileName(pipe) == $"dotnet-diagnostic-{id}")
        : Directory.GetFiles(Path.GetTempPath(), $"dotnet-diagnostic-{id}-*").Length > 0;

    [Fact]
    public void No_other_program_reads_the_memory_or_changes_that()
    {
        using var program = Serve(isClean: true);
        Assert.False(HasDoor(program.Id));
        if (OperatingSystem.IsWindows())
        {
            // An administrator with the right for debuggers gets in everywhere, and PowerShell and the computers of GitHub switch it on for all that they start. The promise is about programs without it.
            Process.LeaveDebugMode();
            // To read, to write, to start a thread, to copy its handles, everything a debugger wants, and to give itself these rights.
            foreach (uint right in new uint[] { 0x10, 0x20, 0x8, 0x2, 0x40, 0x400, 0x200, 0x1FFFFF, 0x40000, 0x80000 }) Assert.False(CanOpen(program.Id, right), $"right 0x{right:x}");
            Assert.True(CanOpen(program.Id, 0x1000));
        }
        else
        {
            Assert.SkipWhen(Environment.UserName == "root", "root reads everything.");
            Assert.Throws<UnauthorizedAccessException>(() => IO.OpenRead($"/proc/{program.Id}/mem").Dispose());
            Assert.Throws<UnauthorizedAccessException>(() => IO.OpenRead($"/proc/{program.Id}/environ").Dispose());
        }
        End(program);
        Assert.True(program.WaitForExit(10000));
    }

    [Fact]
    public void The_door_for_debuggers_is_closed_however_the_program_was_started()
    {
        // Somebody else's code, which .NET would load into the program before its first line.
        using var program = Serve(setting: Path.Combine(AppContext.BaseDirectory, "SshManager.Core.dll"));
        int[] all = OperatingSystem.IsWindows() ? [.. Process.GetProcessesByName("sshm").Where(one => one.StartTime >= program.StartTime).Select(one => one.Id)] : [program.Id];
        Assert.Contains(all, id => !HasDoor(id));
        if (!OperatingSystem.IsWindows()) Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"*-{program.Id}-*"));
        End(program);
        Ended(program);
    }

    [Fact]
    public void Serving_goes_on_without_the_vault_file_and_ends_with_a_reason_when_its_password_was_changed()
    {
        using var program = Serve();
        byte[] whole = IO.ReadAllBytes(VaultPath);
        IO.Delete(VaultPath);
        Wait(() => Said.Contains("not there any more"), "it says that the vault is gone");
        Assert.NotEqual(Before, Config);
        IO.WriteAllBytes(VaultPath, whole);
        Wait(() => Said.Contains("there again"), "it says that the vault is back");
        using (var other = Open(VaultPath))
        using (Secret now = Password(), next = Password("another long sentence")) other.ChangePassword(now, next, false, Cheap);
        Assert.True(program.WaitForExit(20000), Said);
        program.WaitForExit();
        Assert.Equal(1, program.ExitCode);
        Assert.Equal(Before, Config);
    }

    [Fact]
    public void Two_never_serve_the_same_account_and_none_takes_away_what_another_wrote()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("A program ends there without a word to it. That is tried in the test computer."); return; }
        string told = Path.Combine(ssh, SshConfigWriter.Folder, "agent");
        using var program = Serve();
        string first = IO.ReadAllText(told), config = Config;
        lock (said) said.Clear();
        using (var second = Start())
        {
            Assert.True(second.WaitForExit(20000), Said);
            second.WaitForExit();
            Assert.Equal(1, second.ExitCode);
        }
        Assert.Contains("already", Said);
        Assert.Equal((first, config), (IO.ReadAllText(told), Config));
        Assert.False(program.HasExited);

        // The window starts meanwhile and writes its own address. Then it is the one that ssh asks.
        IO.WriteAllText(told, "//./pipe/of-the-window\n");
        Assert.True(program.WaitForExit(20000), Said);
        program.WaitForExit();
        Assert.Contains("Another program serves ssh now", Said);
        Assert.Equal((0, "//./pipe/of-the-window\n", config), (program.ExitCode, IO.ReadAllText(told), Config));

        // What a program left that ended without cleaning up is in nobody's way.
        lock (said) said.Clear();
        using var next = Serve();
        End(next);
        Ended(next);
    }

    private static bool CanOpen(int id, uint right)
    {
        nint handle = OpenProcess(right, false, (uint)id);
        if (handle != 0) CloseHandle(handle);
        return handle != 0;
    }

    [LibraryImport("libc", EntryPoint = "kill"), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)] private static partial int Kill(int id, int signal);
    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial nint OpenProcess(uint rights, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);
    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
}
