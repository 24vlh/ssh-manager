namespace SshManager.Window;

/// <summary>What the desk needs from the PC around it. A test brings one of its own, so it never touches the settings of the person who runs it.</summary>
public interface IComputer
{
    /// <summary>The name of this PC, as the person sees it in Windows.</summary>
    string Name { get; }
    /// <summary>The login name of this account.</summary>
    string User { get; }
    /// <summary>The folder .ssh of this account. It may not be there yet.</summary>
    string SshFolder { get; }
    /// <summary>Where the app keeps what belongs to this PC.</summary>
    string DataFolder { get; }
    /// <summary>Where a new vault lies when the person chooses nothing else.</summary>
    string VaultFolder { get; }
    /// <summary>The full path of the ssh that terminals use, or null when there is none.</summary>
    string? Ssh { get; }
    /// <summary>The full path of Git, or null when it isn't installed.</summary>
    string? Git { get; }
    /// <summary>The full path of ssh-link beside the app, or null.</summary>
    string? Link { get; }

    /// <summary>The full path of the app itself, or null when nobody can start it.</summary>
    string? Program { get; }

    /// <summary>Let the programs of this account reach the agent.</summary>
    /// <param name="bridge">The full path of the ssh-link that speaks for a Linux.</param>
    IDoor Open(Agent agent, string bridge);

    /// <summary>The Linux systems of this account. Looking starts none of them.</summary>
    IReadOnlyList<LinuxHere> Linuxes { get; }
    /// <summary>Run a script in a Linux. That starts it when it isn't running. A script and its answer can hold a private key, so neither becomes text.</summary>
    /// <param name="name">A Linux for its usual login, or a certain login of it, see <see cref="LinuxName"/>.</param>
    /// <returns>The answer belongs to whoever asked.</returns>
    Task<(int Code, Secret Said)> InLinux(string name, Secret script, CancellationToken stop);
    /// <summary>The names of those that run now. It starts none.</summary>
    Task<IReadOnlyList<string>> RunningLinuxes(CancellationToken stop);
    /// <summary>Let a script in the home of this login go on by itself, also after the app has ended. WSL stops a Linux some seconds after the last program that Windows started there. Nobody waits for it.</summary>
    void Hold(string name, string script);
    /// <summary>Run the ssh of this account with these words, without a terminal and without a question.</summary>
    /// <returns>Everything it said.</returns>
    Task<string> AskSsh(IReadOnlyList<string> words, CancellationToken stop);

    /// <summary>Run the Git of this account in a folder, without a terminal. It can wait for an answer of the person in the window of the app.</summary>
    /// <returns>The code with which it ended, and everything it said.</returns>
    Task<(int Code, string Said)> AskGit(string folder, IReadOnlyList<string> words, CancellationToken stop);

    /// <summary>The app runs with the rights of an administrator and the other programs of the person don't. Then Windows lets nobody drop a file on it.</summary>
    bool IsRaised { get; }
    /// <summary>A connection to the agent that Windows brings along, or null while it doesn't run.</summary>
    Task<Stream?> WindowsAgent(CancellationToken stop);

    /// <summary>The app starts when the person signs in, without its window.</summary>
    /// <param name="waits">A starter on this PC waits for the drive of the app. On a drive that is always there it isn't needed and goes.</param>
    void StartWithWindows(bool starts, bool waits = false);
    /// <summary>The drive on which the app itself lies, for example "E:".</summary>
    (string Name, DriveKind Kind) AppDrive { get; }
    /// <summary>Open a page in the browser of the person.</summary>
    void Browse(string address);
    /// <summary>The number of SSH Manager at GitHub, or nothing while it isn't registered there.</summary>
    string GitHubNumber => GitHubSignIn.Registered;
    /// <summary>What a test answers in place of GitHub. Null for the real way.</summary>
    HttpMessageHandler? Web => null;
    /// <summary>Open a terminal in which ssh runs with these words.</summary>
    void Terminal(IReadOnlyList<string> words);

    /// <summary>Windows is locked, so nobody can answer.</summary>
    bool IsLocked { get; }
    /// <summary>For how long nobody has touched keyboard and mouse.</summary>
    TimeSpan Alone { get; }
    /// <summary>Windows was locked, or the PC goes to sleep. It can come from any thread.</summary>
    event Action? Locked;

    /// <summary>The drive of this path goes away again, for example a USB stick.</summary>
    bool GoesAway(string path);
    /// <summary>The drive of this path when it is away or locked now, for example "E:". Otherwise null.</summary>
    string? Away(string path);
}

/// <summary>Whether a drive is there when somebody signs in.</summary>
public enum DriveKind { Fixed, Removable, Network, BitLocker }

/// <param name="Id">Another one after somebody removed this Linux and installed it again under the same name.</param>
public sealed record LinuxHere(string Name, string Id);

/// <summary>The way of other programs to the agent. It closes when it is disposed.</summary>
public interface IDoor : IAsyncDisposable
{
    /// <summary>The address for the configuration of ssh.</summary>
    string Address { get; }
}
