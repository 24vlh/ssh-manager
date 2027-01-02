using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace SshManager;

/// <summary>How much work one try of a password costs. Values outside the limits are refused before any work, so a changed file can't make it easy or endless.</summary>
public sealed record PasswordCost(int MemoryKiB, int Rounds, int Lanes)
{
    public static PasswordCost Least { get; } = new(64 * 1024, 3, 4);
    internal bool IsAllowed => MemoryKiB is >= 64 * 1024 and <= 1024 * 1024 && Rounds is >= 3 and <= 40 && Lanes is >= 1 and <= 8;

    /// <summary>The cost that takes about a second on this PC, and never less than the least one.</summary>
    public static PasswordCost Measure()
    {
        using var password = Secret.Random(16);
        long start = Stopwatch.GetTimestamp();
        VaultFormat.Stretch(password, new byte[32], Least).Dispose();
        double seconds = Math.Max(0.001, Stopwatch.GetElapsedTime(start).TotalSeconds);
        return Least with { Rounds = Math.Clamp((int)(Least.Rounds / seconds), Least.Rounds, 40) };
    }
}

/// <summary>One way to the key of the vault. An unknown kind is kept and written back.</summary>
internal sealed record Door(byte Kind, byte[] Content)
{
    public const byte Password = 1, Recovery = 2;
}

/// <summary>What everybody can read: the ID of the vault and its doors.</summary>
internal sealed record VaultHead(byte[] Id, byte[] Salt, byte[] Check, ImmutableArray<Door> Doors, int Length)
{
    public Door? Password => Doors.FirstOrDefault(door => door.Kind == Door.Password);
    public Door? Recovery => Doors.FirstOrDefault(door => door.Kind == Door.Recovery);
}

/// <summary>An opened vault. The blobs stay encrypted.</summary>
internal sealed record VaultContent(byte[] Id, ImmutableArray<Door> Doors, VaultData Data, ImmutableDictionary<string, byte[]> Blobs);

/// <summary>The vault file, versions 1 and 2. FORMAT.md describes it so that another program can read it.</summary>
internal static class VaultFormat
{
    public const int Version = 2, IdSize = 16, SaltSize = 32, CheckSize = 32, NonceSize = 12, TagSize = 16, BlobIdSize = 16;
    public const int StartSize = 16, MostHead = 64 * 1024, MostFile = 256 * 1024 * 1024, MostBlob = 16 * 1024 * 1024;
    private const int PasswordParameters = 12 + SaltSize + NonceSize, RecoveryParameters = 12 + SaltSize + NonceSize, WrappedKey = VaultKey.Size + TagSize;
    private static ReadOnlySpan<byte> Magic => "SSHVAULT"u8;
    private static readonly byte[] NoNonce = new byte[NonceSize];

    // ---- Reading

