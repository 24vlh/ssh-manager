using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace SshManager;

public enum KeyFormat { OpenSsh, Pem, Putty }

/// <summary>
/// What a private key file is, read without its passphrase. The bytes themselves are never changed. An unknown but well-formed type can be kept, it only can't be used.
/// </summary>
public sealed partial class KeyFile
{
    public const int Most = 256 * 1024;
    private const string OpenSshLabel = "OPENSSH PRIVATE KEY";
    private readonly Func<ReadOnlyMemory<byte>, PrivateKey> open;

    public KeyFormat Format { get; }
    public bool IsEncrypted { get; }

    /// <summary>The public key, when the file shows it without the passphrase. Old encrypted PEM files don't.</summary>
    public PublicKey? Public { get; }

    /// <summary>The type of an RSA, ECDSA or Ed25519 key can be used by the app. Hardware keys and future types are only kept.</summary>
    public bool IsUsable { get; }
    public string Comment { get; }

    private KeyFile(KeyFormat format, bool encrypted, PublicKey? key, bool usable, string comment, Func<ReadOnlyMemory<byte>, PrivateKey> open) =>
        (Format, IsEncrypted, Public, IsUsable, Comment, this.open) = (format, encrypted, key, usable, comment, open);

    /// <summary>Is this a private key? Null means no. A file that says it is one but is broken throws.</summary>
    public static KeyFile? Read(ReadOnlySpan<byte> file)
    {
        if (file.Length is 0 or > Most) return null;
        // Notepad of old Windows versions put a mark in front, or wrote two bytes for each letter.
        if (file.StartsWith("\uFEFF"u8)) file = file[3..];
        else if (file.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) { using var narrow = Narrow(file[2..]); return Read(narrow.Bytes); }
        var text = file.TrimStart(" \r\n\t"u8);
        if (text.StartsWith("PuTTY-User-Key-File-"u8)) return Putty(text);
        int begin = file.IndexOf("-----BEGIN "u8);
        return begin < 0 || file[begin..].IndexOf("PRIVATE KEY-----"u8) < 0 ? null : Pem(file[begin..]);
    }

    /// <summary>Open the key. Without a passphrase only a file that has none opens.</summary>
    public PrivateKey Open(Secret? passphrase = null)
    {
        if (!IsUsable) throw new Problem(Reason.KeyNotSupported, Public?.Type ?? "");
        if (IsEncrypted && passphrase is null or { Length: 0 }) throw new Problem(Reason.KeyNeedsPassphrase);
        var key = open(IsEncrypted ? passphrase!.Raw : default);
        if (Public is null || Public.Equals(key.Public)) return key;
        key.Dispose();
        throw new Problem(Reason.KeyDoesNotMatch);
    }

    private static Secret Narrow(ReadOnlySpan<byte> wide)
    {
        var narrow = new Secret(wide.Length / 2);
        for (int i = 0; i < narrow.Length; i++) narrow.Bytes[i] = wide[i * 2 + 1] == 0 ? wide[i * 2] : (byte)'?';
        return narrow;
    }

    // ---- PEM and OpenSSH, which both stand between BEGIN and END

    private static KeyFile Pem(ReadOnlySpan<byte> file)
    {
        // The markers are plain text. The secret between them is decoded into memory that is cleared.
        var first = file["-----BEGIN "u8.Length..];
        string label = Encoding.ASCII.GetString(first[..Math.Max(0, first.IndexOf("-----"u8))]);
        var body = first[(label.Length + 5)..];
        int end = body.IndexOf(Encoding.ASCII.GetBytes($"-----END {label}-----"));
        if (end < 0) throw new Problem(Reason.Damaged);
        body = body[..end];
        string cipher = "", salt = "";
        // Old files say in two lines how they are encrypted.
        if (body.IndexOf("Proc-Type:"u8) >= 0)
        {
            string head = Encoding.ASCII.GetString(body[..Math.Min(body.Length, 300)]);
            var info = DekInfo().Match(head);
            if (!info.Success) throw new Problem(head.Contains("ENCRYPTED", StringComparison.Ordinal) ? Reason.KeyNotSupported : Reason.Damaged);
            (cipher, salt) = (info.Groups[1].Value, info.Groups[2].Value);
            body = body[(info.Index + info.Length)..];
        }
        byte[] data = Base64(body).Raw;
        if (label == OpenSshLabel) return OpenSsh(data);
        bool encrypted = cipher.Length > 0 || label == "ENCRYPTED PRIVATE KEY";
        if (label is not ("RSA PRIVATE KEY" or "EC PRIVATE KEY" or "PRIVATE KEY" or "ENCRYPTED PRIVATE KEY")) return new(KeyFormat.Pem, encrypted, null, false, "", _ => throw new Problem(Reason.KeyNotSupported, label));
        PrivateKey Open(ReadOnlyMemory<byte> passphrase)
        {
            using var plain = cipher.Length > 0 ? OldPem(data, cipher, Convert.FromHexString(salt), passphrase.Span) : null;
            return Der(label, plain is null ? data : plain.Bytes, passphrase.Span);
        }
        if (encrypted) return new(KeyFormat.Pem, true, null, true, "", Open);
        try { using var key = Open(default); return new(KeyFormat.Pem, false, key.Public, true, "", Open); }
        catch (Problem problem) when (problem.Reason == Reason.KeyNotSupported) { return new(KeyFormat.Pem, false, null, false, "", Open); }
    }

