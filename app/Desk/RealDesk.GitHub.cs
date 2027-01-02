namespace SshManager.Window;

/// <summary>Put a key into the account at GitHub, for a person who signs in there.</summary>
public sealed partial class RealDesk
{
    public bool CanSignInTo(GitSite site) => pc.GitHubNumber.Length > 0 && GitSites.Find(site.Address)?.Name == "GitHub";

    public void OpenSignIn() => pc.Browse(GitHubSignIn.Page);

    public void OpenKeysAtGitHub() => pc.Browse(GitHubSignIn.KeysPage);

    public IGitHubWay SignInToGitHub() => new GitHubWay(this, new GitHubSignIn(pc.GitHubNumber, pc.Web));

    private sealed class GitHubWay(RealDesk desk, GitHubSignIn door) : IGitHubWay
    {
        public void Dispose() => door.Dispose();

        public Task<string> Ask(bool login, bool sign, CancellationToken stop) => OnTheWay(() => InWords(() => door.Ask(login, sign, stop)));

        public Task<string> Put(string key, bool login, bool sign, CancellationToken stop) => OnTheWay(() => InWords(async () =>
        {
            var shown = KeyIn(KeyNamed(desk.Entries, key).Current.Key!.Public) ?? throw new DeskProblem(T("The public half of {0} isn't known yet.", key));
            await door.Wait(stop).ConfigureAwait(false);
            try { return await door.Put(shown, key, login, sign, stop).ConfigureAwait(false); }
            finally { door.Dispose(); }
        }));

        private static async Task<string> InWords(Func<Task<string>> work)
        {
            try { return await work().ConfigureAwait(false); }
            catch (Problem problem)
            {
                throw new DeskProblem(problem.Reason switch
                {
                    Reason.Refused => T("GitHub didn't get your permission, so the key isn't there. Your account is as before."),
                    Reason.CodeOutdated => T("The code has ended. Get a new one."),
                    Reason.AlreadyThere => T("This key belongs to another account at GitHub. A key can be in one account only."),
                    Reason.KeyNotSupported => T("GitHub doesn't take this kind of key. Make a new one."),
                    Reason.NoAnswer => T("GitHub doesn't answer. Is this PC on the internet?"),
                    _ => T("GitHub didn't accept the sign-in. Copy the key yourself this time.")
                }, problem);
            }
        }
    }
}
