using System.Runtime.InteropServices;

namespace SshManager;

/// <summary>
/// Writes a vault so that a whole one lies on the drive at every moment. Beside the vault there can be ".new" (written, not in place yet), ".previous"
/// (what the last save replaced) and ".lock" (an open handle, not the file itself, is the lock).
/// </summary>
internal sealed class VaultDisk(string path)
{
    public const string New = ".new", Previous = ".previous", Lock = ".lock";
    private const FileOptions PastTheCache = (FileOptions)0x20000000;

    /// <summary>For tests: called before each step, so that a test can stop the program there.</summary>
    internal Action<string>? Step { get; set; }

    public string Path { get; } = System.IO.Path.GetFullPath(path);

    /// <summary>The whole file, or null when it is not there.</summary>
    public static byte[]? Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            if (file.Length > VaultFormat.MostFile) throw new Problem(Reason.TooLarge, System.IO.Path.GetFileName(path));
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotRead, System.IO.Path.GetFileName(path), error); }
    }

    /// <summary>What really lies on the drive. Without this Windows answers from its memory, also when the drive is failing.</summary>
    public static unsafe byte[] ReadFromDrive(string path)
    {
        if (!OperatingSystem.IsWindows()) return Read(path) ?? throw new Problem(Reason.Missing);
        const int block = 1 << 20;
        void* at = NativeMemory.AlignedAlloc(block, 4096);
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, PastTheCache);
            byte[] bytes = new byte[RandomAccess.GetLength(file)];
            for (int done = 0; done < bytes.Length;)
            {
                int read = RandomAccess.Read(file, new Span<byte>(at, block), done);
                if (read == 0) throw new EndOfStreamException();
                read = Math.Min(read, bytes.Length - done);
                new Span<byte>(at, read).CopyTo(bytes.AsSpan(done));
                done += read;
            }
            return bytes;
        }
        finally { NativeMemory.AlignedFree(at); }
    }

    /// <summary>Write a new file and prove that the drive has it. A file of that name must not be there, except when <paramref name="replace"/> allows it.</summary>
    public static void Write(string path, ReadOnlySpan<byte> bytes, bool replace = false)
    {
        using (var file = new FileStream(path, replace ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough))
        {
            file.Write(bytes);
            file.Flush(true);
        }
        if (!ReadFromDrive(path).AsSpan().SequenceEqual(bytes)) throw new Problem(Reason.NotTheSameAfterWriting, System.IO.Path.GetFileName(path));
    }

    /// <summary>
    /// Save. Whatever another PC or a cloud program puts there meanwhile is given to <paramref name="make"/> and becomes part of the result. It counts from the moment in which the new file takes the place of
    /// the old one. When this throws, the old one still counts and nothing of the new one is left.
    /// </summary>
    /// <param name="make">Gets what lies on the drive (null: nothing) and returns the new file. It is called again when something came in between.</param>
    /// <param name="check">Opens the written bytes and throws when they are not a good vault.</param>
    /// <param name="forget">The replaced vault must not stay, because it opens with the old password.</param>
    public byte[] Save(Func<byte[]?, byte[]> make, Action<byte[]> check, bool forget = false)
    {
        string fresh = Path + New, old = Path + Previous;
        if (!Directory.Exists(System.IO.Path.GetDirectoryName(Path))) throw new Problem(Reason.Missing, System.IO.Path.GetFileName(Path));
        using var held = Hold();
        byte[]? placed = null;
        bool hasBegun = false;
        try
        {
            byte[]? there = Read(Path), join = there;
            for (int tries = 0; tries < 8; tries++)
            {
                byte[] bytes = make(join);
                Step?.Invoke("write");
                hasBegun = true;
                Write(fresh, bytes, replace: true);
                check(bytes);
                Step?.Invoke("replace");
                if (there is null && !File.Exists(Path)) File.Move(fresh, Path);
                else Replace(fresh, old);
                (placed, StillHasOld) = (bytes, false);
                Step?.Invoke("flush");
                Patiently(() => { Flush(Path); return true; });
                Step?.Invoke("compare");
                // Somebody without our lock, usually a cloud program, may have changed the vault after it was read.
                byte[]? was = there is null && !File.Exists(old) ? null : Patiently(() => Read(old));
                if (there is not null && was is not null && !was.AsSpan().SequenceEqual(there)) { (join, there) = (was, bytes); continue; }
                byte[]? now = Patiently(() => Read(Path));
                if (now is not null && !now.AsSpan().SequenceEqual(bytes)) placed = null;
                if (now is null || placed is null) { (join, there) = (now, now); continue; }
                Step?.Invoke("forget");
                // The save counts from here on, whatever becomes of the copy from before.
                if (forget) Forget(tries: 6);
                Step?.Invoke("done");
                return bytes;
            }
            throw new Problem(Reason.ChangesTooOften, System.IO.Path.GetFileName(Path));
        }
        // The drive stopped answering after the new vault had taken its place. An open vault looks at its file every few seconds, and says when it is gone.
        catch (Exception error) when (placed is not null && IsDrive(error))
        {
            StillHasOld = forget;
            return placed;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Problem or ObjectDisposedException)
        {
            // The old vault still counts, so a half result must not turn up later. What an earlier save left there may be the only whole copy.
            if (hasBegun && File.Exists(Path)) try { File.Delete(fresh); } catch (Exception second) when (second is IOException or UnauthorizedAccessException) { }
            if (error is Problem or ObjectDisposedException) throw;
            throw new Problem(Reason.CannotWrite, System.IO.Path.GetFileName(Path), error);
        }
    }

    private static bool IsDrive(Exception error) => error is IOException or UnauthorizedAccessException or Problem { Reason: Reason.CannotRead or Reason.NotTheSameAfterWriting };

    /// <summary>A scanner or a cloud program often holds a new file for a moment.</summary>
    private static T Patiently<T>(Func<T> look)
    {
        for (int tries = 0; ; tries++)
            try { return look(); }
            catch (Exception error) when (tries < 5 && IsDrive(error)) { Thread.Sleep(40 << tries); }
    }

    /// <summary>The copy from before the last save opens with something that is over, and another program held it so far.</summary>
    public bool StillHasOld { get; private set; }

    /// <summary>Take the copy from before the last save away. A scanner or a cloud program can hold it for a moment.</summary>
    public void Forget(int tries = 1)
    {
        for (int done = 0; ; done++)
            try
            {
                File.Delete(Path + Previous);
                StillHasOld = false;
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (done + 1 >= tries) { StillHasOld = true; return; }
                Thread.Sleep(40 << done);
            }
    }

    private void Replace(string fresh, string old)
    {
        for (int tries = 0; ; tries++)
        {
            try { File.Replace(fresh, Path, old, ignoreMetadataErrors: true); return; }
            // A virus scanner or a cloud program often holds a new file for a moment.
            catch (Exception error) when (tries < 5 && File.Exists(Path) && File.Exists(fresh) && error is IOException or UnauthorizedAccessException) { Thread.Sleep(40 << tries); }
            catch (Exception error) when (File.Exists(fresh) && error is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { break; }
        }
        // Drives that can't do it in one step, or Windows stopped between its two steps. The old vault is copied and proven before the new one takes its place.
        if (Read(Path) is { } there) Write(old, there, replace: true);
        File.Move(fresh, Path, overwrite: true);
    }

    private static void Flush(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1);
        file.Flush(true);
    }

    private FileStream Hold()
    {
        for (int tries = 0; ; tries++)
        {
            try { return new FileStream(Path + Lock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (tries >= 50) throw new Problem(error is IOException ? Reason.InUse : Reason.CannotWrite, System.IO.Path.GetFileName(Path), error);
                Thread.Sleep(100);
            }
        }
    }
}
