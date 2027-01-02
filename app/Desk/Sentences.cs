namespace SshManager.Window;

/// <summary>What a person reads for each reason: what happened, how things are now, and what to do.</summary>
internal static class Sentences
{
    public static DeskProblem Of(Problem problem) => problem.Reason == Reason.NoRightsThere ? new NoRightsProblem(Words(problem), problem) : new DeskProblem(Words(problem), problem);

    /// <summary>Why a key in a backup doesn't work. The usual words for a damaged file send the person to a backup, and that is where they already are.</summary>
    public static string InBackup(Problem problem) => problem.Reason == Reason.Damaged ? T("Its file is damaged.") : Words(problem);

    /// <summary>The detail of a problem with something of Windows.</summary>
    public const string SshOfWindows = "windows-ssh", StartList = "windows-start", ItsProgram = "its-program";

    private static string Words(Problem problem)
    {
        // What has no name of its own is put into words here and not where it failed, so it follows the language of the person.
        string it = problem.Detail switch { SshOfWindows => T("The ssh of Windows"), StartList => T("the list of programs that start with Windows"), ItsProgram => T("The program for it"), var said => said };
        return problem.Reason switch
        {
            Reason.NotAVault => T("{0} is not a vault. Choose a file that ends with .sshvault.", it),
            Reason.MadeByNewerVersion => T("A newer SSH Manager made this vault. Open it with that one."),
            Reason.Damaged => T("This file is damaged. We changed nothing on it. Open a backup."),
            Reason.WrongPassword => T("This password doesn't open it."),
            Reason.WrongRecoveryCode => T("This recovery code doesn't open the vault."),
            Reason.NoRecoveryCode => T("This vault has no recovery code."),
            Reason.CodeOutdated => T("The vault got another password or code in the meantime, so this code opens nothing. Make a new one."),
            Reason.PasswordTooShort => T("The password needs at least {0} letters.", PasswordRules.Least),
            Reason.PasswordTooCommon => T("This password is easy to guess. Take several words that don't belong together."),
            Reason.NotInPlaceYet => T("This was just being set when the app or the PC stopped, so it doesn't count yet. What you had before still opens the vault. Use that, and then change it again."),
            Reason.KeyChangedElsewhere => T("The vault has another password or recovery code since then. Lock it and open it again."),
            Reason.OtherVault => T("Another vault lies in this place now. Nothing was changed."),
            Reason.InUse when it == "git" => T("Another program is changing the settings of Git right now."),
            Reason.InUse => T("Another program is using {0}. Close it there and try again.", Or(it, T("the file"))),
            Reason.CannotRead when it == "git" => T("Git can't read its own settings, because a line in them is wrong. git config --list in a terminal says which one."),
            Reason.CannotRead when it == "uses" => T("The list of uses can't be read. Is its drive connected?"),
            Reason.CannotRead => T("{0} can't be read. Is its drive connected?", Or(it, T("The file"))),
            Reason.CannotWrite when it == "git" => T("Git can't write its settings. Is there room, and may you write there?"),
            Reason.CannotWrite => T("Nothing can be written to {0}. Is there room, and may you write there? Nothing was changed.", Or(it, T("this place"))),
            Reason.NotTheSameAfterWriting => T("The drive didn't keep what we wrote. Use another drive."),
            Reason.ChangesTooOften => T("Another program keeps changing the vault. Close it and try again."),
            Reason.AlreadyThere => T("{0} is there already. We never replace a file. Choose another name or folder.", Or(it, T("A file with this name"))),
            Reason.Missing => T("{0} isn't there any more.", Or(it, T("The file"))),
            Reason.SeveralFound => T("Several have the name {0}.", it),
            Reason.NotAKey => T("{0} is not a private key.", Or(it, T("This file"))),
            Reason.KeyNeedsPassphrase => T("{0} needs its passphrase.", Or(it, T("This key"))),
            Reason.WrongPassphrase => T("This isn't the passphrase of this key."),
            Reason.KeyNotSupported => T("SSH Manager can keep {0} but not use it.", Or(it, T("this key"))),
            Reason.KeyDoesNotMatch => T("The two halves of {0} don't belong together. Nothing was changed.", Or(it, T("this key"))),
            Reason.TooLarge => T("{0} is too large.", Or(it, T("This file"))),
            Reason.IsALink => T("{0} is only a link to a file in another place. Nothing was deleted.", it),
            Reason.NotTheSame => T("{0} isn't the file that your vault has. Nothing was deleted.", it),
            Reason.NotText => T("This can't be shown as text."),
            Reason.NotInBackup => T("No backup has {0} as it is now. Back up first. Nothing was deleted.", it),
            Reason.NoOpenssl => T("openssl is missing in this Linux. Without it the passphrase can't be kept there encrypted. Install openssl, or choose another time."),
            Reason.NotReady => T("{0} didn't answer in time. Try again.", Or(it, T("The program"))),
            Reason.NameNotAllowed => it switch
            {
                "name" => T("ssh can't use this name. Take letters, digits, dots and dashes, without spaces."),
                "address" => T("This is not an address that can be used here."),
                "login" => T("This login name can't be used here."),
                "port" => T("A port is a number from 1 to 65535."),
                "comment" => T("ssh or Git can't use a sign in this comment."),
                "path" or "folder" => T("ssh or Git can't use a sign in the name of this folder."),
                _ => T("ssh or Git can't use a sign in this name.")
            },
            Reason.NoAnswer => T("{0} doesn't answer. Is it switched on, and is this PC in the right network?", it),
            Reason.ClosedAtOnce => T("{0} ended the connection before it said anything. After a few failed logins many servers do that for some minutes.", it),
            Reason.OtherServerKey => T("{0} shows another key than before. We stopped before anything was sent.", it),
            Reason.LoginRefused => T("{0} doesn't let you in with this login.", it),
            Reason.TakesNoPassword => T("{0} takes no passwords. Let somebody else put the key there.", it),
            Reason.NeedsMoreThanPassword => T("{0} asks for more than the password. Put the key there by hand.", it),
            Reason.NoPlaceForKeys => it == "rights" ? T("The server doesn't let you write to your list of keys. Let whoever looks after it do that.") : T("The key can't be put on this server. Let whoever looks after it do that."),
            Reason.OpensAllAdministrators => T("On this Windows server the key would open the account of every administrator. Nothing was changed."),
            Reason.FileChanged => T("{0} is another file now than the one you saw. Nothing was changed. Look again.", Or(it, T("This"))),
            Reason.BelongsToOther => T("{0} belongs to another login. Only that one can change it.", Or(it, T("This file"))),
            Reason.NoRightsThere => T("This place protects no file, as most USB sticks and some network drives. Everybody who gets hold of {0} there can use the key. Nothing was written.", Or(it, T("the file"))),
            Reason.ChangedMeanwhile => T("Another program changed the settings at the same moment. Try again."),
            Reason.CannotStart => T("Windows didn't let SSH Manager start (error {0}). Nothing was opened or changed. Try again in a moment.", it),
            _ => T("This was refused. Nothing was changed.")
        };
    }

