using System.Security.Cryptography;
using System.Text;

namespace SshManager;

/// <summary>
/// The code on paper that opens a vault without its password: seven groups of five characters. The fifth character of a group checks the other four and the
/// place of the group, so a misread or swapped group is named before anything is tried. The other 28 characters are 140 random bits.
/// </summary>
public static class RecoveryCode
{
    public const int Groups = 7, Size = 5;
    public const string Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>A new code, for example "K7QM4-2VXRH-…", as characters that the caller clears.</summary>
    public static char[] Make()
    {
        using var random = Secret.Random(Groups * 4);
        char[] code = GC.AllocateArray<char>(Groups * 6 - 1, pinned: true);
        for (int group = 0; group < Groups; group++)
        {
            for (int i = 0; i < 4; i++) code[group * 6 + i] = Letters[random.Bytes[group * 4 + i] & 31];
            code[group * 6 + 4] = Check(code.AsSpan(group * 6, 4), group);
            if (group < Groups - 1) code[group * 6 + 5] = '-';
        }
        return code;
    }

    /// <summary>Which groups are not right as typed, counted from 1. Empty means that the code is complete and every group fits.</summary>
    public static IReadOnlyList<int> Wrong(ReadOnlySpan<char> typed)
    {
        char[] clean = Clean(typed, out int length);
        try { return [.. Enumerable.Range(0, Groups).Where(group => length < (group + 1) * 5 || !IsRight(clean.AsSpan(group * 5, 5), group) || length > Groups * 5).Select(group => group + 1)]; }
        finally { Array.Clear(clean); }
    }

    /// <summary>Can this group stand at this place? It says so while somebody types, before the rest of the code is there.</summary>
    /// <param name="group">Counted from 1.</param>
    public static bool CanBe(int group, ReadOnlySpan<char> typed)
    {
        char[] clean = Clean(typed, out int length);
        try { return length == 5 && IsRight(clean.AsSpan(0, 5), group - 1); }
        finally { Array.Clear(clean); }
    }

    /// <summary>The person read this group back from the paper. Small letters, spaces and the usual mix-ups count as right, as they do when the whole code is typed.</summary>
    /// <param name="group">Counted from 1.</param>
    public static bool IsGroup(ReadOnlySpan<char> code, int group, ReadOnlySpan<char> typed)
    {
        char[] whole = Clean(code, out _), clean = Clean(typed, out int length);
        try { return length == 5 && clean.AsSpan(0, 5).SequenceEqual(whole.AsSpan((group - 1) * 5, 5)); }
        finally { Array.Clear(whole); Array.Clear(clean); }
    }

    /// <summary>The 28 characters without the check characters, in capitals. This is what the vault is opened with.</summary>
    internal static Secret Read(ReadOnlySpan<char> typed)
    {
        if (Wrong(typed) is { Count: > 0 } wrong) throw new Problem(Reason.WrongRecoveryCode, string.Join(" ", wrong));
        char[] clean = Clean(typed, out _);
        try
        {
            var secret = new Secret(Groups * 4);
            for (int group = 0; group < Groups; group++) Encoding.ASCII.GetBytes(clean.AsSpan(group * 5, 4), secret.Bytes[(group * 4)..]);
            return secret;
        }
        finally { Array.Clear(clean); }
    }

    // Small letters count, spaces and dashes don't. O is read as 0, I and L as 1, because these letters are not in the alphabet. Anything else stays and is found wrong.
    private static char[] Clean(ReadOnlySpan<char> typed, out int length)
    {
        char[] clean = GC.AllocateArray<char>(typed.Length + Groups * 5, pinned: true);
        length = 0;
        foreach (char letter in typed)
        {
            if (char.IsWhiteSpace(letter) || letter is '-' or '–' or '—') continue;
            clean[length++] = char.ToUpperInvariant(letter) switch { 'O' => '0', 'I' or 'L' => '1', var other => other };
        }
        return clean;
    }

    private static bool IsRight(ReadOnlySpan<char> five, int group) => Check(five[..4], group) == five[4];

    // Weights in the field of 32 elements: every single wrong character and every two swapped ones change the result.
    private static char Check(ReadOnlySpan<char> four, int group)
    {
        int sum = group;
        for (int i = 0; i < 4; i++)
        {
            int value = Letters.IndexOf(four[i]);
            if (value < 0) return '\0';
            for (int times = 0; times <= i; times++) value = (value << 1) ^ (value >= 16 ? 0b100101 : 0);
            sum ^= value;
        }
        return Letters[sum];
    }
}