    [GeneratedRegex(@"DEK-Info:\s*([A-Z0-9-]+),([0-9A-Fa-f]{16,32})\s*?\r?\n")] private static partial Regex DekInfo();

    private static Secret Base64(ReadOnlySpan<byte> text)
    {
        using var clean = new Secret(text.Length);
        int length = 0;
        foreach (byte letter in text) if (letter > ' ') clean.Bytes[length++] = letter;
        var data = new Secret(length / 4 * 3);
        if (System.Buffers.Text.Base64.DecodeFromUtf8(clean.Bytes[..length], data.Bytes, out _, out int written) != System.Buffers.OperationStatus.Done || written == 0) throw new Problem(Reason.Damaged);
        if (written == data.Length) return data;
        var exact = new Secret(data.Bytes[..written]);
        data.Dispose();
        return exact;
    }

    private static PrivateKey Der(string label, ReadOnlySpan<byte> data, ReadOnlySpan<byte> passphrase)
    {
        try
        {
            if (label == "ENCRYPTED PRIVATE KEY")
            {
                // The runtime opens the outer box. What is inside goes the same way as an open file.
                using var inner = Pkcs8(data, passphrase);
                return Der("PRIVATE KEY", inner.Bytes, default);
            }
            if (label == "PRIVATE KEY")
            {
                var outer = new System.Formats.Asn1.AsnReader(data.ToArray(), System.Formats.Asn1.AsnEncodingRules.BER).ReadSequence();
                outer.ReadInteger();
                string kind = outer.ReadSequence().ReadObjectIdentifier();
                if (kind == "1.3.101.112")
                {
                    byte[] wrapped = outer.ReadOctetString();
                    try { return PrivateKey.Ed25519(new System.Formats.Asn1.AsnReader(wrapped, System.Formats.Asn1.AsnEncodingRules.BER).ReadOctetString()); }
                    finally { CryptographicOperations.ZeroMemory(wrapped); }
                }
                if (kind == "1.2.840.113549.1.1.1") { var rsa = RSA.Create(); rsa.ImportPkcs8PrivateKey(data, out _); return PrivateKey.Rsa(rsa); }
                if (kind == "1.2.840.10045.2.1") { var ec = ECDsa.Create(); ec.ImportPkcs8PrivateKey(data, out _); return PrivateKey.Ecdsa(ec); }
                throw new Problem(Reason.KeyNotSupported, kind);
            }
            if (label == "RSA PRIVATE KEY") { var rsa = RSA.Create(); rsa.ImportRSAPrivateKey(data, out _); return PrivateKey.Rsa(rsa); }
            var ecdsa = ECDsa.Create();
            ecdsa.ImportECPrivateKey(data, out _);
            return PrivateKey.Ecdsa(ecdsa);
        }
        // With a wrong passphrase an old file opens to nonsense once in 256 times. Then its structure is wrong.
        catch (Exception error) when (error is CryptographicException or System.Formats.Asn1.AsnContentException) { throw new Problem(passphrase.IsEmpty ? Reason.Damaged : Reason.WrongPassphrase, "", error); }
    }

