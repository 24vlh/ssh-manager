using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SshManager;

/// <summary>
/// A vault of version 4, which ends in .sshvault too. It holds key files and nothing else. Its servers lie in a second file beside it, under the same password.
/// It is only read. Nothing here can write one.
/// </summary>
public sealed class OldVault : IDisposable
{
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16, Start = 8 + SaltSize + NonceSize, Rounds = 600_000, MostKeys = 256, MostName = 1024, MostServers = 128;
    private const int Most = Start + TagSize + 4 + MostKeys * (KeyFile.Most + MostName + 40);
    private static ReadOnlySpan<byte> First => "JSYSSH01"u8;
    private static ReadOnlySpan<byte> Second => "JSYSSH02"u8;

    // A server as version 4 wrote it. Alias is the name that a person gave it, Name the file of its key and Pin the fingerprint of the server.
    internal sealed record Profile(string? Alias, string? Host, string? User, int Port, string? Fingerprint, string? Pin);

    private OldVault(FoundKeys keys) => Keys = keys;

    /// <summary>The key files. Each has its own name as its path, because nobody knows the folder that it came from.</summary>
    public FoundKeys Keys { get; private set; }
    /// <summary>Each with the file of its key. The old one kept only the fingerprints of the servers themselves, which proves nothing to ssh, so they stay out.</summary>
    public IReadOnlyList<FoundServer> Servers { get; private set; } = [];
    /// <summary>So many servers had their fingerprint in it.</summary>
    public int Fingerprints { get; private set; }
    /// <summary>The file with the servers isn't beside the vault.</summary>
    public bool HasNoServerFile { get; private set; }
    /// <summary>It is there, and it belongs to another vault or is damaged.</summary>
    public bool ServersAreUnreadable { get; private set; }

    public static string ServerFile(string path) => path + ".connections";

    public void Dispose() => Keys.Dispose();

