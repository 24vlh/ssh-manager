using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SshManager;

/// <summary>What tells one file from every other one, whatever way leads to it: its drive and its number there.</summary>
internal readonly partial record struct FileMark(ulong Drive, ulong Number, ulong More)
{
    private const int IdInfo = 18;

    /// <returns>Null when the file isn't there or its drive has no such numbers. Then only the paths can be compared.</returns>
    public static unsafe FileMark? Of(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            FileMark mark;
            return GetFileInformationByHandleEx(file, IdInfo, &mark, (uint)sizeof(FileMark)) && (mark.Number | mark.More) != 0 ? mark : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, void* info, uint size);
}
