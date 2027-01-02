using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SshManager;

/// <summary>A login of a Linux as one name: "Ubuntu" for its usual one, otherwise "mira@Ubuntu". The name of a Linux has no @.</summary>
public static class LinuxName
{
    public static string Of(string linux, string login) => string.IsNullOrEmpty(login) ? linux : login + "@" + linux;

    public static (string Login, string Linux) Parts(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        int at = name.LastIndexOf('@');
        return at < 0 ? ("", name) : (name[..at], name[(at + 1)..]);
    }
}

/// <summary>What systemd does for the user in a Linux.</summary>
public enum LinuxSession
{
    /// <summary>This Linux runs without systemd.</summary>
    None,
    /// <summary>systemd is there, and the session of the user isn't yet. Windows started this Linux a moment ago.</summary>
    Starting,
    Ready
}

/// <summary>In this folder and everything below it the person is another one in Git.</summary>
/// <param name="Folder">The full path, as Windows names it.</param>
/// <param name="Site">The ID of the entry with the name, the address and the key.</param>
/// <param name="Signs">Whether Git signs there. Null does what everything else does.</param>
public sealed record LinuxFolder(string Folder, string Site, bool? Signs = null);

/// <summary>What a Linux said about itself.</summary>
/// <param name="User">The number of the user whose ssh gets the keys.</param>
/// <param name="Ssh">The version of its ssh, or null when there is none.</param>
/// <param name="Session">Whether systemd can lead the ssh of this user to the keys.</param>
/// <param name="Link">Where ssh-link.exe lies as seen from there, or empty when it can't be started.</param>
/// <param name="Config">The person's own configuration, one letter for each byte.</param>
public sealed record LinuxFacts(int User, Version? Ssh, LinuxSession Session, string Link, string Config)
{
    /// <summary>Why its ssh can't be led to the keys, or null when it can. What it needs depends on who opens them: systemd starts what waits for ssh, and only the app needs Windows programs.</summary>
    public Reason? Lacks(LinuxWay way) => Ssh is null ? Reason.NoSshThere : way == LinuxWay.EachTime ? null
        : Session switch { LinuxSession.None => Reason.NoSystemd, LinuxSession.Starting => Reason.NotReady, _ => way == LinuxWay.App && Link.Length == 0 ? Reason.LinkNotReachable : null };
    /// <summary>The home of the user.</summary>
    public string Home { get; init; } = "";
    /// <summary>The version of its Git, or null when there is none.</summary>
    public Version? Git { get; init; }
    /// <summary>Where the drives of Windows lie, usually "/mnt/", or empty when this Linux doesn't have them.</summary>
    public string Drives { get; init; } = "";
    /// <summary>From this version on Git can have other settings in a folder.</summary>
    public bool KnowsFolders => Git >= new Version(2, 13);
    /// <summary>From these versions on Git and ssh can sign a commit with an SSH key.</summary>
    public bool CanSign => Git >= new Version(2, 34) && Ssh >= new Version(8, 0);
    /// <summary>From this version on ssh says when it hands the agent on to a server. An older one is asked about each time.</summary>
    public bool TellsForwarding => Ssh >= new Version(8, 9);
}

/// <summary>
/// Lets the ssh of a Linux on this PC use the app. It writes one line and one folder as in Windows, and a socket that systemd opens for this user alone. Behind the
/// socket ssh-link.exe carries the bytes to the app. The app runs both scripts with <c>wsl.exe -d NAME --exec /bin/sh</c> and gives them as input, so nothing of them
/// passes a command line.
/// </summary>
public static partial class LinuxSetup
{
    private const string End = "SSH_MANAGER_END", Socket = "jsy-ssh-manager.socket", Service = "jsy-ssh-manager@.service", Keeper = "jsy-ssh-manager-keys.service";
    // The name of a public key that the app wrote: the ID of its entry.
    private static readonly string Ours = string.Concat(Enumerable.Repeat("[0-9a-f]", 24));
    // Every file of ours whose name comes from an entry.
    private static readonly string OfEntries = $"\"$dir\"/{Ours}.pub \"$dir\"/git-{Ours}.ssh \"$dir\"/git-{Ours}.config";
    // systemd belongs to a session. A program that Windows starts in a Linux doesn't always get told where it is.
    private const string Begin = "set -eu\numask 077\nexport XDG_RUNTIME_DIR=\"/run/user/$(id -u)\"\nssh=\"$HOME/.ssh\"\ndir=\"$ssh/" + SshConfigWriter.Folder + "\"\nunits=\"$HOME/.config/systemd/user\"\n";

