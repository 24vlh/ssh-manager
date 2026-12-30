namespace SshManager;

/// <summary>What a password of a vault must have. The file can be copied, so a guessable password is no protection.</summary>
public static class PasswordRules
{
    public const int Least = 12;

    private static readonly string[] Common =
    [
        "password", "passwort", "parola", "qwertyuiop", "qwertzuiop", "asdfghjkl", "zxcvbnm", "yxcvbnm", "qwerty", "qwertz", "asdfgh", "1234567890", "123456789", "12345678",
        "1234567", "123456", "12345", "1234", "abcdef", "abcd", "abc", "123", "111", "000", "letmein", "welcome", "bunvenit", "admin", "administrator", "root", "iloveyou",
        "dragon", "monkey", "football", "baseball", "sunshine", "princess", "master", "login", "secret", "changeme", "default", "test", "user", "sshmanager", "sshvault", "vault"
    ];

    /// <summary>Why this password is refused, or null when it is good enough.</summary>
    public static Reason? Refuses(ReadOnlySpan<char> password)
    {
        if (password.Length < Least) return Reason.PasswordTooShort;
        char[] left = GC.AllocateArray<char>(password.Length, pinned: true);
        try
        {
            for (int i = 0; i < left.Length; i++) left[i] = char.ToLowerInvariant(password[i]) switch { '@' => 'a', '$' => 's', '!' => 'i', var other => other };
            var rest = left.AsSpan();
            // Take the well-known parts out. What remains has to carry the password.
            foreach (string part in Common)
                for (int at = rest.IndexOf(part); at >= 0; at = rest.IndexOf(part)) { rest[(at + part.Length)..].CopyTo(rest[at..]); rest = rest[..^part.Length]; }
            int different = 0;
            for (int i = 0; i < rest.Length; i++) if (!rest[..i].Contains(rest[i])) different++;
            return different < 5 ? Reason.PasswordTooCommon : null;
        }
        finally { Array.Clear(left); }
    }
}
