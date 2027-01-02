using System.Windows;

namespace SshManager.Window;

/// <summary>Shows the questions of the desk in front of everything.</summary>
public sealed class WindowQuestions : IQuestions
{
    private volatile MainWindow? window;

    /// <summary>What the desk says goes to the thread of the window. After the end of the program nobody is there any more.</summary>
    public static void OnTheWindow(Action run) => Application.Current?.Dispatcher.InvokeAsync(run);

    /// <summary>Questions that lead into the window go to this one.</summary>
    public void Serve(MainWindow window) => this.window = window;

    /// <summary>The program started only because somebody needs a key. The first question says so.</summary>
    public bool WasClosed { get; set; }

    public async Task Locked(Asker asker, string where, string key, CancellationToken stop)
    {
        bool first = WasClosed;
        WasClosed = false;
        if (window is { } open) await Questions.Locked(open.Desk, asker, where, key, first).Ask(stop).ConfigureAwait(false);
    }

    public async Task LockedKey(Asker asker, string where, string key, string id, CancellationToken stop)
    {
        if (window is { } open) await Questions.Unlock(open.Desk, asker, where, key, id).Ask(stop).ConfigureAwait(false);
    }

    public async Task Passphrase(Asker asker, string? where, string key, Func<Secret, bool, Task<bool>> isRight, CancellationToken stop) =>
        await Questions.Passphrase(key, asker, where, async (typed, keep) =>
        {
            using var secret = typed.ForEngine();
            return await isRight(secret, keep);
        }).Ask(stop).ConfigureAwait(false);

    public async Task<Allowed> Use(Asker asker, string where, string proof, string key, WhyAsked why, bool mayStay, CancellationToken stop)
    {
        var (question, answers) = Questions.Use(key, asker, where, proof, why, mayStay);
        return answers[await question.Ask(stop).ConfigureAwait(false)];
    }

    public async Task<Allowed> Sign(Asker asker, string key, string person, WhyAsked why, CancellationToken stop) =>
        await Questions.Sign(key, asker, person, why).Ask(stop).ConfigureAwait(false) switch { 1 => Allowed.Once, 2 => Allowed.UntilLocked, _ => Allowed.No };

    public void NoKey(Asker asker, GitSite site) => OnTheWindow(() => _ = window?.AskAbout(site, asker));
}