    /// <summary>The script that looks and changes nothing.</summary>
    /// <param name="link">The full path of ssh-link.exe in Windows, or empty when the app isn't needed there.</param>
    /// <param name="patience">How many seconds it waits for the session of the user. The look itself may be what starts this Linux, and systemd is there long before the session.</param>
    public static string Look(string link, int patience = 30) => Begin + $$"""
        say() { printf '%s %s\n' "$1" "$(base64 | tr -d '\n')"; }
        id -u | say user
        { ssh -V 2>&1 || true; } | say ssh
        session() {
            left={{patience}}
            until systemctl --user show-environment > /dev/null 2>&1; do
                case "$(systemctl is-system-running 2> /dev/null || true)" in '' | offline) echo none; return ;; esac
                if [ "$left" -le 0 ]; then echo starting; return; fi
                left=$((left - 1)); sleep 1
            done
            echo ready
        }
        session | say session
        link={{(link.Length == 0 ? "''" : $"\"$(wslpath -u {Quoted(link)} 2> /dev/null || true)\"")}}
        # Started without a word it ends with 2. Anything else means that Windows programs don't start here.
        code=0; if [ -n "$link" ]; then "$link" < /dev/null > /dev/null 2>&1 || code=$?; fi
        if [ "$code" = 2 ]; then printf '%s' "$link"; fi | say link
        if [ -f "$ssh/config" ]; then cat "$ssh/config"; fi | say config
        printf '%s' "$HOME" | say home
        { git --version 2> /dev/null || true; } | say git
        { wslpath -u 'C:\' 2> /dev/null || true; } | say drives
        echo end

        """;

