using System.Security.Cryptography;

namespace SshManager;

/// <summary>A private key ready to sign, for as short as possible. Dispose it at once after use.</summary>
public sealed class PrivateKey : IDisposable
{
    private readonly Secret? seed;
    private readonly AsymmetricAlgorithm? pair;

    public PublicKey Public { get; }

    /// <summary>The name that the file carries inside, or empty.</summary>
    public string Comment { get; private set; } = "";
    internal PrivateKey With(string comment) { Comment = comment; return this; }

    private PrivateKey(PublicKey key, Secret? seed, AsymmetricAlgorithm? pair) => (Public, this.seed, this.pair) = (key, seed, pair);

    // ---- Make one from its numbers. Each is checked against its public part, because a wrong pair would only be found by a server.

    internal static PrivateKey Ed25519(ReadOnlySpan<byte> seed)
    {
        if (seed.Length != 32) throw new Problem(Reason.NotAKey);
        var own = new Secret(seed);
        byte[] point = new byte[32];
        Org.BouncyCastle.Math.EC.Rfc8032.Ed25519.GeneratePublicKey(own.Raw, 0, point, 0);
        using var blob = new WireWriter().Text(PublicKey.Ed25519).Bytes(point);
        PublicKey.TryRead(blob.ToArray(), out var key);
        return new(key!, own, null);
    }

    internal static PrivateKey Ecdsa(ECDsa pair)
    {
        var point = pair.ExportParameters(false).Q;
        var curve = Curve.OfSize(pair.KeySize) ?? throw new Problem(Reason.KeyNotSupported);
        using var blob = new WireWriter().Text(curve.Type).Text(curve.Name).Bytes([4, .. PublicKey.Padded(point.X, curve.Bytes), .. PublicKey.Padded(point.Y, curve.Bytes)]);
        PublicKey.TryRead(blob.ToArray(), out var key);
        return new(key!, null, pair);
    }

