using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace SshManager;

/// <summary>
/// The pipe of the agent. Only programs of this Windows account reach it, not from the network, not from a sandbox. Its name is random, so no other program can
/// wait there first, and it is never the pipe of the agent of Windows.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AgentPipe(Agent agent, string name) : IAsyncDisposable
{
    private const int Most = 32;
    private readonly CancellationTokenSource stop = new();
    private Task running = Task.CompletedTask;

    public static string NewName() => "jsy-ssh-manager-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>The full path of ssh-link, which speaks for a Linux. Any program can start it, as any program can start ssh. It only says from where a request comes.</summary>
    public string? Bridge { get; init; }

    /// <summary>The address for the SSH configuration.</summary>
    public string Address => "//./pipe/" + name;

    /// <summary>Begin to serve. If another program holds the name, this throws, and the caller takes a new name and writes the configuration again.</summary>
    public void Start()
    {
        NamedPipeServerStream first;
        try { first = Open(PipeOptions.FirstPipeInstance); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.InUse, name, error); }
        running = Task.Run(() => Accept(first));
    }

    /// <summary>For tests: called before an instance is opened, so that one can fail.</summary>
    internal Action? Opening { get; init; }

    /// <summary>The next instance. Windows can refuse one for a moment, for example without memory. The keys then stop only for that time, and not until the next start of the app.</summary>
    private async Task<NamedPipeServerStream> OpenNext()
    {
        for (int wait = 50; ; wait = Math.Min(wait * 2, 2_000))
            try { return Open(PipeOptions.None); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { await Task.Delay(wait, stop.Token).ConfigureAwait(false); }
    }

    private async Task Accept(NamedPipeServerStream next)
    {
        try { await AcceptAll(next).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    private async Task AcceptAll(NamedPipeServerStream next)
    {
        using var places = new SemaphoreSlim(Most);
        while (!stop.IsCancellationRequested)
        {
            try { await next.WaitForConnectionAsync(stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            // The other end left again before we answered.
            catch (IOException) { next.Dispose(); next = await OpenNext().ConfigureAwait(false); continue; }
            var connected = next;
            await places.WaitAsync(stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (stop.IsCancellationRequested) break;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var program = ClientProgram.Hold(connected);
                    await agent.Serve(connected, ClientProgram.Of(connected, Bridge) with { Exit = program is null ? null : stop => ClientProgram.EndOf(program, stop) }, stop.Token).ConfigureAwait(false);
                }
                finally { connected.Dispose(); try { places.Release(); } catch (ObjectDisposedException) { } }
            });
            // One instance waits at every moment, so nobody can take the name between two connections.
            next = await OpenNext().ConfigureAwait(false);
        }
        next.Dispose();
    }

    private NamedPipeServerStream Open(PipeOptions options)
    {
        Opening?.Invoke();
        using var account = WindowsIdentity.GetCurrent();
        var rights = new PipeSecurity();
        // The bridge from Linux looks at the owner. Without this it would be the group of the administrators when the app runs as one.
        rights.SetOwner(account.User!);
        rights.SetAccessRuleProtection(true, false);
        rights.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        rights.AddAccessRule(new(account.User!, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | options, 0, 0, rights);
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        stop.Dispose();
    }
}

/// <summary>Which program is at the other end of a pipe, and which one started it.</summary>
[SupportedOSPlatform("windows")]
internal static partial class ClientProgram
{
    /// <summary>From this version on, ssh says when it hands the agent on to a server.</summary>
    internal static readonly Version Tells = new(8, 9);
    private static readonly string[] Shells = ["cmd", "powershell", "pwsh", "bash", "sh", "conhost", "openconsole", "git-remote-https", "ssh-link"];

    public static AgentClient Of(NamedPipeServerStream pipe, string? bridge)
    {
        const string place = "Windows";
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint id) || PathOf(id) is not { } path) return new("", place, false);
        if (path.Equals(bridge, StringComparison.OrdinalIgnoreCase)) return new("", place, false) { IsBridge = true };
        string name = Path.GetFileNameWithoutExtension(path);
        // The one that the person knows is above ssh: Git, an editor, a terminal.
        var names = new List<string> { Name(path) };
        for (uint child = id, steps = 0; steps < 6 && ParentOf(child) is { } parent && PathOf(parent) is { } above; child = parent, steps++)
        {
            string short_ = Path.GetFileNameWithoutExtension(above);
            if (short_.Equals("explorer", StringComparison.OrdinalIgnoreCase)) break;
            if (!Shells.Contains(short_, StringComparer.OrdinalIgnoreCase) && names[^1] != Name(above)) names.Add(Name(above));
        }
        return new(string.Join(" · ", names.Take(3)), place, name.Equals("ssh", StringComparison.OrdinalIgnoreCase) && IsProtected(path) && VersionOf(path) >= Tells) { Folder = FolderOf(id) };
    }

    /// <summary>Keep hold of the program, so that its number stays its own and its end can be read. Null when it is gone already or belongs to an administrator.</summary>
    public static Process? Hold(NamedPipeServerStream pipe) => GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint id) ? Hold(id) : null;

    internal static Process? Hold(uint id)
    {
        Process? program = null;
        try
        {
            program = Process.GetProcessById((int)id);
            _ = program.SafeHandle;
            return program;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            program?.Dispose();
            return null;
        }
    }

    /// <summary>With which number it ended. It closes the pipe a moment before that. Null when it goes on, as ssh does after a login.</summary>
    internal static async Task<int?> EndOf(Process program, CancellationToken stop)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await program.WaitForExitAsync(patience.Token).ConfigureAwait(false);
            return program.ExitCode;
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>
    /// The folder in which a program works now. Windows has no function for this, so it is read from the memory of the program, at places that have been the same in every
    /// 64-bit Windows. The text comes from that program, so it is checked like anything that a stranger says. Empty when it can't be read, as with a program of an administrator.
    /// </summary>
    internal static unsafe string FolderOf(uint id)
    {
        const int most = 1024;
        nint process = OpenProcess(0x1010, false, id);
        if (process == 0) return "";
        try
        {
            nint* info = stackalloc nint[6];
            nint parameters = 0, start = 0;
            ushort bytes = 0;
            bool Read(nint from, void* to, int size) => ReadProcessMemory(process, from, to, size, out nint got) && got == size;
            if (NtQueryInformationProcess(process, 0, info, (uint)(6 * sizeof(nint)), out _) != 0 || info[1] == 0) return "";
            // The block of the process, its parameters, and in them the length and the place of the text.
            if (!Read(info[1] + 0x20, &parameters, sizeof(nint)) || !Read(parameters + 0x38, &bytes, sizeof(ushort)) || !Read(parameters + 0x40, &start, sizeof(nint))) return "";
            if (bytes is 0 or > most * sizeof(char) || bytes % sizeof(char) != 0) return "";
            char* text = stackalloc char[most];
            if (!Read(start, text, bytes)) return "";
            string folder = new(text, 0, bytes / sizeof(char));
            return Path.IsPathFullyQualified(folder) && !folder.Any(char.IsControl) ? Path.TrimEndingDirectorySeparator(folder) : "";
        }
        finally { CloseHandle(process); }
    }

    // Only an administrator can put a program there, so its version can be believed.
    private static bool IsProtected(string path) =>
        new[] { Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles }.Any(folder => path.StartsWith(Environment.GetFolderPath(folder) + @"\OpenSSH\", StringComparison.OrdinalIgnoreCase));

    private static Version VersionOf(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new(info.FileMajorPart, info.FileMinorPart);
    }

    private static string Name(string path)
    {
        string file = Path.GetFileNameWithoutExtension(path);
        if (file.Equals("ssh", StringComparison.OrdinalIgnoreCase) || file.Equals("git", StringComparison.OrdinalIgnoreCase)) return file.ToLowerInvariant();
        string? said = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
        return said is { Length: > 0 and <= 60 } && !said.Any(char.IsControl) ? said : file;
    }

    internal static unsafe string? PathOf(uint id)
    {
        nint process = OpenProcess(0x1000, false, id);
        if (process == 0) return null;
        try
        {
            char* text = stackalloc char[1024];
            uint length = 1024;
            return QueryFullProcessImageNameW(process, 0, text, ref length) ? new string(text, 0, (int)length) : null;
        }
        finally { CloseHandle(process); }
    }

    // Windows uses numbers again. A parent that is younger than its child is another program.
    internal static unsafe uint? ParentOf(uint id)
    {
        nint process = OpenProcess(0x1000, false, id);
        if (process == 0) return null;
        try
        {
            nint* info = stackalloc nint[6];
            if (NtQueryInformationProcess(process, 0, info, (uint)(6 * sizeof(nint)), out _) != 0) return null;
            uint parent = (uint)info[5];
            nint above = OpenProcess(0x1000, false, parent);
            if (above == 0) return null;
            try { return GetProcessTimes(process, out long own, out _, out _, out _) && GetProcessTimes(above, out long older, out _, out _, out _) && older <= own ? parent : null; }
            finally { CloseHandle(above); }
        }
        finally { CloseHandle(process); }
    }

    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetNamedPipeClientProcessId(nint pipe, out uint id);
    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static partial nint OpenProcess(uint rights, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);
    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool QueryFullProcessImageNameW(nint process, uint flags, char* text, ref uint length);
    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProcessTimes(nint process, out long created, out long ended, out long kernel, out long user);
    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool ReadProcessMemory(nint process, nint from, void* to, nint size, out nint read);
    [LibraryImport("ntdll.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static unsafe partial int NtQueryInformationProcess(nint process, int kind, nint* info, uint size, out uint length);
}