    public static VaultHead ReadHead(ReadOnlySpan<byte> file)
    {
        if (file.Length < StartSize || !file.StartsWith(Magic)) throw new Problem(Reason.NotAVault);
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(file[8..]);
        if (version > Version) throw new Problem(Reason.MadeByNewerVersion, version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(file[12..]);
        if (version == 0 || length > MostHead || length > file.Length - StartSize) throw new Problem(Reason.Damaged);
        var rest = new Rest(file.Slice(StartSize, (int)length));
        byte[] id = rest.Take(IdSize).ToArray(), salt = rest.Take(SaltSize).ToArray(), check = rest.Take(CheckSize).ToArray();
        var doors = new Door[rest.Take(1)[0]];
        for (int i = 0; i < doors.Length; i++) doors[i] = new(rest.Take(1)[0], rest.Take(rest.Number()).ToArray());
        if (rest.Length > 0 || doors.DistinctBy(door => door.Kind).Count() != doors.Length) throw new Problem(Reason.Damaged);
        return new(id, salt, check, [.. doors], StartSize + (int)length);
    }

    /// <summary>Everything in the vault. Nothing comes back before the whole file is proven to be unchanged.</summary>
    public static VaultContent Read(ReadOnlySpan<byte> file, VaultKey key)
    {
        var head = ReadHead(file);
        if (!Fits(head, key)) throw new Problem(Reason.KeyChangedElsewhere);
        var locked = file[head.Length..];
        if (locked.Length < TagSize) throw new Problem(Reason.Damaged);
        using var bodyKey = key.Derive("body", head.Salt);
        byte[] body = new byte[locked.Length - TagSize];
        try
        {
            using (var gcm = new AesGcm(bodyKey.Bytes, TagSize)) gcm.Decrypt(NoNonce, locked[..^TagSize], locked[^TagSize..], body, file[..head.Length]);
            var rest = new Rest(body);
            var data = JsonSerializer.Deserialize(rest.Take(rest.Number()), VaultJson.Default.VaultData) ?? throw new Problem(Reason.Damaged);
            var blobs = ImmutableDictionary.CreateBuilder<string, byte[]>();
            for (int left = rest.Number(); left > 0; left--) blobs.Add(Convert.ToHexStringLower(rest.Take(BlobIdSize)), rest.Take(rest.Number()).ToArray());
            if (rest.Length > 0) throw new Problem(Reason.Damaged);
            return new(head.Id, head.Doors, Checked(data, blobs), blobs.ToImmutable());
        }
        catch (Exception error) when (error is AuthenticationTagMismatchException or JsonException or ArgumentException) { throw new Problem(Reason.Damaged, "", error); }
    }

    private static bool Fits(VaultHead head, VaultKey key)
    {
        using var check = key.Derive("check", head.Id);
        return CryptographicOperations.FixedTimeEquals(check.Bytes, head.Check);
    }

    // The program relies on these. A file that breaks them was not written by a program that knows its version.
    private static VaultData Checked(VaultData data, IReadOnlyDictionary<string, byte[]> blobs)
    {
        static ImmutableArray<T> All<T>(ImmutableArray<T> list) => list.IsDefault ? [] : list;
        var entries = All(data.Entries).Select(entry => entry with
        {
            Versions = [.. All(entry.Versions).Select(version => version with
            {
                Replaces = All(version.Replaces),
                Key = version.Key is not { } key ? null : key with { Public = key.Public ?? "", Comment = key.Comment ?? "", Note = key.Note ?? "", Folder = key.Folder ?? "", Others = [.. key.Others.Select(one => one with { Folder = one.Folder ?? "" })] },
                Server = version.Server is not { } server ? null : server with { Port = server.Port == 0 ? 22 : server.Port, HostKeys = All(server.HostKeys), Note = server.Note ?? "" }
            })]
        }).ToImmutableArray();
        var whole = data with { Saves = All(data.Saves), Entries = entries };
        if (entries.Any(entry => entry.Versions.IsEmpty || entry.Versions.Any(version => version.Key is not null && version.Server is not null)) || entries.DistinctBy(entry => entry.Id).Count() != entries.Length || whole.Blobs.Any(blob => !blobs.ContainsKey(blob))) throw new Problem(Reason.Damaged);
        return whole;
    }

    // ---- Writing

    // SSH Manager 1.0.0-rc.1 keeps a field that it doesn't know. But it throws away the files that such a field names, and then nobody opens the vault any more.
    // It would also use a key that is locked, or one without the question that somebody wants at one server. It refuses a higher version and never writes over it, so only a vault with one of the three gets it.
    private static int VersionFor(VaultData data) => data.Entries.SelectMany(entry => entry.Versions).Any(version => version.Key is { Others.IsEmpty: false } or { IsLocked: true } || version.Server is { Ask: not null }) ? 2 : 1;

    public static byte[] Write(VaultKey key, VaultContent content)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(content.Data, VaultJson.Default.VaultData);
        var needed = content.Data.Blobs.Distinct().Order(StringComparer.Ordinal).ToArray();
        byte[] body = new byte[8 + json.Length + needed.Sum(id => BlobIdSize + 4 + content.Blobs[id].Length)];
        var to = new Filling(body);
        to.Number(json.Length).Put(json).Number(needed.Length);
        foreach (string id in needed) to.Put(Convert.FromHexString(id)).Number(content.Blobs[id].Length).Put(content.Blobs[id]);

        int headLength = IdSize + SaltSize + CheckSize + 1 + content.Doors.Sum(door => 5 + door.Content.Length);
        long all = StartSize + (long)headLength + body.Length + TagSize;
        if (headLength > MostHead || all > MostFile) throw new Problem(Reason.TooLarge);
        byte[] file = new byte[all], salt = RandomNumberGenerator.GetBytes(SaltSize);
        var start = new Filling(file);
        using (var check = key.Derive("check", content.Id)) start.Put(Magic).Number(VersionFor(content.Data)).Number(headLength).Put(content.Id).Put(salt).Put(check.Bytes).Put([(byte)content.Doors.Length]);
        foreach (var door in content.Doors) start.Put([door.Kind]).Number(door.Content.Length).Put(door.Content);

        // The key of the body comes from a new random salt at every save, so it is used once and the nonce can stay zero.
        int head = StartSize + headLength;
        using var bodyKey = key.Derive("body", salt);
        using var gcm = new AesGcm(bodyKey.Bytes, TagSize);
        gcm.Encrypt(NoNonce, body, file.AsSpan(head, body.Length), file.AsSpan(head + body.Length), file.AsSpan(0, head));
        return file;
    }

