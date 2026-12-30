using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace SshManager;

/// <summary>Bytes that are cleared as soon as they are not needed. They are pinned, so the memory manager never leaves a copy behind.</summary>
public sealed class Secret : IDisposable
{
    private byte[]? bytes;

    public Secret(int length) => bytes = GC.AllocateArray<byte>(length, pinned: true);

    public Secret(ReadOnlySpan<byte> copy) : this(copy.Length) => copy.CopyTo(bytes);

    public static Secret Random(int length)
    {
        var secret = new Secret(length);
        RandomNumberGenerator.Fill(secret.Bytes);
        return secret;
    }

    /// <summary>A typed password as UTF-8. The same letters give the same bytes on every PC, however the keyboard composes them (NFC).</summary>
    public static Secret FromText(ReadOnlySpan<char> text)
    {
        char[] composed = GC.AllocateArray<char>(Math.Max(16, text.Length * 4), pinned: true);
        try
        {
            if (!text.TryNormalize(composed, out int length)) throw new Problem(Reason.TooLarge);
            var secret = new Secret(Encoding.UTF8.GetByteCount(composed.AsSpan(0, length)));
            Encoding.UTF8.GetBytes(composed.AsSpan(0, length), secret.Bytes);
            return secret;
        }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(composed.AsSpan())); }
    }

    public ReadOnlyMemory<byte> Memory => Raw;

    /// <summary>Everything that a program says or a file holds, without a copy that stays in the memory.</summary>
    /// <param name="most">More than this is refused.</param>
    public static async Task<Secret> ReadAll(Stream from, int most, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(from);
        var all = new Secret(4096);
        int length = 0;
        try
        {
            while (true)
            {
                int read = await from.ReadAsync(all.Raw.AsMemory(length), stop).ConfigureAwait(false);
                if (read == 0) break;
                length += read;
                if (length < all.Length) continue;
                if (length >= most) throw new Problem(Reason.TooLarge);
                var larger = new Secret(Math.Min(most, all.Length * 2));
                all.Bytes.CopyTo(larger.Bytes);
                all.Dispose();
                all = larger;
            }
            return new(all.Bytes[..length]);
        }
        finally { all.Dispose(); }
    }

    public Span<byte> Bytes => bytes ?? throw new ObjectDisposedException(nameof(Secret));
    public int Length => Bytes.Length;

    /// <summary>For libraries that only take arrays. The array is the secret itself, so nobody else may keep it.</summary>
    internal byte[] Raw => bytes ?? throw new ObjectDisposedException(nameof(Secret));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref bytes, null) is { } old) CryptographicOperations.ZeroMemory(old);
    }
}

/// <summary>The key of an open vault. Windows keeps it encrypted in memory, and each use opens a copy for a moment.</summary>
internal sealed partial class VaultKey : IDisposable
{
    public const int Size = 32;
    // A lock can clear the key while somebody reads it. Whoever comes gets the whole key or an error, and never one that is half cleared.
    private readonly Lock gate = new();
    private readonly Secret hidden;

    public VaultKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != Size) throw new ArgumentException("A vault key has 32 bytes.", nameof(key));
        hidden = new Secret(key);
        if (OperatingSystem.IsWindows()) Hide(hidden.Bytes, true);
    }

    public static VaultKey Random()
    {
        using var key = Secret.Random(Size);
        return new VaultKey(key.Bytes);
    }

    public Secret Open()
    {
        lock (gate)
        {
            var key = new Secret(hidden.Bytes);
            if (OperatingSystem.IsWindows()) Hide(key.Bytes, false);
            return key;
        }
    }

    /// <summary>The same key with a life of its own.</summary>
    public VaultKey Copy()
    {
        using var key = Open();
        return new VaultKey(key.Bytes);
    }

    /// <summary>A key for one purpose. The purposes and salts stand in FORMAT.md.</summary>
    public Secret Derive(string purpose, ReadOnlySpan<byte> salt)
    {
        using var key = Open();
        var derived = new Secret(Size);
        HKDF.DeriveKey(HashAlgorithmName.SHA256, key.Bytes, derived.Bytes, salt, Encoding.ASCII.GetBytes("SSHVAULT1 " + purpose));
        return derived;
    }

    public void Dispose()
    {
        lock (gate) hidden.Dispose();
    }

    [SupportedOSPlatform("windows")]
    private static unsafe void Hide(Span<byte> bytes, bool hide)
    {
        fixed (byte* at = bytes)
            if (!(hide ? CryptProtectMemory(at, (uint)bytes.Length, 0) : CryptUnprotectMemory(at, (uint)bytes.Length, 0)))
                throw new CryptographicException(Marshal.GetLastPInvokeError());
    }

    [LibraryImport("crypt32.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32), SupportedOSPlatform("windows")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CryptProtectMemory(byte* data, uint length, uint flags);

    [LibraryImport("crypt32.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32), SupportedOSPlatform("windows")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CryptUnprotectMemory(byte* data, uint length, uint flags);
}
