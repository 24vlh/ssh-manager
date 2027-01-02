namespace SshManager;

/// <summary>Why an operation did not happen. The window and the command line have the words for each reason and the way out.</summary>
public enum Reason
{
    // The vault file
    NotAVault, MadeByNewerVersion, Damaged, WrongPassword, WrongRecoveryCode, NoRecoveryCode, CodeOutdated, NotTheSame, PasswordTooShort, PasswordTooCommon,
    KeyChangedElsewhere, NotInPlaceYet, InUse, CannotRead, CannotWrite, NotTheSameAfterWriting, ChangesTooOften, AlreadyThere, OtherVault, Missing, SeveralFound,
    // Key files
    NotAKey, KeyNeedsPassphrase, WrongPassphrase, KeyNotSupported, KeyDoesNotMatch, TooLarge, IsALink, NotText, NotInBackup, FileChanged, BelongsToOther, NoRightsThere,
    // Agent, SSH and Git
    Refused, NotReady, NameNotAllowed,
    // A server
    NoAnswer, ClosedAtOnce, OtherServerKey, LoginRefused, TakesNoPassword, NeedsMoreThanPassword, NoPlaceForKeys, OpensAllAdministrators,
    // A Linux on this PC
    NoSystemd, NoOpenssl, NoSshThere, LinkNotReachable, ChangedMeanwhile, PortTaken,
    // The start of the program itself
    CannotStart
}

/// <summary>An operation was refused or failed. Nothing was changed unless the reason says so.</summary>
public sealed class Problem(Reason reason, string detail = "", Exception? inner = null) : Exception($"{reason}{(detail.Length > 0 ? ": " + detail : "")}", inner)
{
    public Reason Reason { get; } = reason;

    /// <summary>A file name or a number. Never a secret, so it can stand in a log.</summary>
    public string Detail { get; } = detail;
}
