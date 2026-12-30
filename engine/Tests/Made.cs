using System.Security.Cryptography;

namespace SshManager.Tests;

/// <summary>Keys of the kinds that the product reads and uses and never makes. .NET makes them here.</summary>
internal static class Made
{
    public static PrivateKey Rsa(int bits) => PrivateKey.Rsa(RSA.Create(bits));
    public static PrivateKey Ecdsa(int bits) => PrivateKey.Ecdsa(ECDsa.Create(bits switch { 384 => ECCurve.NamedCurves.nistP384, 521 => ECCurve.NamedCurves.nistP521, _ => throw new ArgumentOutOfRangeException(nameof(bits)) }));
}
