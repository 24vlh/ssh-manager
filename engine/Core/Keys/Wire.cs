using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace SshManager;

/// <summary>Reads what SSH sends: numbers of four bytes and strings with their length in front. A broken message makes <see cref="IsBad"/> true and never throws.</summary>
internal ref struct WireReader(ReadOnlySpan<byte> bytes)
{
    private ReadOnlySpan<byte> rest = bytes;
    public bool IsBad { get; private set; }
    public readonly bool IsAtEnd => rest.IsEmpty && !IsBad;
    public readonly ReadOnlySpan<byte> Rest => rest;

    public ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > rest.Length) { IsBad = true; rest = default; return default; }
        var taken = rest[..count];
        rest = rest[count..];
        return taken;
    }

    public byte Byte() { var one = Take(1); return one.IsEmpty ? (byte)0 : one[0]; }
    public uint Number() { var four = Take(4); return four.IsEmpty ? 0 : BinaryPrimitives.ReadUInt32BigEndian(four); }
    public ReadOnlySpan<byte> Bytes() { uint length = Number(); return Take(length > int.MaxValue ? -1 : (int)length); }

    /// <summary>A name in plain ASCII. Anything else makes the message bad.</summary>
    public string Text()
    {
        var bytes = Bytes();
        if (bytes.ContainsAnyExceptInRange((byte)' ', (byte)'~')) { IsBad = true; return ""; }
        return Encoding.ASCII.GetString(bytes);
    }

    /// <summary>A positive number without the zeros in front.</summary>
    public ReadOnlySpan<byte> Integer()
    {
        var bytes = Bytes();
        if (!bytes.IsEmpty && bytes[0] >= 0x80) IsBad = true;
        return bytes.TrimStart((byte)0);
    }
}

/// <summary>Writes the same. It is a secret until it is taken, because private keys go through it.</summary>
internal sealed class WireWriter : IDisposable
{
    private Secret bytes = new(256);
    private int length;

    private Span<byte> Next(int count)
    {
        if (length + count > bytes.Length)
        {
            var larger = new Secret(Math.Max(bytes.Length * 2, length + count));
            bytes.Bytes[..length].CopyTo(larger.Bytes);
            bytes.Dispose();
            bytes = larger;
        }
        length += count;
        return bytes.Bytes.Slice(length - count, count);
    }

    public int Length => length;
    public WireWriter Byte(byte value) { Next(1)[0] = value; return this; }
    public WireWriter Number(uint value) { BinaryPrimitives.WriteUInt32BigEndian(Next(4), value); return this; }
    public WireWriter Raw(ReadOnlySpan<byte> value) { value.CopyTo(Next(value.Length)); return this; }
    public WireWriter Bytes(ReadOnlySpan<byte> value) => Number((uint)value.Length).Raw(value);
    public WireWriter Text(string value) => Bytes(Encoding.UTF8.GetBytes(value));

    public WireWriter Integer(ReadOnlySpan<byte> value)
    {
        value = value.TrimStart((byte)0);
        bool sign = !value.IsEmpty && value[0] >= 0x80;
        Number((uint)(value.Length + (sign ? 1 : 0)));
        return (sign ? Byte(0) : this).Raw(value);
    }

    public byte[] ToArray() => bytes.Bytes[..length].ToArray();
    public Secret ToSecret() => new(bytes.Bytes[..length]);
    public void Dispose() => bytes.Dispose();
}

/// <summary>A public key as SSH writes it.</summary>
public sealed class PublicKey : IEquatable<PublicKey>
{
    public const string Ed25519 = "ssh-ed25519", Rsa = "ssh-rsa";
    internal byte[] Blob { get; }

    /// <summary>For example "ssh-ed25519".</summary>
    public string Type { get; }

    /// <summary>The length of an RSA key or the size of a curve. Zero when the app doesn't know the type.</summary>
    public int Bits { get; }

    private PublicKey(byte[] blob, string type, int bits) => (Blob, Type, Bits) = (blob, type, bits);

    /// <summary>The app can check signatures of this key.</summary>
    public bool IsKnown => Bits > 0;
    public string Base64 => Convert.ToBase64String(Blob);
    public string Fingerprint => "SHA256:" + Convert.ToBase64String(SHA256.HashData(Blob)).TrimEnd('=');
    public string Line(string comment = "") => $"{Type} {Base64}{(comment.Length > 0 ? " " + comment : "")}";

    public static bool TryRead(ReadOnlySpan<byte> blob, [NotNullWhen(true)] out PublicKey? key)
    {
        key = null;
        var reader = new WireReader(blob);
        string type = reader.Text();
        if (reader.IsBad || type.Length is 0 or > 64 || reader.Rest.IsEmpty) return false;
        int bits = 0;
        switch (type)
        {
            case Ed25519:
                if (reader.Bytes().Length != 32 || !reader.IsAtEnd) return false;
                bits = 256;
                break;
            case Rsa:
                var exponent = reader.Integer();
                var modulus = reader.Integer();
                if (!reader.IsAtEnd || exponent.IsEmpty || modulus.Length is < 128 or > 2048) return false;
                bits = modulus.Length * 8 - System.Numerics.BitOperations.LeadingZeroCount((uint)modulus[0] << 24);
                break;
            case not null when Curve.OfType(type) is { } curve:
                bool named = reader.Text() == curve.Name;
                var point = reader.Bytes();
                if (!named || point.Length != curve.Bytes * 2 + 1 || point[0] != 4 || !reader.IsAtEnd) return false;
                bits = curve.Bits;
                break;
        }
        key = new(blob.ToArray(), type!, bits);
        return true;
    }

