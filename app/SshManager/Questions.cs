using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>Small windows that come to the front because another program waits for an answer. Each one says who asks, from where, and for what.</summary>
internal static class Questions
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);

    /// <summary>What happens when nobody is there: the program is refused.</summary>
    private static Func<string, string> GetsNothing(Asker asker) => left => T("Without an answer in {0}, {1} gets no key.", left, asker.Then);

    private static Func<System.Windows.UIElement> Who(Asker asker) => () => new Fact(T("Who asks"), asker.Words);

    // Without a server it is a signature for Git.
    private static string Wants(Asker asker, string where) => where.Length > 0 ? T("{0} wants to reach {1}", asker.First, where) : T("{0} wants to sign a commit", asker.First);

    /// <summary>A program needs a key while the vault is locked.</summary>
    /// <param name="where">The server, or empty for a signature.</param>
    /// <param name="wasClosed">SSH Manager itself was closed until now.</param>
    public static Question Locked(IDesk desk, Asker asker, string where, string key, bool wasClosed = false) => new(Wants(asker, where), wasClosed ? T("SSH Manager was closed and has started for this. With the password of your vault, {0} goes on by itself, with the key {1}.", asker.Then, key) : T("Your vault is locked. With its password {0} goes on by itself, with the key {1}.", asker.Then, key), T("Not now"), T("Open the vault"))
    {
        Glyph = "key", Safe = 0, Within = Patience, TimeWords = GetsNothing(asker), Part = Who(asker),
        Secret = () => new SecretField(T("_Password of the vault {0}", desk.Now.Vault!.Name)),
        Check = async (_, typed, _) =>
        {
            using var password = typed.ForEngine();
            return await desk.Open(password) ? null : "";
        }
    };

    /// <summary>One key was locked by itself, and only the password of the vault unlocks it.</summary>
    /// <param name="asker">Null when the person wants it in the window, without a program that waits.</param>
    public static Question Unlock(IDesk desk, Asker? asker, string where, string key, string id) => new(asker is null ? T("Unlock the key {0}", key) : Wants(asker, where),
        asker is null ? T("Programs can then use it again while the vault is open.") : T("You have locked the key {0}. With the password of your vault it is unlocked, and {1} goes on by itself.", key, asker.Then), T("Not now"), T("Unlock the key"))
    {
        Glyph = "key", Safe = 0, Within = Patience, TimeWords = asker is null ? null : GetsNothing(asker), Part = asker is null ? null : Who(asker),
        Secret = () => new SecretField(T("_Password of the vault {0}", desk.Now.Vault!.Name)),
        Check = async (_, typed, _) =>
        {
            using var password = typed.ForEngine();
            return await desk.UnlockKey(id, password) ? null : "";
        }
    };

    /// <summary>Git wants to log in, and the site knows none of the keys. The way there needs a browser and more than a moment, so it goes on in the window.</summary>
    public static Question NoKey(GitSite site, Asker asker) => new(T("{0} wants to reach {1}", asker.First, site.Name), T("{0} knows none of your keys yet, so {1} can't go on. We show you how it gets one. Then you start {1} once more.", site.Name, asker.Then), T("Not now"), T("Show me how"))
    {
        Glyph = "key", Safe = 0, Within = Patience, TimeWords = left => T("This window closes by itself in {0}.", left), Part = Who(asker)
    };

    /// <summary>The key has a passphrase that the vault doesn't have.</summary>
    /// <param name="isRight">Whether it opens the key. The last answer also keeps it.</param>
    public static Question Passphrase(string key, Asker asker, string? where, Func<Jsy.Desktop.Secret, bool, Task<bool>> isRight) => new(T("The key {0} needs its passphrase", key), where is null ? T("Before its file goes, we try whether the key in your vault works.") : T("{0} with it.", Wants(asker, where)), T("Not now"), T("Use it once"), T("Keep the passphrase"))
    {
        Glyph = "key", Safe = 0, Within = Patience, TimeWords = where is null ? left => T("Without an answer in {0}, the file stays.", left) : GetsNothing(asker), Part = where is null ? null : Who(asker),
        Secret = () => new SecretField(T("_Passphrase of {0}", key)),
        Check = async (answer, typed, _) => await isRight(typed, answer == 2) ? null : T("This isn't the passphrase of this key.")
    };

    /// <summary>The key is asked for in a way that nobody can take for granted.</summary>
    /// <param name="server">The server, by the key with which it proved itself.</param>
    /// <param name="proof">That key, when the server isn't in the list. Otherwise empty.</param>
    /// <returns>The question, and what each of its answers means.</returns>
    public static (Question Question, Allowed[] Answers) Use(string key, Asker asker, string server, string proof, WhyAsked why, bool mayStay)
    {
        string title = T("{0} wants to use the key {1} at {2}", asker.First, key, server);
        // The person has set this up, or knows the server. So yes is the usual answer.
        string known = why switch { WhyAsked.EachTime => T("You want to be asked each time."), WhyAsked.OtherKey => T("In your list you go to {0} with another key or another login.", server), _ => "" };
        if (known.Length > 0)
            return mayStay
                ? (new(title, known, T("Deny"), T("Allow until I lock"), T("Allow once")) { Glyph = "key", Safe = 0, Within = Patience, TimeWords = GetsNothing(asker), Part = Who(asker) }, [Allowed.No, Allowed.UntilLocked, Allowed.Once])
                : (new(title, known, T("Deny"), T("Allow once")) { Glyph = "key", Safe = 0, Within = Patience, TimeWords = GetsNothing(asker), Part = Who(asker) }, [Allowed.No, Allowed.Once]);
        string doubt = why switch
        {
            WhyAsked.HandedOn => T("A server where you are logged in asks for it. Allow it only if you are going on from there yourself right now."),
            WhyAsked.OldProgram => T("This is an older ssh, which can't say whether a server asks through it. Allow it only if you are connecting yourself right now."),
            _ => T("Allow it only if you are connecting to this server yourself right now.")
        };
        // No answer is recommended but the refusal, and a yes counts only once.
        return (new(title, doubt, T("Allow once"), T("Deny")) { Glyph = "warning", Safe = 1, Within = Patience, TimeWords = GetsNothing(asker), Part = proof.Length == 0 ? Who(asker) : () => new Stack(new Fact(T("Who asks"), asker.Words), new Fingerprint(T("Its server key"), proof) { IsShort = true }) }, [Allowed.Once, Allowed.No]);
    }

    /// <summary>The first signature with a key after each unlock, for each place, or every one when the person wants that.</summary>
    public static Question Sign(string key, Asker asker, string person, WhyAsked why) => new(T("Git wants to sign as {0}", person), (why == WhyAsked.EachTime ? T("You want to be asked each time.") : T("It is the first time since you opened the vault.")) + " " + T("Whoever sees the signature takes the commit for yours. If you deny it, Git makes no commit."), T("Deny"), T("Allow once"), T("Allow until I lock"))
    {
        Glyph = "signature", Safe = 0, Within = Patience, TimeWords = left => T("Without an answer in {0}, Git makes no commit.", left), Part = () => new Stack(new Fact(T("Who asks"), asker.Words), new Fact(T("Key"), key))
    };
}