    private static Secret Pkcs8(ReadOnlySpan<byte> data, ReadOnlySpan<byte> passphrase)
    {
        var box = new System.Formats.Asn1.AsnReader(data.ToArray(), System.Formats.Asn1.AsnEncodingRules.BER).ReadSequence().ReadSequence();
        string kind = box.ReadObjectIdentifier();
        // 1.5.13 can hold two slow functions. The runtime knows PBKDF2 and not scrypt.
        if (kind == "1.2.840.113549.1.5.13" && box.ReadSequence().ReadSequence().ReadObjectIdentifier() is var slow && slow != "1.2.840.113549.1.5.12") throw new Problem(Reason.KeyNotSupported, slow);
        char[] letters = GC.AllocateArray<char>(passphrase.Length, pinned: true);
        try
        {
            // The oldest boxes take the passphrase as letters, the others as bytes.
            var info = kind.StartsWith("1.2.840.113549.1.12.", StringComparison.Ordinal)
                ? System.Security.Cryptography.Pkcs.Pkcs8PrivateKeyInfo.DecryptAndDecode(letters.AsSpan(0, Encoding.UTF8.GetChars(passphrase, letters)), data.ToArray(), out _)
                : System.Security.Cryptography.Pkcs.Pkcs8PrivateKeyInfo.DecryptAndDecode(passphrase, data.ToArray(), out _);
            byte[] open = info.Encode();
            try { return new Secret(open); }
            finally { CryptographicOperations.ZeroMemory(open); }
        }
        catch (CryptographicException error) { throw new Problem(Reason.WrongPassphrase, "", error); }
        finally { Array.Clear(letters); }
    }

    // The way of old OpenSSL: MD5 stretches the passphrase, once.
    private static Secret OldPem(byte[] data, string cipher, byte[] salt, ReadOnlySpan<byte> passphrase)
    {
        int size = cipher switch { "AES-128-CBC" => 16, "AES-192-CBC" => 24, "AES-256-CBC" => 32, "DES-EDE3-CBC" => 24, _ => throw new Problem(Reason.KeyNotSupported, cipher) };
        if (salt.Length < 8 || (salt.Length != 16) == cipher.StartsWith("AES", StringComparison.Ordinal)) throw new Problem(Reason.Damaged);
        using Secret key = new(size), step = new(16 + passphrase.Length + 8);
        for (int done = 0; done < size; done += 16)
        {
            int from = done == 0 ? 0 : 16;
            passphrase.CopyTo(step.Bytes[from..]);
            salt.AsSpan(0, 8).CopyTo(step.Bytes[(from + passphrase.Length)..]);
#pragma warning disable CA5351 // The format demands it.
            byte[] hash = MD5.HashData(step.Bytes[..(from + passphrase.Length + 8)]);
#pragma warning restore CA5351
            hash.AsSpan(0, Math.Min(16, size - done)).CopyTo(key.Bytes[done..]);
            hash.CopyTo(step.Bytes);
        }
        return Cbc(cipher.StartsWith("AES", StringComparison.Ordinal), key, salt, data, PaddingMode.PKCS7);
    }

    private static Secret Cbc(bool aes, Secret key, byte[] start, ReadOnlySpan<byte> data, PaddingMode padding)
    {
#pragma warning disable CA5350 // Old files need it. New ones are never written with it.
        using SymmetricAlgorithm algorithm = aes ? Aes.Create() : TripleDES.Create();
#pragma warning restore CA5350
        algorithm.Key = key.Raw;
        using var all = new Secret(data.Length);
        try { return algorithm.TryDecryptCbc(data, start, all.Bytes, out int length, padding) ? new Secret(all.Bytes[..length]) : throw new Problem(Reason.WrongPassphrase); }
        catch (CryptographicException error) { throw new Problem(Reason.WrongPassphrase, "", error); }
    }

    // ---- OpenSSH

    private static ReadOnlySpan<byte> OpenSshMagic => "openssh-key-v1\0"u8;

