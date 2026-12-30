namespace SshManager;

/// <summary>
/// A recovery code on its way to paper. It opens nothing before <see cref="Vault.Keep"/>, and until then the code from before stays good.
/// So a power cut, a closed window or a change of mind never leaves a person with a dead paper and a code that nobody has seen.
/// </summary>
public sealed class NewRecoveryCode : IDisposable
{
    private readonly char[] letters;

    internal NewRecoveryCode(char[] letters, int number, DateTimeOffset at, VaultKey of, Door door, (VaultKey Key, Door Password)? next) =>
        (this.letters, Number, At, Of, Door, Next) = (letters, number, at, of, door, next);

    /// <summary>For the screen and the printer. They are cleared with this object.</summary>
    public ReadOnlySpan<char> Letters => letters;

    /// <summary>Both stand on the paper, so that an old one is recognised.</summary>
    public int Number { get; }
    public DateTimeOffset At { get; }

    /// <summary>The key that the vault had when the code was made. With another one the code is out of date.</summary>
    internal VaultKey Of { get; }
    internal Door Door { get; }
    /// <summary>There was a code before, so the vault gets this key together with the new one. Somebody may have the old paper.</summary>
    internal (VaultKey Key, Door Password)? Next { get; private set; }

    /// <summary>The person has given it up, or a lock took it. It can't be kept any more.</summary>
    internal bool IsOver { get; private set; }

    public void Dispose()
    {
        IsOver = true;
        Array.Clear(letters);
        Next?.Key.Dispose();
        Next = null;
    }
}