    public static bool TryReadBase64(string text, [NotNullWhen(true)] out PublicKey? key)
    {
        key = null;
        byte[] bytes = new byte[text.Length];
        return Convert.TryFromBase64String(text, bytes, out int length) && TryRead(bytes.AsSpan(0, length), out key);
    }

    /// <summary>A line of a .pub, authorized_keys or known_hosts file, with whatever stands in front.</summary>
    public static bool TryReadLine(string line, [NotNullWhen(true)] out PublicKey? key, out string comment)
    {
        (key, comment) = (null, "");
        string[] parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i++)
            if (parts[i + 1].StartsWith("AAAA", StringComparison.Ordinal) && TryReadBase64(parts[i + 1], out key) && key.Type == parts[i])
            {
                comment = string.Join(' ', parts[(i + 2)..]);
                return true;
            }
        key = null;
        return false;
    }

    /// <summary>Check a signature as SSH sends it. Signatures with SHA-1 never fit.</summary>
    public bool Verify(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        var reader = new WireReader(signature);
        string algorithm = reader.Text();
        var value = reader.Bytes();
        if (!reader.IsAtEnd || !IsKnown) return false;
        var own = new WireReader(Blob);
        own.Text();
        try
        {
            if (Type == Ed25519)
                return algorithm == Ed25519 && value.Length == 64 && Org.BouncyCastle.Math.EC.Rfc8032.Ed25519.Verify(value.ToArray(), 0, own.Bytes().ToArray(), 0, data.ToArray(), 0, data.Length);
            if (Type == Rsa)
            {
                var hash = algorithm switch { "rsa-sha2-256" => HashAlgorithmName.SHA256, "rsa-sha2-512" => HashAlgorithmName.SHA512, _ => default };
                if (hash == default) return false;
                byte[] exponent = own.Integer().ToArray(), modulus = own.Integer().ToArray();
                using var rsa = RSA.Create(new RSAParameters { Exponent = exponent, Modulus = modulus });
                return value.Length <= modulus.Length && rsa.VerifyData(data, Padded(value, modulus.Length), hash, RSASignaturePadding.Pkcs1);
            }
            var curve = Curve.OfType(Type)!;
            own.Text();
            var point = own.Bytes();
            var both = new WireReader(value);
            ReadOnlySpan<byte> r = both.Integer(), s = both.Integer();
            if (algorithm != Type || !both.IsAtEnd || r.Length > curve.Bytes || s.Length > curve.Bytes) return false;
            using var ecdsa = ECDsa.Create(new ECParameters { Curve = curve.Named, Q = new ECPoint { X = point.Slice(1, curve.Bytes).ToArray(), Y = point[(1 + curve.Bytes)..].ToArray() } });
            return ecdsa.VerifyData(data, [.. Padded(r, curve.Bytes), .. Padded(s, curve.Bytes)], curve.Hash);
        }
        catch (CryptographicException) { return false; }
    }

    internal static byte[] Padded(ReadOnlySpan<byte> value, int length)
    {
        byte[] result = new byte[length];
        value.CopyTo(result.AsSpan(length - value.Length));
        return result;
    }

    public bool Equals(PublicKey? other) => other is not null && Blob.AsSpan().SequenceEqual(other.Blob);
    public override bool Equals(object? obj) => Equals(obj as PublicKey);
    public override int GetHashCode() => BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(Blob));
    public override string ToString() => Line();
}

/// <summary>The three curves of SSH.</summary>
internal sealed record Curve(string Name, int Bits, ECCurve Named, HashAlgorithmName Hash, string Oid)
{
    public int Bytes => (Bits + 7) / 8;
    public string Type => "ecdsa-sha2-" + Name;
    private static readonly Curve[] All =
    [
        new("nistp256", 256, ECCurve.NamedCurves.nistP256, HashAlgorithmName.SHA256, "1.2.840.10045.3.1.7"),
        new("nistp384", 384, ECCurve.NamedCurves.nistP384, HashAlgorithmName.SHA384, "1.3.132.0.34"),
        new("nistp521", 521, ECCurve.NamedCurves.nistP521, HashAlgorithmName.SHA512, "1.3.132.0.35")
    ];
    public static Curve? OfType(string type) => All.FirstOrDefault(curve => curve.Type == type);
    public static Curve? OfSize(int bits) => All.FirstOrDefault(curve => curve.Bits == bits);
    public static Curve? OfOid(string oid) => All.FirstOrDefault(curve => curve.Oid == oid);
}