    public static LinuxFacts Read(string said)
    {
        ArgumentNullException.ThrowIfNull(said);
        var lines = said.Split('\n').Select(line => line.TrimEnd('\r').Split(' ')).ToArray();
        // The last word shows that the script came to its end.
        if (!lines.Any(line => line is ["end"])) throw new Problem(Reason.CannotRead, "Linux");
        string Of(string name)
        {
            // A Linux without the usual tools sends lines that say nothing.
            byte[] bytes = new byte[said.Length];
            if (lines.FirstOrDefault(line => line.Length == 2 && line[0] == name) is not { } line || !Convert.TryFromBase64String(line[1], bytes, out int length)) throw new Problem(Reason.CannotRead, name);
            return Encoding.Latin1.GetString(bytes, 0, length);
        }
        static Version? VersionIn(Match match) => match.Success ? new(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)) : null;
        string Name(string name) => Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(Of(name)));
        if (!int.TryParse(Of("user"), CultureInfo.InvariantCulture, out int user)) throw new Problem(Reason.CannotRead, "user");
        return new(user, VersionIn(SshVersion().Match(Of("ssh"))), Of("session").Trim() switch { "ready" => LinuxSession.Ready, "starting" => LinuxSession.Starting, _ => LinuxSession.None }, Name("link"), Of("config")) { Home = Name("home"), Git = VersionIn(GitVersion().Match(Of("git"))), Drives = Name("drives").TrimEnd('\n', '/') is [.. var place, '/', 'c'] ? place + "/" : "" };
    }

    [GeneratedRegex(@"\AOpenSSH_([0-9]{1,3})\.([0-9]{1,3})")]
    private static partial Regex SshVersion();
    [GeneratedRegex(@"\Agit version ([0-9]{1,3})\.([0-9]{1,3})")]
    private static partial Regex GitVersion();

    /// <summary>
    /// The folder as this Linux sees it. Null when it doesn't: a drive that isn't there, or a folder of another Linux.
    /// </summary>
    /// <param name="folder">The full path in Windows. A folder of a Linux begins with \\\\wsl.localhost or \\\\wsl$.</param>
    public static string? FolderIn(LinuxFacts facts, string name, string folder) => PlaceOf(facts, name, folder)?.Path;

    private static (string Path, bool AnyCase)? PlaceOf(LinuxFacts facts, string name, string folder)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(folder);
        string path = folder.Replace('\\', '/');
        foreach (string share in new[] { "//wsl.localhost/", "//wsl$/" })
            if (path.StartsWith(share, StringComparison.OrdinalIgnoreCase))
                return path[share.Length..].Split('/', 2) is [var there, var rest] && there.Equals(name, StringComparison.OrdinalIgnoreCase) ? ("/" + rest, false) : null;
        return facts.Drives.Length > 0 && path is [var drive, ':', '/', .. var inside] && char.IsAsciiLetter(drive) ? ($"{facts.Drives}{char.ToLowerInvariant(drive)}/{inside}", true) : null;
    }

    // A Linux in which everything is there, only to find out what would be written.
    private static readonly LinuxFacts Usual = new(1000, new(99, 0), LinuxSession.Ready, "ssh-link.exe", "") { Home = "/home", Git = new(99, 0), Drives = "/mnt/" };

    /// <summary>
    /// A mark of everything that <see cref="TurnOn"/> would write. As long as it is the same as after the last time, nobody has to look into that Linux, because looking starts it. It is another one too when a
    /// new version of the app writes something else.
    /// </summary>
    public static string Mark(string name, IEnumerable<Entry> entries, PublicKey? signsWith = null, IEnumerable<LinuxFolder>? folders = null, KeysOfLogin? own = null, IReadOnlySet<string>? hidden = null) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(TurnOn(Usual, name, entries, signsWith, folders, own, hidden))));

    /// <summary>The script that writes everything. It can run again at each change, and it only replaces what differs.</summary>
    /// <param name="name">The name of the Linux, as WSL has it.</param>
    /// <param name="signsWith">The key that signs the commits, or null when the person doesn't want that. A Linux that can't sign goes on without it, see <see cref="LinuxFacts.CanSign"/>.</param>
    /// <param name="folders">The folders in which another Git account counts. Those that this Linux doesn't see are left out.</param>
    /// <param name="own">Who opens the keys there, and which key files this login has itself.</param>
    /// <param name="hidden">The servers whose names the person took out of this login.</param>
    public static string TurnOn(LinuxFacts facts, string name, IEnumerable<Entry> entries, PublicKey? signsWith = null, IEnumerable<LinuxFolder>? folders = null, KeysOfLogin? own = null, IReadOnlySet<string>? hidden = null)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(entries);
        own ??= KeysOfLogin.None;
        if (facts.Lacks(own.Way) is { } lacking) throw new Problem(lacking, name);
        if (facts.Config.Contains('\0', StringComparison.Ordinal)) throw new Problem(Reason.CannotRead, "config");
        // The address is written out, because a program without a session has no variable for it.
        string address = string.Create(CultureInfo.InvariantCulture, $"/run/user/{facts.User}/jsy-ssh-manager{(own.Way == LinuxWay.App ? "" : "-keys")}.sock");
        var all = entries.ToArray();
        // Whoever signs or logs in with a key file needs that file here.
        bool HasFile(string key) => own.Way == LinuxWay.App || own.FileOf(key) is not null;
        var accounts = facts.KnowsFolders ? Accounts(facts, name, all, folders ?? []).Where(account => HasFile(account.Site.Key!)).ToArray() : [];
        string? FileOf(PublicKey key) => own.Way == LinuxWay.App ? null : own.FileOf(all.Whole(key)?.Id ?? "");
        bool signs = signsWith is not null && facts.CanSign && (own.Way == LinuxWay.App || FileOf(signsWith) is not null);
        var files = SshConfigWriter.Build(all, address, "~/.ssh/" + SshConfigWriter.Folder, accounts.Select(account => account.Id).Distinct(), "/etc/ssh/ssh_config", own, hidden)
            .Where(file => file.Key != "agent").ToDictionary();
        files["config"] += LeadToOpen(facts.User);
        // What Git reads in the folders of an account, and an ssh that knows only its key. Without a word about signatures the folder does what everything else does.
        FolderSigning? SigningOf(Account account) => (account.Signs ?? (signs ? true : null)) is { } always && facts.CanSign ? new(always, HomeFolder(facts) + "/sign", HomeFolder(facts) + "/allowed_signers", FileOf(account.Key)) : null;
        bool signsAnywhere = signs || accounts.Any(account => SigningOf(account) is { Always: true });
        foreach (var account in accounts.DistinctBy(account => account.Id))
            files[ForGit(account.Id)] = GitSetup.ForFolder(account.Site, account.Key, "ssh", $"{HomeFolder(facts)}/{SshConfigWriter.ForFolder(account.Id)}", SigningOf(account));
        var text = new StringBuilder(Begin).Append("""
            put() { cat > "$1.ssh-manager-new"; if cmp -s "$1.ssh-manager-new" "$1"; then rm "$1.ssh-manager-new"; else mv "$1.ssh-manager-new" "$1"; fi; }
            mkdir -p "$dir"

            """);
        // The configuration comes last, so that it never names a file that isn't there yet.
        foreach (var (file, content) in files.OrderBy(file => file.Key == "config")) Put(text, "$dir/" + file, content);
        text.Append(CultureInfo.InvariantCulture, $$"""
            for one in {{OfEntries}}; do
                case ' {{string.Join(' ', files.Select(file => file.Key))}} ' in *" ${one##*/} "*) ;; *) rm -f "$one" ;; esac
            done

            """);
        if (own.Way == LinuxWay.App)
        {
            text.Append(NoKeeperUnlessOpen).Append(MakeUnits);
            Put(text, "$units/" + Socket, "# Written by SSH Manager.\n[Unit]\nDescription=Your keys in SSH Manager\n\n[Socket]\nListenStream=%t/jsy-ssh-manager.sock\nSocketMode=0600\nAccept=yes\nMaxConnections=32\nRemoveOnStop=yes\n\n[Install]\nWantedBy=sockets.target\n");
            Put(text, "$units/" + Service, $"# Written by SSH Manager.\n[Unit]\nDescription=One use of your keys in SSH Manager\nCollectMode=inactive-or-failed\n\n[Service]\nExecStart={ForSystemd(facts.Link)} linux {ForSystemd(name)}\nStandardInput=socket\nStandardOutput=socket\nStandardError=journal\n");
            text.Append("systemctl --user daemon-reload\nsystemctl --user enable --now " + Socket + " 2> /dev/null\n");
        }
        else
        {
            text.Append(NoSocket);
            if (own.Way == LinuxWay.UntilItStops)
            {
                text.Append(MakeUnits);
                // An agent of this login alone. It ends with the session, and with it every key that it kept open.
                text.Append("was=$(cat \"$units/" + Keeper + "\" 2> /dev/null || true)\n");
                Put(text, "$units/" + Keeper, KeeperUnit(own.Minutes));
                text.Append("systemctl --user daemon-reload\nsystemctl --user enable --now " + Keeper + " 2> /dev/null\n");
                // Another time counts only for an agent that starts with it. What opens at every start opens again at once.
                text.Append("if [ -n \"$was\" ] && [ \"$was\" != \"$(cat \"$units/" + Keeper + "\")\" ]; then systemctl --user restart " + Keeper + " 2> /dev/null || true; if [ -f \"$units/" + Opener + "\" ]; then systemctl --user restart " + Opener + " 2> /dev/null || true; fi; fi\n");
            }
            else text.Append(NoKeeperUnlessOpen).Append("systemctl --user daemon-reload 2> /dev/null || true\n");
        }
        if (signsAnywhere) Sign(text, facts, own.Way == LinuxWay.EachTime ? null : address, signs ? signsWith : null, accounts); else text.Append(SignNoMore);
        if (signs || accounts.Length > 0) LeadGit(text, facts, signs ? FileOf(signsWith!) ?? "key::" + signsWith!.Line() : null, accounts); else text.Append(GitNoMore);
        string without = SshConfigWriter.WithoutInclude(facts.Config), with = SshConfigWriter.HasInclude(facts.Config) ? facts.Config : SshConfigWriter.WithInclude(without);
        if (with != facts.Config)
        {
            // The first configuration of the person, from before our line. It is never replaced.
            text.Append("if [ -s \"$ssh/config\" ] && [ ! -e \"$ssh/config.before-ssh-manager\" ]; then cp -pL \"$ssh/config\" \"$ssh/config.before-ssh-manager\"; fi\n");
            Replace(text, facts.Config, with);
        }
        return text.Append(LinuxTunnels.TakeUp).Append("echo end\n").ToString();
    }

    /// <summary>The script that takes everything back. The person's own configuration loses our line and keeps every other byte.</summary>
    public static string TurnOff(LinuxFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var text = new StringBuilder(Begin);
        string without = SshConfigWriter.WithoutInclude(facts.Config);
        if (without != facts.Config) Replace(text, facts.Config, without);
        return text.Append(GitNoMore).Append(SignNoMore).Append(CultureInfo.InvariantCulture, $$"""
            {{NoSocket}}{{NoOpener}}{{NoKeeper}}{{LinuxTunnels.LetGo}}{{TakeUnits}}rm -rf "$dir/open"
            rm -f "$dir/config" "$dir/known_hosts" {{OfEntries}}
            systemctl --user daemon-reload 2> /dev/null || true
            if [ -d "$dir" ]; then rmdir "$dir" 2> /dev/null || true; fi
            echo end

            """).ToString();
    }

    /// <summary>
    /// The script with which the Git of this Linux makes a commit in a small repository that goes away again. Nothing on its command line changes how it signs.
    /// It says "none" without Git, "nobody" when Git doesn't know the person, "old" when our way to sign isn't there, "failed" and the last words of Git, or "made" and the
    /// sign, the key, the name and the address of the commit.
    /// </summary>
    public static string TrySigning() => Begin + """
        unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE
        command -v git > /dev/null 2>&1 || { echo none; exit 0; }
        at=$(mktemp -d "${TMPDIR:-/tmp}/ssh-manager-trial-XXXXXX")
        trap 'rm -rf "$at"' EXIT
        trap 'exit 1' HUP INT TERM
        cd "$at"
        failed() { echo failed; tail -n 1 said; exit 0; }
        git init -q --template= < /dev/null > said 2>&1 || failed
        [ -n "$(git config user.email 2> /dev/null)" ] || { echo nobody; exit 0; }
        [ -f "$dir/sign" ] || { echo old; exit 0; }
        git -c core.hooksPath=.git/none commit -q --allow-empty -m 'A trial of SSH Manager' < /dev/null > said 2>&1 || failed
        echo made
        git log -1 --format='%G?%n%GF%n%an%n%ae' < /dev/null 2> /dev/null

        """;

    // Git reads our settings after its own, from a file of ours. So nothing of the person is replaced, and without the line everything is as before. The condition is true in every
    // repository. It is there because Git puts a new kind of section at the end, where it counts, and a plain "include" into the one that the person may have further up.
    private const string GitLine = "'includeIf.gitdir:/.path'";
    private const string GitNoMore = "if command -v git > /dev/null 2>&1; then git config --global --fixed-value --unset-all " + GitLine + " \"$dir/git\" 2> /dev/null || true; fi\n"
        // Git makes the file for our line when there is none, and leaves it behind empty.
        + "if [ -f \"$HOME/.gitconfig\" ] && [ ! -s \"$HOME/.gitconfig\" ] && [ ! -L \"$HOME/.gitconfig\" ]; then rm \"$HOME/.gitconfig\"; fi\nrm -f \"$dir/git\"\n";
    private const string NoSocket = "systemctl --user disable --now " + Socket + " 2> /dev/null || true\nrm -f \"$units/" + Socket + "\" \"$units/" + Service + "\"\n";
    private const string NoKeeper = "systemctl --user disable --now " + Keeper + " 2> /dev/null || true\nrm -f \"$units/" + Keeper + "\"\n";
    // Not every Linux has the folder for systemd. Which parts of the way there are ours is written down, and only those go again, when nothing else lies in them.
    // Where ssh asks each time, a key can still be open because the person opened it.
    private const string WithOpenKey = "open=\"${0%/*}/open\"\nif [ -s \"$open/table\" ] && sh \"$open/ask\"; then export SSH_AUTH_SOCK=\"/run/user/$(id -u)/jsy-ssh-manager-keys.sock\"; fi\n";
    // A key that the person opened by hand stays open, whoever opens the others.
    private const string NoKeeperUnlessOpen = "if [ ! -s \"$dir/open/table\" ]; then\n" + NoKeeper + "fi\n";
    private const string MakeUnits = "for one in .config .config/systemd .config/systemd/user; do\n    if [ ! -d \"$HOME/$one\" ]; then mkdir \"$HOME/$one\"; echo \"$one\" >> \"$dir/made\"; fi\ndone\n";
    private const string TakeUnits = "if [ -f \"$dir/made\" ]; then\n    for one in .config/systemd/user .config/systemd .config; do\n        if grep -qxF \"$one\" \"$dir/made\"; then rmdir \"$HOME/$one\"/*.wants \"$HOME/$one\" 2> /dev/null || true; fi\n    done\n    rm -f \"$dir/made\"\nfi\n";
    private const string SignNoMore = "rm -f \"$dir/sign\" \"$dir/allowed_signers\"\n";

    private readonly record struct Account(string Condition, string Id, ServerEntry Site, PublicKey Key, bool? Signs);

    // A folder inside another one comes after it, so the nearer one counts.
    private static Account[] Accounts(LinuxFacts facts, string name, Entry[] entries, IEnumerable<LinuxFolder> folders) =>
    [
        .. from folder in folders
           let place = PlaceOf(facts, LinuxName.Parts(name).Linux, folder.Folder)
           where place is not null
           let site = entries.FirstOrDefault(entry => entry.Id == folder.Site)?.Current.Server ?? throw new Problem(Reason.Missing, "account")
           let key = entries.FirstOrDefault(entry => entry.Id == site.Key)?.Current.Key is { } its && PublicKey.TryReadBase64(its.Public, out var read) ? read : throw new Problem(Reason.Missing, "key")
           orderby place.Value.Path.Length
           select new Account(GitSetup.Condition(place.Value.Path, place.Value.AnyCase), folder.Site, site, key, folder.Signs)
    ];

    private static string ForGit(string entry) => $"git-{entry}.config";

    // Git starts what lies there as it is, and a home with such a sign in its name would break the file.
    private static string HomeFolder(LinuxFacts facts) => facts.Home.StartsWith('/') && !facts.Home.Any(letter => char.IsControl(letter) || letter is '"' or '\\') ? facts.Home + "/.ssh/" + SshConfigWriter.Folder : throw new Problem(Reason.NameNotAllowed, "home");

    private static void Sign(StringBuilder text, LinuxFacts facts, string? address, PublicKey? key, Account[] accounts)
    {
        // ssh-keygen reads no configuration. It finds the keys only through this variable.
        Put(text, "$dir/sign", $"#!/bin/sh\n# Written by SSH Manager. Git signs with this.\n{(address is null ? WithOpenKey : $"SSH_AUTH_SOCK={address} ")}exec ssh-keygen \"$@\"\n");
        Put(text, "$dir/allowed_signers", (key is null ? "" : $"* namespaces=\"git\" {key.Line()}\n") + string.Concat(accounts.DistinctBy(account => account.Id).Select(account => $"{account.Site.Git!.Address} namespaces=\"git\" {account.Key.Line()}\n")));
        text.Append("chmod 700 \"$dir/sign\"\n");
    }

    /// <summary>One line in the settings of the person leads Git to our file, which has the signature and the folders. It comes after everything of the person, because the last value counts, and before the folders of WSL Manager.</summary>
    /// <param name="key">What signs, as Git names it, or null.</param>
    private static void LeadGit(StringBuilder text, LinuxFacts facts, string? key, Account[] accounts)
    {
        var git = new StringBuilder("# Written by SSH Manager. The next change in the app replaces this file.\n");
        if (key is not null)
        {
            string folder = HomeFolder(facts);
            git.Append(CultureInfo.InvariantCulture, $"[user]\n\tsigningKey = {GitSetup.Quoted(key)}\n[gpg]\n\tformat = ssh\n[gpg \"ssh\"]\n\tprogram = \"{folder}/sign\"\n\tallowedSignersFile = \"{folder}/allowed_signers\"\n[commit]\n\tgpgSign = true\n[tag]\n\tgpgSign = true\n");
        }
        foreach (var account in accounts) git.Append(CultureInfo.InvariantCulture, $"[includeIf {GitSetup.Quoted(account.Condition)}]\n\tpath = {ForGit(account.Id)}\n");
        Put(text, "$dir/git", git.ToString());
        text.Append(CultureInfo.InvariantCulture, $$"""
            # A folder that WSL Manager gave an account says more than our choice for everything, so its line comes after ours.
            of_wsl_manager() { case $1 in includeif.gitdir:*"=$ssh/jsy-linux/"*) ;; *) return 1 ;; esac; }
            there=no order=right folders=$(git config --global --list 2> /dev/null || true)
            while IFS= read -r line; do
                if [ "$line" = "includeif.gitdir:/.path=$dir/git" ]; then [ "$there" = no ] || order=wrong; there=yes
                elif of_wsl_manager "$line"; then [ "$there" = yes ] || order=wrong
                elif [ "$there" = yes ]; then order=wrong; fi
            done << LIST
            $folders
            LIST
            if [ "$there $order" != 'yes right' ]; then
                git config --global --fixed-value --unset-all {{GitLine}} "$dir/git" 2> /dev/null || true
                git config --global --add {{GitLine}} "$dir/git"
                while IFS= read -r line; do
                    of_wsl_manager "$line" || continue
                    name=${line%%"=$ssh/jsy-linux/"*}; value=${line#"$name="}
                    git config --global --fixed-value --unset-all "$name" "$value"
                    git config --global --add "$name" "$value"
                done << LIST
            $folders
            LIST
            fi

            """);
    }

    /// <summary>A script that ends with this number found another content than the one that the app had read.</summary>
    public const int ChangedMeanwhile = 7;

    // The file of the person can have any encoding, so it travels as numbers. A link stays a link, because its target is replaced.
    private static void Replace(StringBuilder text, string seen, string wanted) => text.Append(CultureInfo.InvariantCulture, $$"""
        own="$(readlink -f "$ssh/config" || echo "$ssh/config")"
        now=''; if [ -f "$own" ]; then now="$(base64 < "$own" | tr -d '\n')"; fi
        [ "$now" = '{{Numbers(seen)}}' ] || exit {{ChangedMeanwhile}}
        printf '%s' '{{Numbers(wanted)}}' | base64 -d > "$own.ssh-manager-new"
        if [ -f "$own" ]; then chmod --reference="$own" "$own.ssh-manager-new"; fi
        if [ -s "$own.ssh-manager-new" ]; then mv "$own.ssh-manager-new" "$own"; else rm -f "$own.ssh-manager-new" "$own"; fi

        """);

    private static string Numbers(string text) => Convert.ToBase64String(Encoding.Latin1.GetBytes(text));

    private static void Put(StringBuilder text, string file, string content)
    {
        if (content.Split('\n').Contains(End) || !content.EndsWith('\n')) throw new Problem(Reason.NameNotAllowed, file);
        text.Append(CultureInfo.InvariantCulture, $"put \"{file}\" << '{End}'\n{content}{End}\n");
    }

    private static string Quoted(string word) => word.AsSpan().ContainsAny("\0\r\n") ? throw new Problem(Reason.NameNotAllowed, "path") : "'" + word.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    // In a unit a backslash, a quote, a percent sign and a dollar have a meaning.
    private static string ForSystemd(string word) => word.Any(char.IsControl) ? throw new Problem(Reason.NameNotAllowed, "path")
        : "\"" + word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("%", "%%", StringComparison.Ordinal).Replace("$", "$$", StringComparison.Ordinal) + "\"";
}