    /// <summary>It starts like a vault of version 4. False too when it can't be read.</summary>
    public static bool IsOne(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            Span<byte> start = stackalloc byte[8];
            return file.ReadAtLeast(start, start.Length, false) == start.Length && IsOne(start);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    private static bool IsOne(ReadOnlySpan<byte> start) => start.StartsWith(First) || start.StartsWith(Second);

    /// <summary>A wrong password and a damaged file look the same here. The old one knew no difference.</summary>
    public static OldVault Open(string path, Secret password)
    {
        ArgumentNullException.ThrowIfNull(password);
        byte[] file = Read(path, Most) ?? throw new Problem(Reason.Missing, Path.GetFileName(path));
        if (file.Length <= Start + TagSize || !IsOne(file)) throw new Problem(Reason.NotAVault);
        using var key = new Secret(32);
        Rfc2898DeriveBytes.Pbkdf2(password.Bytes, file.AsSpan(8, SaltSize), key.Bytes, Rounds, HashAlgorithmName.SHA256);
        using var cipher = new AesGcm(key.Bytes, TagSize);
        using var plain = new Secret(file.Length - Start - TagSize);
        try { cipher.Decrypt(file.AsSpan(Start - NonceSize, NonceSize), file.AsSpan(Start + TagSize), file.AsSpan(Start, TagSize), plain.Bytes, file.AsSpan(0, Start)); }
        catch (AuthenticationTagMismatchException) { throw new Problem(Reason.WrongPassword); }
        var (keys, files) = ReadKeys(plain.Bytes, !file.AsSpan().StartsWith(First));
        var old = new OldVault(keys);
        try { old.ReadServers(path, cipher, files); }
        catch { old.Dispose(); throw; }
        return old;
    }

    // The count, then for each file: the fingerprint of its key (not in the first form), its name and its content, both with their length before them.
    private static (FoundKeys Keys, Dictionary<string, string> Files) ReadKeys(ReadOnlySpan<byte> rest, bool hasFingerprints)
    {
        var all = new List<(string Name, string Fingerprint, Secret Bytes)>();
        var keys = new List<FoundKey>();
        try
        {
            int count = Number(ref rest);
            if (count is < 0 or > MostKeys) throw new Problem(Reason.Damaged);
            for (int i = 0; i < count; i++)
            {
                string fingerprint = hasFingerprints ? "SHA256:" + Convert.ToBase64String(Take(ref rest, 32)).TrimEnd('=') : "";
                string name = Encoding.UTF8.GetString(Field(ref rest, MostName));
                all.Add((name, fingerprint, new Secret(Field(ref rest, KeyFile.Most))));
            }
            if (rest.Length > 0) throw new Problem(Reason.Damaged);

            var left = new List<LeftOut>();
            var halves = new List<FoundHalf>();
            // The files that open each key, so that a server finds its own.
            var files = new Dictionary<string, string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, fingerprint, bytes) in all)
            {
                try
                {
                    if (KeyFile.Read(bytes.Bytes) is not { } key) continue;
                    used.Add(name);
                    byte[] beside = all.FirstOrDefault(other => other.Name.Equals(name + ".pub", StringComparison.OrdinalIgnoreCase)).Bytes?.Bytes.ToArray() ?? [];
                    var found = KeyImport.With(name, key, new Secret(bytes.Bytes), beside, null);
                    keys.Add(found);
                    if (!found.HasOtherHalf) used.Add(name + ".pub");
                    if ((found.Public?.Fingerprint ?? fingerprint) is { Length: > 0 } known) files.TryAdd(known, name);
                }
                catch (Problem problem) { used.Add(name); left.Add(new(name, problem.Reason)); }
            }
            foreach (var (name, _, bytes) in all.Where(one => !used.Contains(one.Name)))
                if (KeyImport.Half(name, bytes.Bytes.ToArray()) is { } half) halves.Add(half);
                else left.Add(new(name, Reason.NotAKey));
            return (new FoundKeys(keys, left) { Halves = halves }, files);
        }
        catch { foreach (var key in keys) key.Dispose(); throw; }
        finally { foreach (var one in all) one.Bytes.Dispose(); }
    }

    private void ReadServers(string path, AesGcm cipher, Dictionary<string, string> files)
    {
        if (Read(ServerFile(path), KeyFile.Most) is not { } file) { HasNoServerFile = true; return; }
        if (file.Length <= NonceSize + TagSize) { ServersAreUnreadable = true; return; }
        using var plain = new Secret(file.Length - NonceSize - TagSize);
        try
        {
            cipher.Decrypt(file.AsSpan(0, NonceSize), file.AsSpan(NonceSize + TagSize), file.AsSpan(NonceSize, TagSize), plain.Bytes, "SSH Manager connections v1"u8);
            var all = JsonSerializer.Deserialize(plain.Bytes, OldJson.Default.ListProfile) ?? [];
            if (all.Count > MostServers || all.Any(one => one is not { Alias.Length: > 0, Host.Length: > 0, User.Length: > 0, Port: > 0 and <= 65535 })) throw new JsonException();
            Servers = [.. all.Select(one => new FoundServer(one.Alias!, one.Host!, one.Port, one.User!, files.TryGetValue(one.Fingerprint ?? "", out string? key) ? [key] : [], "", [], []))];
            Fingerprints = all.Count(one => one.Pin is { Length: > 0 });
        }
        catch (Exception error) when (error is AuthenticationTagMismatchException or JsonException) { ServersAreUnreadable = true; }
    }

    private static int Number(ref ReadOnlySpan<byte> rest) => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(Take(ref rest, 4));

    private static ReadOnlySpan<byte> Field(ref ReadOnlySpan<byte> rest, int most) => Number(ref rest) is > 0 and var size && size <= most ? Take(ref rest, size) : throw new Problem(Reason.Damaged);

    private static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> rest, int size)
    {
        if (rest.Length < size) throw new Problem(Reason.Damaged);
        var part = rest[..size];
        rest = rest[size..];
        return part;
    }

    private static byte[]? Read(string path, int most)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            if (file.Length > most) throw new Problem(Reason.TooLarge, Path.GetFileName(path));
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotRead, Path.GetFileName(path), error); }
    }
}

[JsonSerializable(typeof(List<OldVault.Profile>))]
internal sealed partial class OldJson : JsonSerializerContext;
