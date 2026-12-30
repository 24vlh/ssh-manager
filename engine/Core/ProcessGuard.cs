using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace SshManager;

/// <summary>
/// Keeps the other programs of the account out of the memory of this one. .NET opens a door for debuggers before the first line of a program runs, and only its
/// environment can close it. So a program that will hold secrets first starts itself again with the door closed.
/// An administrator still gets in, and a program that watches the keyboard still sees a password being typed.
/// </summary>
public static partial class ProcessGuard
{
    private const string Door = "DOTNET_EnableDiagnostics";
    // With these, the starter of a program can load code into it or have its memory written to a file.
    private static readonly string[] Settings = ["DOTNET_", "COMPlus_", "CORECLR_", "COR_"];

    /// <summary>Call this before anything else. Null: go on, this program is guarded now. A number: the guarded one has run and ended with it.
    /// A <see cref="Problem"/>: Windows didn't let the guarded one start.</summary>
    /// <param name="waits">Off for a program with a window. Nobody waits for its end, so the first one ends right after the start of the guarded one.</param>
    public static int? Enter(string[] arguments, bool waits = true)
    {
        if (Closed() is { } environment)
        {
            if (OperatingSystem.IsLinux()) Replace(environment);
            else return Run(arguments, environment, waits);
        }
        if (OperatingSystem.IsWindows()) CloseToOthers();
        else if (OperatingSystem.IsLinux() && Prctl(4 /* PR_SET_DUMPABLE */, 0, 0, 0, 0) != 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
        return null;
    }

    /// <summary>The environment for the guarded program, or null if this program already has it.</summary>
    private static Dictionary<string, string>? Closed()
    {
        var all = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(pair => (string)pair.Key, pair => (string?)pair.Value ?? "");
        var foreign = all.Keys.Where(name => Settings.Any(start => name.StartsWith(start, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (foreign is [Door] && all[Door] == "0") return null;
        foreach (string name in foreign) all.Remove(name);
        all[Door] = "0";
        return all;
    }

    /// <summary>Linux puts the new program in the place of this one, with the same number, console and signals.</summary>
    [SupportedOSPlatform("linux")]
    private static void Replace(Dictionary<string, string> environment)
    {
        // The door of this program has files, and nobody would take them away afterwards.
        foreach (string kind in new[] { "dotnet-diagnostic", "clr-debug-pipe" })
            foreach (string file in Directory.GetFiles(Path.GetTempPath(), $"{kind}-{Environment.ProcessId}-*")) File.Delete(file);
        string[] words = Encoding.UTF8.GetString(File.ReadAllBytes("/proc/self/cmdline")).TrimEnd('\0').Split('\0');
        _ = Execve(Environment.ProcessPath!, [.. words, null], [.. environment.Select(pair => pair.Key + "=" + pair.Value), null]);
        throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>Windows can't do that. The first program waits, so that a console or a script sees one program from start to end.</summary>
    private static int Run(string[] arguments, Dictionary<string, string> environment, bool waits)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!, arguments) { UseShellExecute = false };
        start.Environment.Clear();
        foreach (var (name, value) in environment) start.Environment[name] = value;
        // Ctrl+C reaches both. The second one decides when it is done.
        static void Leave(PosixSignalContext signal) => signal.Cancel = true;
        using PosixSignalRegistration one = PosixSignalRegistration.Create(PosixSignal.SIGINT, Leave), two = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, Leave);
        using var program = Patiently(() => Process.Start(start)!);
        if (!waits) return 0;
        program.WaitForExit();
        return program.ExitCode;
    }

    /// <summary>
    /// Windows can refuse the start of a program for a moment, for example while a virus scanner holds its file. Whoever starts this one never goes on without the guard,
    /// so it waits a little and tries again. A refusal that stays has a reason of its own, and nothing was opened or changed by then.
    /// </summary>
    internal static T Patiently<T>(Func<T> start, int pause = 200)
    {
        for (int left = 9; ; left--)
            try { return start(); }
            catch (Win32Exception refusal)
            {
                if (left == 0) throw new Problem(Reason.CannotStart, refusal.NativeErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture), refusal);
                Thread.Sleep(pause);
            }
    }

    /// <summary>Ends when somebody ends the program that waits for this one. Without such a program it never ends.</summary>
    [SupportedOSPlatform("windows")]
    public static async Task StarterEnded(CancellationToken stop)
    {
        if (ClientProgram.ParentOf((uint)Environment.ProcessId) is { } id && string.Equals(ClientProgram.PathOf(id), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var starter = Process.GetProcessById((int)id);
                await starter.WaitForExitAsync(stop).ConfigureAwait(false);
                return;
            }
            catch (ArgumentException) { return; }
        }
        await Task.Delay(Timeout.Infinite, stop).ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows")]
    private static unsafe void CloseToOthers()
    {
        // See that it runs, wait for its end and end it. Without the line for the owner, the account could give itself the rest back.
        const int seen = 0x1000 /* limited information */ | 0x0001 /* terminate */ | 0x100000 /* synchronize */ | 0x20000 /* read these rights */;
        using var account = WindowsIdentity.GetCurrent();
        var rights = new DiscretionaryAcl(false, false, 3);
        rights.AddAccess(AccessControlType.Allow, new(WellKnownSidType.LocalSystemSid, null), 0x1FFFFF, InheritanceFlags.None, PropagationFlags.None);
        rights.AddAccess(AccessControlType.Allow, account.User!, seen, InheritanceFlags.None, PropagationFlags.None);
        rights.AddAccess(AccessControlType.Allow, new("S-1-3-4"), seen, InheritanceFlags.None, PropagationFlags.None);
        var descriptor = new CommonSecurityDescriptor(false, false, ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected, null, null, null, rights);
        byte[] bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        fixed (byte* at = bytes)
            if (!SetKernelObjectSecurity(-1, 0x80000004 /* these rights only, none inherited */, at)) throw new Win32Exception(Marshal.GetLastPInvokeError());
        // An error report of Windows gets no memory of ours.
        Marshal.ThrowExceptionForHR(WerSetFlags(1 /* no heap */));
    }

    [LibraryImport("libc", EntryPoint = "execve", SetLastError = true, StringMarshalling = StringMarshalling.Utf8), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Execve(string path, string?[] words, string?[] environment);
    [LibraryImport("libc", EntryPoint = "prctl", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Prctl(int option, nuint two, nuint three, nuint four, nuint five);
    [LibraryImport("advapi32.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetKernelObjectSecurity(nint handle, uint what, byte* descriptor);
    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int WerSetFlags(uint flags);
}
