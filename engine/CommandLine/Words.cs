namespace SshManager.CommandLine;

/// <summary>What a person reads for each reason, with the way out.</summary>
internal static class Words
{
    public static string Of(Problem problem)
    {
        string about = problem.Detail.Length > 0 ? $" ({problem.Detail})" : "";
        return problem.Reason switch
        {
            Reason.NotAVault => "This file is not a vault.",
            Reason.MadeByNewerVersion => "A newer version of SSH Manager made this vault. Use that version.",
            Reason.Damaged => "The file is damaged or was changed. Open a backup.",
            Reason.WrongPassword => "This password doesn't open the vault.",
            Reason.WrongRecoveryCode => problem.Detail.Length > 0 ? $"Check these groups of the recovery code: {problem.Detail}." : "This recovery code doesn't open the vault. Perhaps a newer one was made.",
            Reason.NoRecoveryCode => "This vault has no recovery code.",
            Reason.CodeOutdated => "The vault got another password or recovery code meanwhile. The code that you wrote down opens nothing. Make a new one.",
            Reason.NotTheSame => "The two entries differ. Nothing was changed.",
            Reason.PasswordTooShort => $"The password needs at least {PasswordRules.Least} characters.",
            Reason.PasswordTooCommon => "This password is easy to guess. Use several words that don't belong together.",
            Reason.NotInPlaceYet => "This was being set when the program stopped, so it doesn't count. The password or the code from before still opens the vault.",
            Reason.KeyChangedElsewhere => "The vault got a new password on another PC. Open it again with that one.",
            Reason.InUse => "Another program is using it. Try again in a moment.",
            Reason.CannotRead => $"Can't read this file{about}.",
            Reason.CannotWrite => $"Can't write here{about}. Nothing was changed.",
            Reason.NotTheSameAfterWriting => $"The drive didn't keep what was written{about}. Use another drive.",
            Reason.ChangesTooOften => "Another program keeps changing the vault. Close it and try again.",
            Reason.AlreadyThere => $"This is already there{about}. Nothing was changed.",
            Reason.OtherVault => "Another vault lies under this name now. Nothing was changed.",
            Reason.Missing => $"Not found{about}.",
            Reason.SeveralFound => $"Several have this name{about}. Use the ID that \"sshm list\" shows.",
            Reason.NotAKey => $"This is not a private key{about}.",
            Reason.KeyNeedsPassphrase => "This key file has a passphrase.",
            Reason.WrongPassphrase => "This passphrase doesn't open the key file.",
            Reason.KeyNotSupported => $"The app can keep this key, but not use it{about}.",
            Reason.KeyDoesNotMatch => $"The private and the public key don't belong together{about}.",
            Reason.TooLarge => "This is too large.",
            Reason.ClosedAtOnce => $"The server closed the connection before it said what it is{about}. After several failed logins many servers do that for some minutes. If none failed, look whether the port is right.",
            Reason.NoSystemd => "This Linux runs without systemd, which has to start the way to your keys.",
            Reason.NoSshThere => "This Linux has no ssh yet. Install the package openssh-client or openssh-clients.",
            Reason.LinkNotReachable => "This Linux can't start Windows programs or doesn't see the drive with your user folder.",
            Reason.ChangedMeanwhile => "Another program changed the file at the same moment. Try again.",
            Reason.OpensAllAdministrators => "On this Windows server the key would open every account of an administrator.",
            Reason.NotText => "The text from the other program is not UTF-8, so nobody could type it again later.",
            Reason.NotInBackup => $"The backup doesn't have this key{about}. Make a new backup first.",
            Reason.IsALink => $"This is only a link to a file in another place{about}. Decide there.",
            Reason.NoRightsThere => $"This place protects no file{about}, as most USB sticks. Everybody who gets hold of it there could use the key. Nothing was written. Take a folder on a drive of this PC. The window of SSH Manager can do it all the same, after a question.",
            Reason.FileChanged => $"This is another file now{about}. Nothing was changed.",
            Reason.BelongsToOther => $"This belongs to another account{about}. Nothing was changed.",
            Reason.NameNotAllowed => $"SSH can't use this{about}. Use letters, digits, dots and dashes.",
            Reason.NotReady => $"It didn't answer in time{about}.",
            Reason.CannotStart => $"Windows didn't let this program start{about}. Nothing was opened or changed. Try again.",
            _ => "This was refused."
        };
    }

