using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SshManager;

/// <summary>One setting of Git that the app changed.</summary>
/// <param name="Before">What the person had. Null means that it wasn't set.</param>
/// <param name="Ours">
/// What the app wrote. Any other value is the person's own, and nobody touches it. While the app writes, these are two, the one from the last time and the next one, because a stop can come before or after the change.
/// </param>
public sealed record GitSetting(string? Before, string[] Ours);

/// <summary>Every setting that the app has changed, by its name. One that was given back isn't in it any more.</summary>
public sealed record GitBefore(Dictionary<string, GitSetting> Settings);

[JsonSerializable(typeof(GitBefore))]
internal sealed partial class GitJson : JsonSerializerContext;

/// <summary>In this folder and everything below it the person is another one in Git.</summary>
/// <param name="Folder">The full path.</param>
/// <param name="Site">The ID of the entry with the name, the address and the key.</param>
/// <param name="Settings">What Git shall read there: <see cref="GitSetup.ForFolder"/>.</param>
public sealed record GitFolder(string Folder, string Site, string Settings);

/// <summary>How Git signs in a folder with an account of its own. It counts there whatever counts elsewhere.</summary>
/// <param name="Always">Git signs every commit there. Otherwise it signs none, also when it signs everywhere else.</param>
/// <param name="Signer">What signs, for example the full path of ssh-link.</param>
/// <param name="Allowed">The file with the signatures that count.</param>
/// <param name="File">The key file that signs, where no app opens the key.</param>
public sealed record FolderSigning(bool Always, string Signer, string Allowed, string? File = null);

/// <param name="All">Each setting as "name = value".</param>
/// <param name="Replaced">The person's own values that they replace.</param>
public sealed record GitLines(IReadOnlyList<string> All, IReadOnlyList<(string Name, string Value)> Replaced);

/// <summary>
/// Lets Git log in and sign through the app, with the settings of this account. The earlier values are written down first and come back when the app doesn't need the setting any more.
/// A value that the person changed in the meantime stays.
/// </summary>
/// <param name="git">The full path of Git.</param>
/// <param name="memory">Where the earlier values are kept.</param>
public sealed class GitSetup(string git, string memory)
{
    /// <summary>For tests: a configuration file in place of the one of the account.</summary>
    internal string? File { get; init; }
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(20);

    private string[] Which => File is null ? ["--global"] : ["--file", File];

    /// <summary>Every setting that the app can write for logins and signatures, for whoever wants to know it before.</summary>
    public static IReadOnlyList<string> Names { get; } = ["core.sshCommand", "gpg.format", "gpg.ssh.program", "gpg.ssh.allowedSignersFile", "user.signingKey", "commit.gpgSign", "tag.gpgSign"];

    /// <summary>The settings for logins, and for signatures if there is a key.</summary>
    /// <param name="ssh">The full path of the ssh to use.</param>
    /// <param name="signer">The full path of ssh-link, which signs through the app.</param>
    /// <param name="configuration">The file for ssh when the person's own configuration doesn't lead to the app, see <see cref="SshSetup.ForGit"/>.</param>
    /// <param name="starts">ssh-link comes before ssh and starts the app when it is closed.</param>
    public static IReadOnlyDictionary<string, string> Wanted(string ssh, string signer, string allowed, PublicKey? key, bool always, string? configuration = null, bool starts = false)
    {
        // Git gives this to a shell, so the path stands in quotes and with slashes.
        var values = new Dictionary<string, string> { ["core.sshCommand"] = Command(ssh, starts ? signer : null) + (configuration is null ? "" : $" -F \"{Slashes(configuration)}\"") };
        if (key is null) return values;
        values["gpg.format"] = "ssh";
        values["gpg.ssh.program"] = Slashes(signer);
        values["gpg.ssh.allowedSignersFile"] = Slashes(allowed);
        values["user.signingKey"] = "key::" + key.Line();
        if (always) values["commit.gpgSign"] = values["tag.gpgSign"] = "true";
        return values;
    }