    /// <summary>What a Linux lacks. The window says what to do about it.</summary>
    public static string Of(LinuxNeeds needs, string linux) => needs switch
    {
        LinuxNeeds.Systemd => T("{0} runs without systemd, and nothing else there can lead ssh to your keys.", linux),
        LinuxNeeds.Ssh => T("There is no ssh in {0} yet.", linux),
        LinuxNeeds.Way => T("{0} can't start Windows programs, or it doesn't see your drive C:. So it doesn't reach SSH Manager.", linux),
        _ => T("{0} didn't answer in time.", linux)
    };

    public static LinuxNeeds NeedsOf(Reason reason) => reason switch
    {
        Reason.NoSystemd => LinuxNeeds.Systemd, Reason.NoSshThere => LinuxNeeds.Ssh, Reason.LinkNotReachable => LinuxNeeds.Way, Reason.NotReady or Reason.CannotRead => LinuxNeeds.Answer, _ => LinuxNeeds.Nothing
    };

    /// <summary>What our own login has shown, which asks nobody.</summary>
    /// <param name="account">The name by which a site for Git knows the person, or empty.</param>
    public static string Of(LoginTest found, string server, string key, bool isGit, string account = "") => found switch
    {
        LoginTest.Works => account.Length > 0 ? T("It knows you as {0}, with the key {1}.", account, key) : isGit ? T("It knows your key {0}.", key) : T("It lets you in with the key {0}.", key),
        LoginTest.KnowsKey => T("It takes the key {0}. We stopped there, because only you know its passphrase.", key),
        LoginTest.TakesNoKey => isGit ? T("It doesn't know the key {0} yet. Its public half belongs on the page of the site.", key) : T("It doesn't take the key {0}. Press Connect, and we put the key there.", key),
        LoginTest.NoKey => T("Nobody has chosen a key for it that is in your vault. Press Connect, or choose one in its details."),
        LoginTest.NotCompared => T("Nobody has compared its server key yet. Press Connect and look at it."),
        LoginTest.OtherServerKey => T("It shows another server key than before. We stopped before anything was sent."),
        LoginTest.NoAnswer => T("It doesn't answer. Is it switched on, and is this PC in the right network?"),
        _ => T("It ended the connection before it said anything. After a few failed logins many servers do that for some minutes.")
    };