    public static string Of(AgentClient client) => $"{(client.Program.Length > 0 ? client.Program : "A program")} in {client.Place}";

    public static string Of(OnDrive vault) => vault switch
    {
        OnDrive.Gone => "The vault is not there any more. Its keys work until you end this program. Put the vault back or open a backup.",
        OnDrive.Broken => "The file of the vault is broken now. Its keys work until you end this program. Open a backup.",
        OnDrive.CannotRead => "The vault can't be read at the moment. Its keys still work.",
        _ => "The vault is there again."
    };

    public static string Of(AgentReason reason) => reason switch
    {
        AgentReason.OwnServer => "its own server",
        AgentReason.GitWasAllowed or AgentReason.AllowedUntilLocked => "allowed until locked",
        AgentReason.KeyAsksEveryTime => "this key asks every time",
        AgentReason.OtherServer => "a server that is not in the list",
        AgentReason.OtherLogin => "another login name on this server",
        AgentReason.OtherKey => "another key than the one of this server",
        AgentReason.OldProgram => "an old ssh, which can't say whether it hands the key on",
        AgentReason.ServerNotNamed => "the program doesn't say for which server",
        AgentReason.Forwarded => "handed on by a server",
        AgentReason.FirstGitSignature => "a signature for Git",
        AgentReason.NotAllowedToForward => "handed on by a server that may not do this",
        AgentReason.NotALogin => "not a login",
        AgentReason.NotForGit => "not a signature for Git with the chosen key",
        AgentReason.WrongSession => "another connection than the proven one",
        AgentReason.BrokenConnection => "a false proof",
        AgentReason.UnknownKey => "a key that is not in the vault",
        AgentReason.TooWeak => "a method that is too weak",
        AgentReason.AskedRecently => "denied a moment ago",
        AgentReason.Denied => "denied",
        AgentReason.GaveUp => "the program ended before the answer",
        AgentReason.NoPassphrase => "no passphrase",
        AgentReason.Paused => "Windows is locked",
        AgentReason.Locked => "the vault is locked",
        AgentReason.KeyLocked => "this key is locked",
        _ => "the key can't sign"
    };

    public const string SomebodyServes = "SSH Manager lets ssh use its keys already, or another \"sshm serve\" does. Close it first, or work with its window.";
    public const string SomebodyTookOver = "Another program serves ssh now, probably the window of SSH Manager. This one ends and changes nothing.";

    public static string Version => System.Reflection.Assembly.GetExecutingAssembly().GetCustomAttributes(false).OfType<System.Reflection.AssemblyInformationalVersionAttribute>().First().InformationalVersion.Split('+')[0];

    public static string Usage => $"SSH Manager {Version}, command line\n\n{Commands}";

    private const string Commands = """
        sshm create VAULT                       make a new vault
        sshm list VAULT                         show keys and servers
        sshm add VAULT FILE_OR_FOLDER...        copy key files into the vault
        sshm config VAULT [FOLDER]              copy the servers of an SSH configuration into the vault
        sshm new VAULT NAME [ed25519|rsa|ecdsa] make a key. You choose its passphrase, or none
        sshm passphrase VAULT KEY               show the passphrase that the vault keeps for a key
        sshm server VAULT NAME LOGIN@ADDRESS[:PORT] KEY   add a server
        sshm set VAULT KEY ask always|elsewhere     ask before every use, or only away from its own servers
        sshm set VAULT SERVER forward yes|no    may programs on this server ask for your keys?
        sshm get VAULT KEY FOLDER               write the original files of a key
        sshm get VAULT KEY FOLDER putty         write it as a new file for PuTTY, WinSCP and FileZilla
        sshm remove VAULT NAME                  remove a key or a server
        sshm check VAULT                        open every file and prove every key
        sshm backup VAULT FOLDER                make a backup and prove it
        sshm compare VAULT OTHER [NAME...]      show what differs, or take these entries over
        sshm password VAULT                     change the password
        sshm code VAULT                         make a recovery code
        sshm recover VAULT                      choose a new password with the recovery code
        sshm serve VAULT [--git KEY]            let ssh and Git use the keys until you press Ctrl+C

        Passwords are typed and not shown. When the input comes from a program, each one is a line.
        The result is 0 when it was done, 1 when it was refused, and 2 when the command wasn't understood.
        """;
}
