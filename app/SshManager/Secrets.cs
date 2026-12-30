using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>What a person types goes to the engine as its own kind of secret. Every copy on the way is wiped.</summary>
internal static class Secrets
{
    /// <summary>The secret of this field, which is empty after that.</summary>
    public static Secret Taken(this SecretField field) => field.Take().ForEngine();

    /// <summary>The secret of this field, which stays as it is.</summary>
    public static Secret Copied(this SecretField field) => field.Read().ForEngine();

    /// <param name="typed">It is wiped here.</param>
    public static Secret ForEngine(this Jsy.Desktop.Secret typed)
    {
        using (typed) return Secret.FromText(typed.Text);
    }

    /// <param name="kept">It is wiped here.</param>
    public static Jsy.Desktop.Secret ForWindow(this Secret kept)
    {
        char[] letters = GC.AllocateArray<char>(Encoding.UTF8.GetCharCount(kept.Bytes), pinned: true);
        try
        {
            Encoding.UTF8.GetChars(kept.Bytes, letters);
            return new(letters);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(letters.AsSpan()));
            kept.Dispose();
        }
    }
}
