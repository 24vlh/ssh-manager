using System.Runtime.InteropServices;
using System.Text;

namespace SshManager.CommandLine;

/// <summary>Reads secrets without showing them and without leaving them in memory.</summary>
internal static class Keyboard
{
    /// <summary>
    /// What another program sends in the place of a person. It has to be UTF-8, whatever the console is set to: a letter that was read wrong would become part of a password
    /// that nobody can type. Windows PowerShell puts a mark before its text, which the reader takes away.
    /// </summary>
    private static readonly Lazy<StreamReader> Sent = new(() => new(Console.OpenStandardInput(), new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true));

    /// <summary>One line for a question. Empty at the end of the input.</summary>
    public static async Task<string> Line(CancellationToken stop)
    {
        try { return await (Console.IsInputRedirected ? Sent.Value : Console.In).ReadLineAsync(stop).ConfigureAwait(false) ?? ""; }
        catch (DecoderFallbackException error) { throw new Problem(Reason.NotText, "", error); }
    }

    public static Secret Secret(string words)
    {
        char[] typed = GC.AllocateArray<char>(1024, pinned: true);
        int length = 0;
        try
        {
            if (!Console.IsInputRedirected) Console.Error.Write(words + ": ");
            while (true)
            {
                char letter;
                if (Console.IsInputRedirected)
                {
                    int next = Sent.Value.Read();
                    if (next < 0 && length == 0) throw new Problem(Reason.Missing, words);
                    if (next is < 0 or '\n') break;
                    if ((letter = (char)next) == '\r') continue;
                }
                else
                {
                    var key = Console.ReadKey(true);
                    if (key.Key == ConsoleKey.Enter) break;
                    if (key.Key == ConsoleKey.Backspace) { length = Math.Max(0, length - 1); continue; }
                    if ((letter = key.KeyChar) < ' ') continue;
                }
                if (length == typed.Length) throw new Problem(Reason.TooLarge);
                typed[length++] = letter;
            }
            if (!Console.IsInputRedirected) Console.Error.WriteLine();
            return SshManager.Secret.FromText(typed.AsSpan(0, length));
        }
        catch (DecoderFallbackException error) { throw new Problem(Reason.NotText, "", error); }
        finally { Array.Clear(typed); }
    }

    /// <summary>A new password, typed twice and good enough.</summary>
    public static Secret NewPassword()
    {
        return Twice("New password", typed =>
        {
            char[] letters = Encoding.UTF8.GetChars(typed.Bytes.ToArray());
            try { if (PasswordRules.Refuses(letters) is { } reason) throw new Problem(reason); }
            finally { Array.Clear(letters); }
        });
    }

    /// <summary>The passphrase that a person chooses for a new key file. Nothing typed means none.</summary>
    public static Secret NewPassphrase(string key) => Twice($"Passphrase for the file of {key}, or nothing", _ => { });

    private static Secret Twice(string words, Action<Secret> check)
    {
        var first = Secret(words);
        try
        {
            if (first.Length == 0) return first;
            check(first);
            using var second = Secret("The same again");
            return first.Bytes.SequenceEqual(second.Bytes) ? first : throw new Problem(Reason.NotTheSame);
        }
        catch { first.Dispose(); throw; }
    }
}
