using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace SshManager;

/// <summary>The slow function that OpenSSH puts between a passphrase and the key of a file (bcrypt_pbkdf). No library offers it, so it stands here. The tests compare it with ssh-keygen.</summary>
internal static class BcryptPbkdf
{
    private const int Words = 18, Boxes = 4 * 256, Half = 32;

    // Blowfish starts with the digits of pi behind the comma: 18 numbers for P, then the four boxes. Calculating them takes a moment once and can't have a typing mistake.
    private static readonly Lazy<uint[]> Pi = new(() =>
    {
        const int bits = (Words + Boxes) * 32, spare = 64;
        static BigInteger Arc(int x)
        {
            BigInteger term = (BigInteger.One << (bits + spare)) / x, sum = term;
            for (int n = 3, square = x * x; !term.IsZero; n += 2) { term /= -square; sum += term / n; }
            return sum;
        }
        byte[] digits = ((16 * Arc(5) - 4 * Arc(239) - (new BigInteger(3) << (bits + spare))) >> spare).ToByteArray(true, true);
        byte[] whole = PublicKey.Padded(digits, bits / 8);
        return [.. Enumerable.Range(0, Words + Boxes).Select(i => BinaryPrimitives.ReadUInt32BigEndian(whole.AsSpan(i * 4)))];
    });

    public static void Derive(ReadOnlySpan<byte> passphrase, ReadOnlySpan<byte> salt, int rounds, Span<byte> key)
    {
        if (rounds < 1 || passphrase.IsEmpty || salt.IsEmpty || key.IsEmpty || key.Length > Half * Half) throw new Problem(Reason.NotAKey);
        int stride = (key.Length + Half - 1) / Half, amount = (key.Length + stride - 1) / stride, left = key.Length;
        using Secret hashedPass = new(64), hashedSalt = new(64), result = new(Half), step = new(Half);
        byte[] counted = [.. salt, 0, 0, 0, 0];
        SHA512.HashData(passphrase, hashedPass.Bytes);
        for (int count = 1; left > 0; count++)
        {
            BinaryPrimitives.WriteInt32BigEndian(counted.AsSpan(salt.Length), count);
            SHA512.HashData(counted, hashedSalt.Bytes);
            Hash(hashedPass.Bytes, hashedSalt.Bytes, step.Bytes);
            step.Bytes.CopyTo(result.Bytes);
            for (int round = 1; round < rounds; round++)
            {
                SHA512.HashData(step.Bytes, hashedSalt.Bytes);
                Hash(hashedPass.Bytes, hashedSalt.Bytes, step.Bytes);
                for (int i = 0; i < Half; i++) result.Bytes[i] ^= step.Bytes[i];
            }
            // The bytes of each block lie spread over the key.
            int use = Math.Min(amount, left), done = 0;
            for (; done < use; done++)
            {
                int place = done * stride + count - 1;
                if (place >= key.Length) break;
                key[place] = result.Bytes[done];
            }
            left -= done;
        }
    }

    private static void Hash(ReadOnlySpan<byte> pass, ReadOnlySpan<byte> salt, Span<byte> to)
    {
        uint[] state = GC.AllocateUninitializedArray<uint>(Words + Boxes, pinned: true);
        Pi.Value.CopyTo(state, 0);
        Span<uint> text = stackalloc uint[Half / 4];
        ReadOnlySpan<byte> start = "OxychromaticBlowfishSwatDynamite"u8;
        for (int i = 0; i < text.Length; i++) text[i] = BinaryPrimitives.ReadUInt32BigEndian(start[(i * 4)..]);
        Expand(state, pass, salt);
        for (int i = 0; i < 64; i++) { Expand(state, salt, default); Expand(state, pass, default); }
        for (int i = 0; i < 64; i++) for (int pair = 0; pair < text.Length; pair += 2) Encrypt(state, ref text[pair], ref text[pair + 1]);
        for (int i = 0; i < text.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(to[(i * 4)..], text[i]);
        Array.Clear(state);
        text.Clear();
    }

    private static uint Next(ReadOnlySpan<byte> bytes, ref int at)
    {
        uint word = 0;
        for (int i = 0; i < 4; i++) { word = word << 8 | bytes[at]; at = (at + 1) % bytes.Length; }
        return word;
    }

    private static void Expand(uint[] state, ReadOnlySpan<byte> key, ReadOnlySpan<byte> salt)
    {
        int at = 0, saltAt = 0;
        for (int i = 0; i < Words; i++) state[i] ^= Next(key, ref at);
        uint left = 0, right = 0;
        for (int i = 0; i < state.Length; i += 2)
        {
            if (!salt.IsEmpty) { left ^= Next(salt, ref saltAt); right ^= Next(salt, ref saltAt); }
            Encrypt(state, ref left, ref right);
            (state[i], state[i + 1]) = (left, right);
        }
    }

    private static void Encrypt(uint[] state, ref uint left, ref uint right)
    {
        uint l = left, r = right;
        for (int i = 0; i < 16; i += 2)
        {
            l ^= state[i];
            r ^= Mix(state, l);
            r ^= state[i + 1];
            l ^= Mix(state, r);
        }
        (left, right) = (r ^ state[17], l ^ state[16]);
    }

    private static uint Mix(uint[] state, uint x) =>
        ((state[Words + (x >> 24)] + state[Words + 256 + (x >> 16 & 255)]) ^ state[Words + 512 + (x >> 8 & 255)]) + state[Words + 768 + (x & 255)];
}