    /// <summary>
    /// The settings for a folder in which another account counts: who the person is there, and an ssh that knows only the key of this account. Without its own key the
    /// folder would quietly get the usual one, and a commit or a push would carry the wrong name.
    /// </summary>
    /// <param name="ssh">The full path of the ssh to use.</param>
    /// <param name="configuration">The full path of the file that <see cref="SshConfigWriter.ForFolder"/> names.</param>
    /// <param name="signing">Null when the app signs nowhere for Git.</param>
    /// <param name="starter">ssh-link, when it is to start the app before ssh needs it. Otherwise null.</param>
    public static string ForFolder(ServerEntry site, PublicKey key, string ssh, string configuration, FolderSigning? signing = null, string? starter = null)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(key);
        if (site.Git is not { } person || !HostRules.IsPerson(person.Name)) throw new Problem(Reason.NameNotAllowed, "name");
        if (!HostRules.IsMail(person.Address)) throw new Problem(Reason.NameNotAllowed, "address");
        HostRules.Check(site);
        var text = new StringBuilder("# Written by SSH Manager. The next change in the app replaces this file.\n");
        text.Append("[user]\n\tname = ").Append(Quoted(person.Name)).Append("\n\temail = ").Append(Quoted(person.Address)).Append('\n');
        // Also without signatures: whoever asks for a single one never gets it with the key of somebody else.
        if (signing is not null) text.Append("\tsigningKey = ").Append(Quoted(signing.File ?? "key::" + key.Line())).Append('\n');
        text.Append("[core]\n\tsshCommand = ").Append(Quoted($"{Command(ssh, starter)} -F \"{Slashes(configuration)}\"")).Append('\n');
        if (signing is { Always: true }) text.Append("[gpg]\n\tformat = ssh\n[gpg \"ssh\"]\n\tprogram = ").Append(Quoted(Slashes(signing.Signer))).Append("\n\tallowedSignersFile = ").Append(Quoted(Slashes(signing.Allowed))).Append('\n');
        if (signing is not null) text.Append(signing.Always ? "[commit]\n\tgpgSign = true\n[tag]\n\tgpgSign = true\n" : "[commit]\n\tgpgSign = false\n[tag]\n\tgpgSign = false\n");
        // An address for the browser goes around ssh, with whatever account Windows remembers for it. The known sites have the same repositories under both.
        if (GitSites.Find(site.Address) is { } known) text.Append(System.Globalization.CultureInfo.InvariantCulture, $"[url \"git@{known.Address}:\"]\n\tinsteadOf = https://{known.Address}/\n");
        return text.ToString();
    }

    private static string Command(string ssh, string? starter) => starter is null ? $"\"{Slashes(ssh)}\"" : $"\"{Slashes(starter)}\" ssh";

    /// <summary>A value or a condition in a file of Git.</summary>
    internal static string Quoted(string value) => $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    private static string Slashes(string path) => path.AsSpan().ContainsAny("\"'`$\r\n") ? throw new Problem(Reason.NameNotAllowed, "path") : path.Replace('\\', '/');

    public bool IsOn => Before() is not null;

    /// <param name="wanted">What Git shall have. A setting from before that isn't in it goes back to what the person had.</param>
    /// <param name="folders">The folders in which another account counts. They replace the ones from before.</param>
    public void TurnOn(IReadOnlyDictionary<string, string> wanted, IReadOnlyCollection<GitFolder>? folders = null)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        InFiles(() => Write(wanted, folders));
    }

    /// <summary>What <see cref="TurnOn"/> would write with the same words, without writing anything, and the values of the person that would go for that time.</summary>
    public GitLines Lines(IReadOnlyDictionary<string, string> wanted, IReadOnlyCollection<GitFolder>? folders = null)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var before = Before()?.Settings ?? [];
        var now = Now();
        return new([.. wanted.Select(one => $"{one.Key} = {one.Value}"), .. (folders ?? []).Select(folder => (Condition: Condition(folder.Folder), folder.Site)).OrderBy(place => place.Condition.Length).Select(place => $"includeIf.{place.Condition}.path = {Slashes(FileOf(place.Site))}")],
            [.. from one in wanted
                let there = now.GetValueOrDefault(one.Key)
                where there is not null && there != one.Value && !(before.GetValueOrDefault(one.Key) is { } known && IsOurs(known, there))
                select (one.Key, there)]);
    }

    private static void InFiles(Action work)
    {
        try { work(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Problem(Reason.CannotWrite, "git", error); }
    }

    private void Write(IReadOnlyDictionary<string, string> wanted, IReadOnlyCollection<GitFolder>? folders)
    {
        var places = (folders ?? []).Select(folder => (Condition: Condition(folder.Folder), folder.Site, folder.Settings)).ToArray();
        var before = Before()?.Settings ?? [];
        var next = new Dictionary<string, GitSetting>();
        var now = Now();
        foreach (var (name, value) in wanted)
        {
            string? there = now.GetValueOrDefault(name);
            var known = before.GetValueOrDefault(name);
            // What isn't ours is the person's, also when it came after ours. That is what they get back.
            next[name] = new(known is not null && IsOurs(known, there) ? known.Before : there, [.. (known?.Ours ?? []).Append(value).Distinct()]);
        }
        var over = before.Where(one => !wanted.ContainsKey(one.Key)).ToArray();
        // Written down before the first change, so that a stop in the middle can be taken back.
        Keep(new(next.Concat(over).ToDictionary()));
        foreach (var (name, value) in wanted) if (now.GetValueOrDefault(name) != value) Set(name, value);
        foreach (var (name, setting) in over) GiveBack(name, setting, now);
        Keep(new(next.ToDictionary(one => one.Key, one => one.Value with { Ours = [wanted[one.Key]] })));
        SetFolders(places);
    }

    // ---- Folders with another account

    private string Place => Path.GetDirectoryName(memory)!;

    /// <summary>
    /// Git takes the last value that it reads, so the folders have to stand below everything they change. Another program can add a setting below them later. Then
    /// this is false, and the app turns itself on again.
    /// </summary>
    public bool FoldersCount
    {
        get
        {
            bool seen = false;
            foreach (var (name, value) in List())
                if (IsOurFolder(name, value)) seen = true;
                else if (seen && name is "user.name" or "user.email" or "user.signingkey" or "core.sshcommand") return false;
            return true;
        }
    }

    private void SetFolders(IReadOnlyCollection<(string Condition, string Site, string Settings)> places)
    {
        var files = places.DistinctBy(place => place.Site).ToDictionary(place => FileOf(place.Site), place => place.Settings);
        foreach (var (path, text) in files) WholeFile.Write(path, Encoding.UTF8.GetBytes(text));
        foreach (var (name, value) in List().Where(line => IsOurFolder(line.Name, line.Value))) Run(["--fixed-value", "--unset-all", name, value], 0, 5);
        // A folder inside another one comes after it, so the nearer one counts.
        foreach (var place in places.OrderBy(place => place.Condition.Length)) Run(["--add", $"includeIf.{place.Condition}.path", Slashes(FileOf(place.Site))], 0);
        foreach (string path in Directory.EnumerateFiles(Place, "git-*.config").Where(path => IsOurFile(path) && !files.ContainsKey(path))) System.IO.File.Delete(path);
    }

    private string FileOf(string site) => IsOurFile($"git-{site}.config") ? Path.Combine(Place, $"git-{site}.config") : throw new Problem(Reason.NameNotAllowed, "folder");
    private static bool IsOurFile(string path) => Path.GetFileName(path) is ['g', 'i', 't', '-', .. var id, '.', 'c', 'o', 'n', 'f', 'i', 'g'] && id.Length == 24 && id.All(char.IsAsciiHexDigitLower);
    private bool IsOurFolder(string name, string value) => name.StartsWith("includeif.gitdir", StringComparison.Ordinal) && IsOurFile(value) && string.Equals(Path.GetFullPath(value), Path.Combine(Path.GetFullPath(Place), Path.GetFileName(value)), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string Condition(string folder) => !Path.IsPathFullyQualified(folder) ? throw new Problem(Reason.NameNotAllowed, "folder")
        : Condition(OperatingSystem.IsWindows() ? folder.Replace('\\', '/') : folder, OperatingSystem.IsWindows());

    /// <summary>In this folder and below it. Git reads it as a pattern, and the signs with a meaning there are only letters in the name of a folder.</summary>
    /// <param name="folder">A full path with slashes.</param>
    /// <param name="anyCase">The drive makes no difference between large and small letters.</param>
    internal static string Condition(string folder, bool anyCase)
    {
        if (folder.Any(char.IsControl)) throw new Problem(Reason.NameNotAllowed, "folder");
        string path = folder;
        foreach (string sign in new[] { "\\", "*", "?", "[", "]" }) path = path.Replace(sign, "\\" + sign, StringComparison.Ordinal);
        return (anyCase ? "gitdir/i:" : "gitdir:") + path.TrimEnd('/') + "/";
    }

    /// <summary>Every setting. None when there is no file, which "--list" would call an error.</summary>
    private (string Name, string Value)[] List()
    {
        if (Run(["-z", "--get-regexp", "."], 0, 1) is not { Code: 0 } said) return [];
        return said.Said.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(line => line.IndexOf('\n', StringComparison.Ordinal) is >= 0 and var end ? (line[..end], line[(end + 1)..]) : (line, "")).ToArray();
    }

    /// <summary>What counts of each setting: the last value. Git writes their names in small letters.</summary>
    private Dictionary<string, string> Now()
    {
        var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in List()) now[name] = value;
        return now;
    }

    /// <summary>Bring the earlier values back.</summary>
    public void TurnOff()
    {
        if (Before() is not { } before) return;
        InFiles(() =>
        {
            SetFolders([]);
            var now = Now();
            foreach (var (name, setting) in before.Settings) GiveBack(name, setting, now);
            System.IO.File.Delete(memory);
        });
    }

    private static bool IsOurs(GitSetting setting, string? now) => now is not null && setting.Ours.Contains(now);

    private void GiveBack(string name, GitSetting setting, Dictionary<string, string> now)
    {
        if (!IsOurs(setting, now.GetValueOrDefault(name))) return;
        if (setting.Before is { } value) Set(name, value);
        else Run(["--unset-all", name], 0, 5);
    }

    // It has to survive a power cut right after it. Without it nobody knows what the person had.
    private void Keep(GitBefore before) => WholeFile.Write(memory, JsonSerializer.SerializeToUtf8Bytes(before, GitJson.Default.GitBefore));

    private GitBefore? Before()
    {
        try { return System.IO.File.Exists(memory) ? JsonSerializer.Deserialize(System.IO.File.ReadAllText(memory), GitJson.Default.GitBefore) : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { throw new Problem(Reason.CannotRead, Path.GetFileName(memory), error); }
    }

    /// <summary>A setting as Git has it now, or null when there is none. For example "user.name".</summary>
    public string? Get(string name) => Run(["--get", name], 0, 1) is { Code: 0 } found ? found.Said.TrimEnd('\r', '\n') : null;
    private void Set(string name, string value) => Run(["--replace-all", name, value], 0);

    private const int Unreadable = 128;
    private (int Code, string Said) Run(string[] arguments, params int[] good)
    {
        // Git writes UTF-8. A program with a window would read it in the old letters of this Windows, and then no path with an "ö" is ours any more.
        var start = new ProcessStartInfo(git, ["config", .. Which, .. arguments])
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, CreateNoWindow = true,
            // Before the first change our folder isn't there yet, and Git only gets asked.
            WorkingDirectory = Path.GetDirectoryName(memory) is { } beside && Directory.Exists(beside) ? beside : Path.GetTempPath()
        };
        try
        {
            using var run = Process.Start(start)!;
            run.StandardInput.Close();
            // Both are read beside it, so that a Git that hangs is ended after a while and holds nobody.
            Task<string> said = run.StandardOutput.ReadToEndAsync(), wrong = run.StandardError.ReadToEndAsync();
            if (!run.WaitForExit(Patience)) { run.Kill(true); throw new Problem(Reason.NotReady, "git"); }
            if (good.Contains(run.ExitCode)) return (run.ExitCode, said.Result);
            // Git makes a file beside its settings while it writes them, and another Git waits for nobody. A line that it can't read ends it with 128.
            var why = wrong.Result.Contains("File exists", StringComparison.Ordinal) ? Reason.InUse : run.ExitCode == Unreadable ? Reason.CannotRead : Reason.CannotWrite;
            throw new Problem(why, "git", new IOException("git " + run.ExitCode + " " + wrong.Result.Trim()));
        }
        catch (System.ComponentModel.Win32Exception error) { throw new Problem(Reason.Missing, "git", error); }
    }
}
