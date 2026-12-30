using System.Security.Cryptography;
using System.Text;

namespace SshManager;

/// <summary>A signature over a text for one purpose, as ssh-keygen -Y sign makes it (SSHSIG). Git stores it in a commit or tag.</summary>
internal static class GitSignature
{
    private static ReadOnlySpan<byte> Magic => "SSHSIG"u8;

    /// <param name="sign">Signs these bytes, here or through the agent, and returns the signature as SSH sends it.</param>
    public static byte[] Make(ReadOnlySpan<byte> text, string purpose, PublicKey key, Func<byte[], byte[]> sign)
    {
        using var inner = new WireWriter().Raw(Magic).Text(purpose).Text("").Text("sha512").Bytes(SHA512.HashData(text));
        using var outer = new WireWriter().Raw(Magic).Number(1).Bytes(key.Blob).Text(purpose).Text("").Text("sha512").Bytes(sign(inner.ToArray()));
        string all = Convert.ToBase64String(outer.ToArray());
        var file = new StringBuilder("-----BEGIN SSH SIGNATURE-----\n");
        foreach (char[] line in all.Chunk(70)) file.Append(line).Append('\n');
        return Encoding.ASCII.GetBytes(file.Append("-----END SSH SIGNATURE-----\n").ToString());
    }

    /// <summary>For which purpose is this to be signed? Null when it is not such a signature.</summary>
    public static string? PurposeOf(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith(Magic)) return null;
        var reader = new WireReader(data[Magic.Length..]);
        string purpose = reader.Text();
        bool empty = reader.Bytes().IsEmpty;
        string hash = reader.Text();
        int length = reader.Bytes().Length;
        return reader.IsAtEnd && empty && purpose.Length > 0 && (hash, length) is ("sha512", 64) or ("sha256", 32) ? purpose : null;
    }
}