    // ---- Blobs

    public static (string Id, byte[] Sealed) Seal(VaultKey key, ReadOnlySpan<byte> secret)
    {
        string id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(BlobIdSize));
        return (id, Seal(key, id, secret));
    }

    /// <summary>One ID always stands for the same content. Only a new vault key encrypts it again.</summary>
    public static byte[] Seal(VaultKey key, string id, ReadOnlySpan<byte> secret)
    {
        if (secret.Length > MostBlob) throw new Problem(Reason.TooLarge);
        byte[] result = new byte[secret.Length + TagSize];
        using var own = key.Derive("blob", Convert.FromHexString(id));
        using var gcm = new AesGcm(own.Bytes, TagSize);
        gcm.Encrypt(NoNonce, secret, result.AsSpan(0, secret.Length), result.AsSpan(secret.Length));
        return result;
    }

    public static Secret Open(VaultKey key, string id, ReadOnlySpan<byte> blob)
    {
        if (blob.Length < TagSize) throw new Problem(Reason.Damaged);
        var secret = new Secret(blob.Length - TagSize);
        try
        {
            using var own = key.Derive("blob", Convert.FromHexString(id));
            using var gcm = new AesGcm(own.Bytes, TagSize);
            gcm.Decrypt(NoNonce, blob[..^TagSize], blob[^TagSize..], secret.Bytes);
            return secret;
        }
        catch (AuthenticationTagMismatchException error) { secret.Dispose(); throw new Problem(Reason.Damaged, "", error); }
    }

    // ---- Doors

    public static Door MakePasswordDoor(byte[] id, VaultKey key, Secret password, PasswordCost cost)
    {
        byte[] content = new byte[PasswordParameters + WrappedKey], salt = RandomNumberGenerator.GetBytes(SaltSize);
        new Filling(content).Number(cost.MemoryKiB).Number(cost.Rounds).Number(cost.Lanes).Put(salt).Put(RandomNumberGenerator.GetBytes(NonceSize));
        using var stretched = Stretch(password, salt, cost);
        return Wrap(new(Door.Password, content), PasswordParameters, id, key, stretched);
    }

    public static VaultKey OpenPasswordDoor(byte[] id, Door door, Secret password)
    {
        if (door.Content.Length != PasswordParameters + WrappedKey) throw new Problem(Reason.Damaged);
        var rest = new Rest(door.Content);
        var cost = new PasswordCost(rest.Number(), rest.Number(), rest.Number());
        if (!cost.IsAllowed) throw new Problem(Reason.Damaged, "cost");
        using var stretched = Stretch(password, rest.Take(SaltSize).ToArray(), cost);
        return Unwrap(door, PasswordParameters, id, stretched) ?? throw new Problem(Reason.WrongPassword);
    }

    public static Door MakeRecoveryDoor(byte[] id, VaultKey key, Secret code, int number, DateTimeOffset at)
    {
        byte[] content = new byte[RecoveryParameters + WrappedKey], salt = RandomNumberGenerator.GetBytes(SaltSize);
        BinaryPrimitives.WriteInt64LittleEndian(content.AsSpan(4), at.ToUnixTimeSeconds());
        new Filling(content).Number(number).Skip(8).Put(salt).Put(RandomNumberGenerator.GetBytes(NonceSize));
        using var own = Expand(code, salt);
        return Wrap(new(Door.Recovery, content), RecoveryParameters, id, key, own);
    }

    public static VaultKey OpenRecoveryDoor(byte[] id, Door door, Secret code)
    {
        if (door.Content.Length != RecoveryParameters + WrappedKey) throw new Problem(Reason.Damaged);
        using var own = Expand(code, door.Content.AsSpan(12, SaltSize));
        return Unwrap(door, RecoveryParameters, id, own) ?? throw new Problem(Reason.WrongRecoveryCode);
    }

    /// <summary>The number of the code and the day it was made. Both stand on the paper, so a dead one is recognised.</summary>
    public static (int Number, DateTimeOffset At) ReadRecovery(Door door)
    {
        if (door.Content.Length != RecoveryParameters + WrappedKey) throw new Problem(Reason.Damaged);
        long at = BinaryPrimitives.ReadInt64LittleEndian(door.Content.AsSpan(4));
        return (BinaryPrimitives.ReadInt32LittleEndian(door.Content), at is >= 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(at) : default);
    }

    internal static Secret Stretch(Secret password, byte[] salt, PasswordCost cost)
    {
        var result = new Secret(VaultKey.Size);
        var argon = new Argon2BytesGenerator();
        argon.Init(new Argon2Parameters.Builder(Argon2Parameters.Argon2id).WithVersion(Argon2Parameters.Version13).WithIterations(cost.Rounds)
            .WithMemoryAsKB(cost.MemoryKiB).WithParallelism(cost.Lanes).WithSalt(salt).Build());
        argon.GenerateBytes(password.Raw, result.Raw);
        return result;
    }

    private static Secret Expand(Secret code, ReadOnlySpan<byte> salt)
    {
        var result = new Secret(VaultKey.Size);
        HKDF.DeriveKey(HashAlgorithmName.SHA256, code.Bytes, result.Bytes, salt, "SSHVAULT1 recovery"u8);
        return result;
    }

    private static byte[] Bound(byte[] id, Door door, int parameters) => [.. "SSHVAULT1 door"u8, .. id, door.Kind, .. door.Content.AsSpan(0, parameters)];

    private static Door Wrap(Door door, int parameters, byte[] id, VaultKey key, Secret with)
    {
        using var open = key.Open();
        using var gcm = new AesGcm(with.Bytes, TagSize);
        gcm.Encrypt(door.Content.AsSpan(parameters - NonceSize, NonceSize), open.Bytes, door.Content.AsSpan(parameters, VaultKey.Size), door.Content.AsSpan(parameters + VaultKey.Size), Bound(id, door, parameters));
        return door;
    }

    private static VaultKey? Unwrap(Door door, int parameters, byte[] id, Secret with)
    {
        using var open = new Secret(VaultKey.Size);
        using var gcm = new AesGcm(with.Bytes, TagSize);
        try { gcm.Decrypt(door.Content.AsSpan(parameters - NonceSize, NonceSize), door.Content.AsSpan(parameters, VaultKey.Size), door.Content.AsSpan(parameters + VaultKey.Size), open.Bytes, Bound(id, door, parameters)); }
        catch (AuthenticationTagMismatchException) { return null; }
        return new VaultKey(open.Bytes);
    }

    // ---- Bytes in order

    private ref struct Rest(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> rest = bytes;
        public readonly int Length => rest.Length;
        public ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > rest.Length) throw new Problem(Reason.Damaged);
            var taken = rest[..count];
            rest = rest[count..];
            return taken;
        }
        public int Number() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    }

    private ref struct Filling(Span<byte> bytes)
    {
        private Span<byte> rest = bytes;
        // The same place moves on, whether the calls stand in one line or in several.
        [UnscopedRef] public ref Filling Put(scoped ReadOnlySpan<byte> bytes) { bytes.CopyTo(rest); rest = rest[bytes.Length..]; return ref this; }
        [UnscopedRef] public ref Filling Number(int number) { BinaryPrimitives.WriteInt32LittleEndian(rest, number); rest = rest[4..]; return ref this; }
        [UnscopedRef] public ref Filling Skip(int count) { rest = rest[count..]; return ref this; }
    }
}