    /// <summary>What a login that asks nobody has shown.</summary>
    /// <param name="key">The name of the key that the server took, or empty.</param>
    public static string Of(AccessResult result, string server, string key, FilePlace from)
    {
        string where = result.Server.Length > 0 && !server.Contains(result.Server, StringComparison.Ordinal) ? $"{server} ({result.Server})" : server;
        string words = result.Kind switch
        {
            Access.Opens => key.Length > 0 ? T("{0} let you in with {1}.", where, key) : T("{0} let you in.", where),
            Access.NeedsPassphrase => T("{0} takes {1}, and ssh has to ask for its passphrase first. In a terminal it does that.", where, key),
            Access.Refused => T("{0} answers and takes none of the keys. Put the public half of one there.", where),
            Access.UnknownServer => T("Nobody has compared the key of {0} yet. Connect to it once and compare it.", where),
            Access.OtherServerKey => T("{0} shows another key than before. ssh stopped before anything was sent.", where),
            Access.NoSuchServer => T("There is no server with the name {0}. Is it written correctly, and is this PC in the right network?", server),
            Access.NoAnswer => T("{0} doesn't answer. Is it switched on, and is this PC in the right network?", where),
            Access.ClosedAtOnce => T("{0} ended the connection before it said anything. After a few failed logins many servers do that for some minutes.", where),
            Access.BadSettings => T("ssh refuses its own settings there, so it reaches nobody. Its words name the file and the line."),
            Access.NoSsh => from.IsLinux ? T("There is no ssh in {0} yet.", from.Shown) : T("The ssh of Windows isn't installed. Add “OpenSSH Client” in the optional features of Windows."),
            _ => T("It didn't work, and ssh names no reason that we know. Its words are below.")
        };
        // A file that ssh refuses is the usual reason why a key that is there doesn't open anything.
        return result.Kind == Access.Opens || result.NotRead.Count == 0 ? words : words + " " + T("ssh could not use {0}. Repair it on the page “On this PC”.", string.Join(", ", result.NotRead));
    }

    /// <summary>What is wrong with a key file.</summary>
    public static string Of(FileTrouble trouble) => trouble switch
    {
        FileTrouble.OpenToOthers => T("Others can read it, so ssh refuses it"),
        FileTrouble.BadLines => T("Its lines end as in Windows, so ssh refuses it"),
        FileTrouble.NoHalf => T("Its public half is missing"),
        FileTrouble.OtherHalf => T("The public file beside it belongs to another key"),
        FileTrouble.OtherOwner => T("It belongs to another login"),
        _ => T("It is a link to a file in another place")
    };

    private static string Or(string it, string other) => it.Length > 0 ? it : other;

    /// <summary>Why a request got no key, for the list of uses.</summary>
    public static string Of(AgentReason reason) => reason switch
    {
        AgentReason.Denied => T("You said no"),
        AgentReason.GaveUp => T("The program ended before you answered"),
        AgentReason.AskedRecently => T("You had said no before"),
        AgentReason.Locked => T("The vault was locked"),
        AgentReason.KeyLocked => T("You had locked this key"),
        AgentReason.Paused => T("Windows was locked"),
        AgentReason.SwitchedOff => T("You had switched this Linux off"),
        AgentReason.NoPassphrase => T("Its passphrase was missing"),
        AgentReason.NotAllowedToForward => T("A server handed it on that may not do this"),
        AgentReason.UnknownKey => T("The key isn't in the vault"),
        AgentReason.NotForGit => T("Not a signature for a commit with your key"),
        AgentReason.WrongSession or AgentReason.BrokenConnection => T("Its proof of the server was false"),
        AgentReason.TooWeak => T("Its method is too weak"),
        AgentReason.NotALogin => T("It wasn't a login"),
        _ => T("The key could not sign")
    };

    public static string Of(PublicKey key) => key.Type switch
    {
        PublicKey.Ed25519 => "Ed25519",
        PublicKey.Rsa => "RSA " + key.Bits.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ when key.Type.StartsWith("ecdsa-", StringComparison.Ordinal) => "ECDSA " + key.Bits.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => key.Type
    };
}