    /// <summary>The public half, from the beginning of such a file. A Linux sends no more than this, because what follows is private.</summary>
    internal static PublicKey? Beginning(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith(OpenSshMagic)) return null;
        var reader = new WireReader(data[OpenSshMagic.Length..]);
        reader.Text(); reader.Text(); reader.Bytes(); reader.Number();
        var blob = reader.Bytes();
        return !reader.IsBad && PublicKey.TryRead(blob, out var key) ? key : null;
    }

    private static KeyFile OpenSsh(byte[] data)
    {
        if (!data.AsSpan().StartsWith(OpenSshMagic)) throw new Problem(Reason.Damaged);
        var reader = new WireReader(data.AsSpan(OpenSshMagic.Length));
        string cipher = reader.Text(), slow = reader.Text();
        byte[] options = reader.Bytes().ToArray();
        uint count = reader.Number();
        byte[] blob = reader.Bytes().ToArray();
        var box = reader.Bytes();
        byte[] tag = reader.Rest.ToArray();
        if (reader.IsBad || !PublicKey.TryRead(blob, out var key)) throw new Problem(Reason.Damaged);
        // Such files hold one key. The tools of OpenSSH don't write any other.
        if (count != 1) throw new Problem(Reason.KeyNotSupported);
        bool encrypted = cipher != "none";
        byte[] secret = box.ToArray();
        string comment = "";
        if (!encrypted && key.IsKnown) using (var open = Inner(secret, key, false)) comment = open.Comment;
        return new(KeyFormat.OpenSsh, encrypted, key, key.IsKnown, comment, passphrase =>
        {
            if (!encrypted) return Inner(secret, key, false);
            using var plain = Decrypt(cipher, slow, options, secret, tag, passphrase.Span);
            return Inner(plain.Bytes, key, true);
        });
    }

    private static Secret Decrypt(string cipher, string slow, byte[] options, byte[] box, byte[] tag, ReadOnlySpan<byte> passphrase)
    {
        int size = cipher switch { "aes128-ctr" or "aes128-cbc" or "aes128-gcm@openssh.com" => 16, "aes192-ctr" or "aes192-cbc" => 24, "aes256-ctr" or "aes256-cbc" or "aes256-gcm@openssh.com" => 32, "3des-cbc" => 24, "chacha20-poly1305@openssh.com" => 64, _ => throw new Problem(Reason.KeyNotSupported, cipher) };
        var how = new WireReader(options);
        var salt = how.Bytes();
        uint rounds = how.Number();
        if (slow != "bcrypt" || !how.IsAtEnd || rounds is 0 or > 5000 || salt.Length is 0 or > 1024) throw new Problem(Reason.KeyNotSupported, slow);
        bool gcm = cipher.Contains("gcm", StringComparison.Ordinal);
        bool chacha = size == 64, old = cipher == "3des-cbc";
        if (box.Length == 0 || box.Length % (old || chacha ? 8 : 16) != 0 || tag.Length != (gcm || chacha ? 16 : 0)) throw new Problem(Reason.Damaged);
        using var both = new Secret(size + (chacha ? 0 : gcm ? 12 : old ? 8 : 16));
        BcryptPbkdf.Derive(passphrase, salt, (int)rounds, both.Bytes);
        using var key = new Secret(both.Bytes[..size]);
        byte[] start = both.Bytes[size..].ToArray();
        if (cipher.EndsWith("cbc", StringComparison.Ordinal)) return Cbc(!old, key, start, box, PaddingMode.None);
        if (chacha) return ChaCha(key.Bytes[..32], box, tag);
        var plain = new Secret(box.Length);
        if (gcm)
        {
            using var open = new AesGcm(key.Bytes, 16);
            try { open.Decrypt(start, box, tag, plain.Bytes); }
            catch (AuthenticationTagMismatchException error) { plain.Dispose(); throw new Problem(Reason.WrongPassphrase, "", error); }
        }
        else Counted(key, start, box, plain.Bytes);
        return plain;
    }

    // The form that OpenSSH made for its connections: the first block of the stream is the key of the check, the second starts the text.
    private static Secret ChaCha(ReadOnlySpan<byte> key, byte[] box, byte[] tag)
    {
        using var own = new Secret(key);
        var stream = new Org.BouncyCastle.Crypto.Engines.ChaChaEngine();
        stream.Init(false, new ParametersWithIV(new KeyParameter(own.Raw), new byte[8]));
        using Secret first = new(64), plain = new(box.Length);
        stream.ProcessBytes(first.Raw, 0, 64, first.Raw, 0);
        var check = new Org.BouncyCastle.Crypto.Macs.Poly1305();
        check.Init(new KeyParameter(first.Raw, 0, 32));
        check.BlockUpdate(box, 0, box.Length);
        byte[] found = new byte[16];
        check.DoFinal(found, 0);
        if (!CryptographicOperations.FixedTimeEquals(found, tag)) throw new Problem(Reason.WrongPassphrase);
        stream.ProcessBytes(box, 0, box.Length, plain.Raw, 0);
        return new Secret(plain.Bytes);
    }

    // AES in counter mode. Encrypting and decrypting are the same.
    private static void Counted(Secret key, ReadOnlySpan<byte> start, ReadOnlySpan<byte> from, Span<byte> to)
    {
        using var counters = new Secret(from.Length);
        byte[] counter = start.ToArray();
        for (int at = 0; at < from.Length; at += 16)
        {
            counter.CopyTo(counters.Bytes[at..]);
            for (int i = 15; i >= 0 && ++counter[i] == 0; i--) { }
        }
        using var aes = Aes.Create();
        aes.Key = key.Raw;
#pragma warning disable CA5358 // Counter mode is made of single blocks.
        aes.EncryptEcb(counters.Bytes, counters.Bytes, PaddingMode.None);
#pragma warning restore CA5358
        for (int i = 0; i < from.Length; i++) to[i] = (byte)(from[i] ^ counters.Bytes[i]);
    }

    private static PrivateKey Inner(ReadOnlySpan<byte> plain, PublicKey expected, bool wasEncrypted)
    {
        var reader = new WireReader(plain);
        if (reader.Number() != reader.Number() || reader.IsBad) throw new Problem(wasEncrypted ? Reason.WrongPassphrase : Reason.Damaged);
        string type = reader.Text();
        PrivateKey? key = null;
        if (type == PublicKey.Ed25519)
        {
            var point = reader.Bytes();
            var both = reader.Bytes();
            if (reader.IsBad || both.Length != 64 || !both[32..].SequenceEqual(point)) throw new Problem(Reason.Damaged);
            key = PrivateKey.Ed25519(both[..32]);
        }
        else if (type == PublicKey.Rsa)
        {
            ReadOnlySpan<byte> n = reader.Integer(), e = reader.Integer(), d = reader.Integer(), inverse = reader.Integer(), p = reader.Integer(), q = reader.Integer();
            if (reader.IsBad) throw new Problem(Reason.Damaged);
            key = PrivateKey.Rsa(n, e, d, p, q, inverse);
        }
        else if (Curve.OfType(type) is { } curve)
        {
            reader.Bytes();
            var point = reader.Bytes();
            var number = reader.Integer();
            if (reader.IsBad) throw new Problem(Reason.Damaged);
            key = PrivateKey.Ecdsa(curve, number, point);
        }
        else throw new Problem(Reason.KeyNotSupported, type);
        string comment = Encoding.UTF8.GetString(reader.Bytes());
        var padding = reader.Rest;
        bool good = !reader.IsBad && padding.Length < 256 && key.Public.Equals(expected);
        for (int i = 0; i < padding.Length; i++) good &= padding[i] == (byte)(i + 1);
        if (good) return key.With(comment);
        key.Dispose();
        throw new Problem(Reason.KeyDoesNotMatch);
    }

    /// <summary>Write a new key for PuTTY, WinSCP and FileZilla. One file has both halves.</summary>
    public static Secret WriteForPutty(PrivateKey key, string comment, Secret? passphrase) => WritePutty(key, comment, passphrase);

    /// <summary>Write a new key as OpenSSH does, with a passphrase if there is one.</summary>
    public static Secret Write(PrivateKey key, string comment, Secret? passphrase, int rounds = 24)
    {
        bool encrypted = passphrase is { Length: > 0 };
        using var inner = new WireWriter();
        uint check = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
        inner.Number(check).Number(check);
        key.Write(inner);
        inner.Text(comment);
        for (byte i = 1; inner.Length % (encrypted ? 16 : 8) != 0; i++) inner.Byte(i);
        using var plain = inner.ToSecret();
        using var box = new Secret(plain.Bytes);
        using var file = new WireWriter().Raw(OpenSshMagic).Text(encrypted ? "aes256-ctr" : "none").Text(encrypted ? "bcrypt" : "none");
        if (encrypted)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(16);
            using var both = new Secret(48);
            BcryptPbkdf.Derive(passphrase!.Bytes, salt, rounds, both.Bytes);
            using var own = new Secret(both.Bytes[..32]);
            Counted(own, both.Bytes[32..], plain.Bytes, box.Bytes);
            using var options = new WireWriter().Bytes(salt).Number((uint)rounds);
            file.Bytes(options.ToArray());
        }
        else file.Bytes(default);
        file.Number(1).Bytes(key.Public.Blob).Bytes(box.Bytes);
        using var all = file.ToSecret();
        using var text = new Secret(System.Buffers.Text.Base64.GetMaxEncodedToUtf8Length(all.Length));
        System.Buffers.Text.Base64.EncodeToUtf8(all.Bytes, text.Bytes, out _, out int length);
        byte[] first = Encoding.ASCII.GetBytes($"-----BEGIN {OpenSshLabel}-----\n"), last = Encoding.ASCII.GetBytes($"-----END {OpenSshLabel}-----\n");
        var result = new Secret(first.Length + length + (length + 69) / 70 + last.Length);
        first.CopyTo(result.Bytes);
        int to = first.Length;
        for (int at = 0; at < length; at += 70)
        {
            var line = text.Bytes[at..Math.Min(length, at + 70)];
            line.CopyTo(result.Bytes[to..]);
            result.Bytes[(to += line.Length + 1) - 1] = (byte)'\n';
        }
        last.CopyTo(result.Bytes[to..]);
        return result;
    }

    // ---- PuTTY, versions 2 and 3

    /// <summary>How hard the passphrase of a PuTTY file is to guess.</summary>
    internal sealed record PuttyCost(int Memory = 65536, int Passes = 4, int Lanes = 1);

    /// <summary>
    /// The same key as a file for PuTTY, WinSCP and FileZilla, in their version 3. With a passphrase it is encrypted, without one it is as open as the original.
    /// </summary>
    /// <param name="line">Ends a line. PuTTY writes the one of its system.</param>
    internal static Secret WritePutty(PrivateKey key, string comment, Secret? passphrase, PuttyCost? cost = null, byte[]? salt = null, string line = "\r\n")
    {
        bool encrypted = passphrase is { Length: > 0 };
        string cipher = encrypted ? "aes256-cbc" : "none", type = key.Public.Type;
        // A line end in the comment would end the field, and what follows would be read as another one.
        comment = string.Concat(comment.Where(letter => !char.IsControl(letter)));
        using var inner = new WireWriter();
        key.WritePutty(inner);
        if (encrypted && inner.Length % 16 != 0)
        {
            using var before = inner.ToSecret();
#pragma warning disable CA5350 // Not for safety: PuTTY fills the last block with this, and the reader ignores it.
            inner.Raw(SHA1.HashData(before.Bytes).AsSpan(0, 16 - inner.Length % 16));
#pragma warning restore CA5350
        }
        using var plain = inner.ToSecret();
        var fields = new Dictionary<string, string>();
        using Secret own = new(32), start = new(16), proof = new(32);
        if (encrypted)
        {
            cost ??= new();
            fields["Key-Derivation"] = "Argon2id";
            fields["Argon2-Memory"] = cost.Memory.ToString(CultureInfo.InvariantCulture);
            fields["Argon2-Passes"] = cost.Passes.ToString(CultureInfo.InvariantCulture);
            fields["Argon2-Parallelism"] = cost.Lanes.ToString(CultureInfo.InvariantCulture);
            fields["Argon2-Salt"] = Convert.ToHexStringLower(salt ?? RandomNumberGenerator.GetBytes(16));
            using var typed = new Secret(passphrase!.Bytes);
            Argon(fields, typed.Raw, own, start, proof);
        }
        using var said = new WireWriter().Text(type).Text(cipher).Text(comment).Bytes(key.Public.Blob).Bytes(plain.Bytes);
        using var all = said.ToSecret();
        string mac = Convert.ToHexStringLower(HMACSHA256.HashData(encrypted ? proof.Bytes : default, all.Bytes));
        using var box = new Secret(plain.Bytes);
        if (encrypted)
        {
            using var aes = Aes.Create();
            aes.Key = own.Raw;
            aes.EncryptCbc(plain.Bytes, start.Bytes, box.Bytes, PaddingMode.None);
        }
        using var file = new WireWriter();
        void Say(string name, string value) => file.Raw(Encoding.UTF8.GetBytes($"{name}: {value}{line}"));
        void Lines(string name, ReadOnlySpan<byte> bytes)
        {
            using var text = new Secret(System.Buffers.Text.Base64.GetMaxEncodedToUtf8Length(bytes.Length));
            System.Buffers.Text.Base64.EncodeToUtf8(bytes, text.Bytes, out _, out int length);
            Say(name, ((length + 63) / 64).ToString(CultureInfo.InvariantCulture));
            for (int at = 0; at < length; at += 64) file.Raw(text.Bytes[at..Math.Min(length, at + 64)]).Raw(Encoding.ASCII.GetBytes(line));
        }
        Say("PuTTY-User-Key-File-3", type);
        Say("Encryption", cipher);
        Say("Comment", comment);
        Lines("Public-Lines", key.Public.Blob);
        foreach (var (name, value) in fields) Say(name, value);
        Lines("Private-Lines", box.Bytes);
        Say("Private-MAC", mac);
        return file.ToSecret();
    }

    /// <summary>What a PuTTY file shows before its private lines.</summary>
    internal static (PublicKey Key, string Comment, bool IsEncrypted)? PuttyBeginning(string text)
    {
        string[] lines = text.Split('\n');
        string Field(string name) => lines.FirstOrDefault(line => line.StartsWith(name + ": ", StringComparison.Ordinal))?[(name.Length + 2)..] ?? "";
        int at = Array.FindIndex(lines, line => line.StartsWith("Public-Lines: ", StringComparison.Ordinal));
        if (at < 0 || !int.TryParse(Field("Public-Lines"), NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count > lines.Length - at - 1) return null;
        return PublicKey.TryReadBase64(string.Concat(lines[(at + 1)..(at + 1 + count)]), out var key) ? (key, Field("Comment"), Field("Encryption") != "none") : null;
    }

    private static KeyFile Putty(ReadOnlySpan<byte> file)
    {
        // The private lines go into memory that is cleared. The rest is readable anyway.
        var fields = new Dictionary<string, string>();
        Secret? hidden = null;
        byte[] shown = [];
        while (!file.IsEmpty)
        {
            string line = Encoding.UTF8.GetString(Line(ref file));
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon < 0) { if (line.Length == 0) continue; throw new Problem(Reason.Damaged); }
            (string name, string value) = (line[..colon], line[(colon + 2)..]);
            fields[name] = value;
            if (name is not ("Public-Lines" or "Private-Lines")) continue;
            if (!int.TryParse(value, out int lines) || lines is < 0 or > 5000) throw new Problem(Reason.Damaged);
            var rest = file;
            for (int i = 0; i < lines; i++) Line(ref file);
            var decoded = Base64(rest[..^file.Length]);
            if (name == "Private-Lines") hidden = decoded;
            else shown = decoded.Raw;
        }
        string Field(string name) => fields.GetValueOrDefault(name, "");
        int version = Field("PuTTY-User-Key-File-3").Length > 0 ? 3 : Field("PuTTY-User-Key-File-2").Length > 0 ? 2 : throw new Problem(Reason.KeyNotSupported, "ppk");
        string type = Field("PuTTY-User-Key-File-" + version), cipher = Field("Encryption"), comment = Field("Comment");
        if (hidden is null || !PublicKey.TryRead(shown, out var key) || key.Type != type || cipher is not ("none" or "aes256-cbc")) throw new Problem(Reason.Damaged);
        bool encrypted = cipher != "none";
        byte[] mac = Hex(Field("Private-MAC")), box = hidden.Raw;
        if (mac.Length != (version == 3 ? 32 : 20) || (encrypted && box.Length % 16 != 0)) throw new Problem(Reason.Damaged);
        return new(KeyFormat.Putty, encrypted, key, key.IsKnown, comment, passphrase =>
        {
            using Secret own = new(32), start = new(16), proof = new(version == 3 ? 32 : 20);
            if (version == 3) { if (encrypted) Argon(fields, passphrase, own, start, proof); }
            else OldPutty(passphrase.Span, encrypted, own, proof);
            using var plain = encrypted ? Cbc(true, own, start.Bytes.ToArray(), box, PaddingMode.None) : new Secret(box);
            using var said = new WireWriter().Text(type).Text(cipher).Text(comment).Bytes(shown).Bytes(plain.Bytes);
            using var all = said.ToSecret();
#pragma warning disable CA5350 // Version 2 demands it.
            byte[] found = version == 3 ? HMACSHA256.HashData(encrypted ? proof.Bytes : default, all.Bytes) : HMACSHA1.HashData(proof.Bytes, all.Bytes);
#pragma warning restore CA5350
            if (!CryptographicOperations.FixedTimeEquals(found, mac)) throw new Problem(encrypted ? Reason.WrongPassphrase : Reason.Damaged);
            return PuttyNumbers(key, plain.Bytes).With(comment);
        });
    }

    private static ReadOnlySpan<byte> Line(ref ReadOnlySpan<byte> file)
    {
        int end = file.IndexOfAny((byte)'\r', (byte)'\n');
        var line = end < 0 ? file : file[..end];
        file = end < 0 ? default : file[(end + (file[end] == '\r' && end + 1 < file.Length && file[end + 1] == '\n' ? 2 : 1))..];
        return line;
    }

    private static byte[] Hex(string text)
    {
        try { return Convert.FromHexString(text); }
        catch (FormatException error) { throw new Problem(Reason.Damaged, "", error); }
    }

    private static void Argon(Dictionary<string, string> fields, ReadOnlyMemory<byte> passphrase, Secret key, Secret start, Secret proof)
    {
        int Number(string name, int least, int most) => int.TryParse(fields.GetValueOrDefault(name), out int number) && number >= least && number <= most ? number : throw new Problem(Reason.KeyNotSupported, name);
        int kind = fields.GetValueOrDefault("Key-Derivation") switch { "Argon2id" => Argon2Parameters.Argon2id, "Argon2i" => Argon2Parameters.Argon2i, "Argon2d" => Argon2Parameters.Argon2d, _ => throw new Problem(Reason.KeyNotSupported, "Key-Derivation") };
        var argon = new Argon2BytesGenerator();
        argon.Init(new Argon2Parameters.Builder(kind).WithVersion(Argon2Parameters.Version13).WithMemoryAsKB(Number("Argon2-Memory", 8, 1024 * 1024)).WithIterations(Number("Argon2-Passes", 1, 10_000))
            .WithParallelism(Number("Argon2-Parallelism", 1, 64)).WithSalt(Hex(fields.GetValueOrDefault("Argon2-Salt", ""))).Build());
        using Secret all = new(80), typed = new(passphrase.Span);
        argon.GenerateBytes(typed.Raw, all.Raw);
        all.Bytes[..32].CopyTo(key.Bytes);
        all.Bytes[32..48].CopyTo(start.Bytes);
        all.Bytes[48..].CopyTo(proof.Bytes);
    }