    internal static PrivateKey Ecdsa(Curve curve, ReadOnlySpan<byte> number, ReadOnlySpan<byte> point)
    {
        number = number.TrimStart((byte)0);
        if (number.IsEmpty || number.Length > curve.Bytes) throw new Problem(Reason.NotAKey);
        byte[] secret = GC.AllocateArray<byte>(curve.Bytes, pinned: true);
        number.CopyTo(secret.AsSpan(curve.Bytes - number.Length));
        ECDsa? pair = null;
        try
        {
            pair = ECDsa.Create(new ECParameters { Curve = curve.Named, D = secret });
            var key = Ecdsa(pair);
            if (!point.IsEmpty && !key.Public.Blob.AsSpan().EndsWith(point)) throw new Problem(Reason.KeyDoesNotMatch);
            return key;
        }
        catch (CryptographicException error) { pair?.Dispose(); throw new Problem(Reason.NotAKey, "", error); }
        catch { pair?.Dispose(); throw; }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    internal static PrivateKey Rsa(RSA pair)
    {
        var numbers = pair.ExportParameters(false);
        using var blob = new WireWriter().Text(PublicKey.Rsa).Integer(numbers.Exponent).Integer(numbers.Modulus);
        if (!PublicKey.TryRead(blob.ToArray(), out var key)) throw new Problem(Reason.KeyNotSupported);
        return new(key, null, pair);
    }

    internal static PrivateKey Rsa(ReadOnlySpan<byte> n, ReadOnlySpan<byte> e, ReadOnlySpan<byte> d, ReadOnlySpan<byte> p, ReadOnlySpan<byte> q, ReadOnlySpan<byte> inverse)
    {
        if (n.Length is < 128 or > 2048 || p.IsEmpty || q.IsEmpty || p.Length > n.Length || q.Length > n.Length) throw new Problem(Reason.KeyNotSupported);
        int half = (n.Length + 1) / 2;
        if (p.Length > half || q.Length > half || d.Length > n.Length || inverse.Length > half) throw new Problem(Reason.KeyNotSupported);
        using Secret dp = Remainder(d, p, half), dq = Remainder(d, q, half);
        var numbers = new RSAParameters
        {
            Modulus = n.ToArray(), Exponent = e.ToArray(), D = Pinned(d, n.Length), P = Pinned(p, half), Q = Pinned(q, half), DP = dp.Raw, DQ = dq.Raw, InverseQ = Pinned(inverse, half)
        };
        RSA? pair = null;
        try
        {
            pair = RSA.Create(numbers);
            // Proves that the numbers belong together. Without this a wrong one would only show at a server.
            byte[] proof = pair.SignHash(new byte[32], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            if (!pair.VerifyHash(new byte[32], proof, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw new Problem(Reason.KeyDoesNotMatch);
            return Rsa(pair);
        }
        catch (CryptographicException error) { pair?.Dispose(); throw new Problem(Reason.NotAKey, "", error); }
        catch { pair?.Dispose(); throw; }
        finally { foreach (byte[]? secret in new[] { numbers.D, numbers.P, numbers.Q, numbers.InverseQ }) CryptographicOperations.ZeroMemory(secret); }
    }

    private static byte[] Pinned(ReadOnlySpan<byte> value, int length)
    {
        byte[] result = GC.AllocateArray<byte>(length, pinned: true);
        value.CopyTo(result.AsSpan(length - value.Length));
        return result;
    }

    // d mod (p - 1). The library for large numbers leaves copies in memory until it is reused. The architecture names this limit.
    private static Secret Remainder(ReadOnlySpan<byte> d, ReadOnlySpan<byte> prime, int length)
    {
        var rest = System.Numerics.BigInteger.Remainder(new(d, true, true), new System.Numerics.BigInteger(prime, true, true) - 1);
        var result = new Secret(length);
        if (!rest.TryWriteBytes(result.Bytes[(length - rest.GetByteCount(true))..], out _, true, true)) throw new Problem(Reason.NotAKey);
        return result;
    }

    // ---- New ones

    public static PrivateKey NewEd25519()
    {
        using var seed = Secret.Random(32);
        return Ed25519(seed.Bytes);
    }

    // One size of each kind. Keys of every other size that ssh knows can still be read, used and written.
    /// <param name="bits">256, 384 or 521.</param>
    public static PrivateKey NewEcdsa(int bits = 256) => Ecdsa(ECDsa.Create(bits switch { 256 => ECCurve.NamedCurves.nistP256, 384 => ECCurve.NamedCurves.nistP384, 521 => ECCurve.NamedCurves.nistP521, _ => throw new ArgumentOutOfRangeException(nameof(bits)) }));

    /// <param name="bits">3072 or 4096.</param>
    public static PrivateKey NewRsa(int bits = 4096) => Rsa(RSA.Create(bits is 3072 or 4096 ? bits : throw new ArgumentOutOfRangeException(nameof(bits))));

    // ---- Use

    /// <summary>Sign, in the form that SSH sends. RSA uses SHA-512 unless SHA-256 is wanted. SHA-1 is never used.</summary>
    public byte[] Sign(ReadOnlySpan<byte> data, bool sha256 = false)
    {
        switch (pair)
        {
            case null:
                byte[] signature = new byte[64], copy = data.ToArray();
                Org.BouncyCastle.Math.EC.Rfc8032.Ed25519.Sign(seed!.Raw, 0, copy, 0, copy.Length, signature, 0);
                return Named(PublicKey.Ed25519, signature);
            case RSA rsa:
                return Named(sha256 ? "rsa-sha2-256" : "rsa-sha2-512", rsa.SignData(data, sha256 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1));
            case ECDsa ecdsa:
                var curve = Curve.OfType(Public.Type)!;
                byte[] both = ecdsa.SignData(data, curve.Hash);
                using (var two = new WireWriter().Integer(both.AsSpan(0, curve.Bytes)).Integer(both.AsSpan(curve.Bytes))) return Named(Public.Type, two.ToArray());
            default: throw new Problem(Reason.KeyNotSupported);
        }
    }

    private static byte[] Named(string algorithm, byte[] signature)
    {
        using var writer = new WireWriter().Text(algorithm).Bytes(signature);
        return writer.ToArray();
    }

    /// <summary>The private part as it stands in an OpenSSH file.</summary>
    /// <summary>The secret numbers in the order that PuTTY wants. The public ones stand beside them in its file.</summary>
    internal void WritePutty(WireWriter to)
    {
        switch (pair)
        {
            case null: to.Bytes(seed!.Bytes); break;
            case ECDsa ecdsa:
                var curve = ecdsa.ExportParameters(true);
                to.Integer(curve.D);
                CryptographicOperations.ZeroMemory(curve.D);
                break;
            case RSA rsa:
                var numbers = rsa.ExportParameters(true);
                to.Integer(numbers.D).Integer(numbers.P).Integer(numbers.Q).Integer(numbers.InverseQ);
                foreach (byte[]? secret in new[] { numbers.D, numbers.P, numbers.Q, numbers.DP, numbers.DQ, numbers.InverseQ }) CryptographicOperations.ZeroMemory(secret);
                break;
        }
    }

    internal void Write(WireWriter to)
    {
        var own = new WireReader(Public.Blob);
        to.Text(own.Text());
        switch (pair)
        {
            case null:
                var point = own.Bytes();
                to.Bytes(point).Number(64).Raw(seed!.Bytes).Raw(point);
                break;
            case ECDsa ecdsa:
                var curve = ecdsa.ExportParameters(true);
                to.Bytes(own.Bytes()).Bytes(own.Bytes()).Integer(curve.D);
                CryptographicOperations.ZeroMemory(curve.D);
                break;
            case RSA rsa:
                var numbers = rsa.ExportParameters(true);
                to.Integer(numbers.Modulus).Integer(numbers.Exponent).Integer(numbers.D).Integer(numbers.InverseQ).Integer(numbers.P).Integer(numbers.Q);
                foreach (byte[]? secret in new[] { numbers.D, numbers.P, numbers.Q, numbers.DP, numbers.DQ, numbers.InverseQ }) CryptographicOperations.ZeroMemory(secret);
                break;
        }
    }

    public void Dispose()
    {
        seed?.Dispose();
        pair?.Dispose();
    }
}
