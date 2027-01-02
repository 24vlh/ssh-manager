using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;

namespace SshManager;

/// <summary>
/// Puts a written file in the place of another one. A program that lets others delete what it reads gets the old file or the new one, always. File.Replace can't do that in Windows: it
/// takes the old file away first. The ssh of Windows doesn't let others delete. Windows can still refuse it for about a third of a millisecond, until the renamed file is closed.
/// </summary>
internal static partial class OneStep
{
    private const uint Delete = 0x00010000, Synchronize = 0x00100000, ShareAll = 7, OpenExisting = 3, ReplaceIfExists = 1, PosixSemantics = 2;
    private const int FileRenameInfoEx = 22, NoFunction = 1, Denied = 5, NotSupported = 50, WrongParameter = 87;
    // Where the name stands in FILE_RENAME_INFO on a 64-bit Windows: flags, folder, length, name.
    private const int LengthAt = 16, NameAt = 20;

    /// <summary>When this throws, the old file is as it was and the new one is gone.</summary>
    public static void Replace(string fresh, string path)
    {
        try
        {
            for (int tries = 0; ; tries++)
                try
                {
                    if (!File.Exists(path)) File.Move(fresh, path);
                    else if (!OperatingSystem.IsWindows()) File.Move(fresh, path, overwrite: true);
                    else if (!LooksLike(fresh, path) || !Rename(fresh, path)) File.Replace(fresh, path, null, ignoreMetadataErrors: true);
                    return;
                }
                // A scanner, an editor or a cloud program often holds one of the two for a moment. Together it waits about two and a half seconds.
                catch (Exception error) when (tries < 6 && File.Exists(fresh) && error is IOException or UnauthorizedAccessException) { Thread.Sleep(40 << tries); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Without the old file the new one is the only copy.
            if (File.Exists(path)) try { File.Delete(fresh); } catch (Exception second) when (second is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    // The new file gets the rights and the signs of the old one. ssh refuses a configuration that others may change. False when this way would lose something, and File.Replace has to do it.
    [SupportedOSPlatform("windows")]
    private static bool LooksLike(string fresh, string path)
    {
        const FileAttributes kept = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive | FileAttributes.NotContentIndexed;
        try
        {
            var signs = File.GetAttributes(path);
            if ((signs & FileAttributes.Encrypted) != 0) return false;
            var rights = new FileSecurity();
            rights.SetSecurityDescriptorBinaryForm(new FileInfo(path).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
            new FileInfo(fresh).SetAccessControl(rights);
            File.SetAttributes(fresh, (signs & kept) is var those && those != 0 ? those : FileAttributes.Normal);
            return true;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or NotSupportedException or PrivilegeNotHeldException or InvalidOperationException) { return false; }
    }

    // False when this drive doesn't know it.
    [SupportedOSPlatform("windows")]
    private static unsafe bool Rename(string fresh, string path)
    {
        string name = Path.GetFullPath(path);
        int length = name.Length * sizeof(char), size = NameAt + length + sizeof(char);
        using var file = CreateFile(Path.GetFullPath(fresh), Delete | Synchronize, ShareAll, 0, OpenExisting, 0, 0);
        if (file.IsInvalid) throw Because(Marshal.GetLastPInvokeError());
        byte* told = (byte*)NativeMemory.AllocZeroed((nuint)size);
        try
        {
            *(uint*)told = ReplaceIfExists | PosixSemantics;
            *(int*)(told + LengthAt) = length;
            name.CopyTo(new Span<char>(told + NameAt, name.Length));
            if (SetFileInformationByHandle(file, FileRenameInfoEx, told, size)) return true;
            int error = Marshal.GetLastPInvokeError();
            return error is NoFunction or NotSupported or WrongParameter ? false : throw Because(error);
        }
        finally { NativeMemory.Free(told); }
    }

    private static Exception Because(int error) => error == Denied ? new UnauthorizedAccessException(new Win32Exception(error).Message) : new IOException(new Win32Exception(error).Message, unchecked((int)0x80070000) | error);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint how, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetFileInformationByHandle(SafeFileHandle file, int kind, void* told, int size);
}