#pragma warning disable CA5350 // Version 2 demands SHA-1.
    private static void OldPutty(ReadOnlySpan<byte> passphrase, bool encrypted, Secret key, Secret proof)
    {
        using var typed = new Secret(4 + passphrase.Length);
        passphrase.CopyTo(typed.Bytes[4..]);
        using var both = new Secret(40);
        SHA1.HashData(typed.Bytes, both.Bytes);
        typed.Bytes[3] = 1;
        SHA1.HashData(typed.Bytes, both.Bytes[20..]);
        both.Bytes[..32].CopyTo(key.Bytes);
        using var named = new WireWriter().Raw("putty-private-key-file-mac-key"u8);
        if (encrypted) named.Raw(passphrase);
        using var all = named.ToSecret();
        SHA1.HashData(all.Bytes, proof.Bytes);
    }
#pragma warning restore CA5350

    private static PrivateKey PuttyNumbers(PublicKey key, ReadOnlySpan<byte> plain)
    {
        var secret = new WireReader(plain);
        var shown = new WireReader(key.Blob);
        shown.Text();
        PrivateKey made;
        if (key.Type == PublicKey.Ed25519)
        {
            // PuTTY writes it as a number, so zeros at one end can be missing or there can be one more.
            var bytes = secret.Bytes();
            if (secret.IsBad || bytes.Length > 33) throw new Problem(Reason.Damaged);
            using var seed = new Secret(32);
            bytes[..Math.Min(32, bytes.Length)].CopyTo(seed.Bytes);
            made = PrivateKey.Ed25519(seed.Bytes);
        }
        else if (key.Type == PublicKey.Rsa)
        {
            ReadOnlySpan<byte> e = shown.Integer(), n = shown.Integer(), d = secret.Integer(), p = secret.Integer(), q = secret.Integer(), inverse = secret.Integer();
            if (secret.IsBad) throw new Problem(Reason.Damaged);
            made = PrivateKey.Rsa(n, e, d, p, q, inverse);
        }
        else
        {
            var number = secret.Integer();
            if (secret.IsBad) throw new Problem(Reason.Damaged);
            shown.Text();
            made = PrivateKey.Ecdsa(Curve.OfType(key.Type)!, number, shown.Bytes());
        }
        if (made.Public.Equals(key)) return made;
        made.Dispose();
        throw new Problem(Reason.KeyDoesNotMatch);
    }
}
