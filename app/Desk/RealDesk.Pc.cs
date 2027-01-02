using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;

namespace SshManager.Window;

/// <summary>Where the keys work on this PC, and what happens when a program asks for one.</summary>
public sealed partial class RealDesk
{
    /// <summary>The name under which this window itself stands in the list of uses.</summary>
    private const string Own = "SSH Manager";

    // ---- The settings of ssh, Git and Linux

    private IDoor? door;
    // The keys work nowhere here, and a terminal that the app opened still uses the way to them.
    private bool isLent;
    // What was written the last time, so that a new name of a key doesn't start Git ten times.
    private string gitDone = "";

    private SshSetup Setup => new(pc.SshFolder, door?.Address ?? "//./pipe/jsy-ssh-manager-off") { Link = pc.Link, Starts = State.StartsWhenNeeded ? pc.Program : null };

    /// <summary>
    /// What Git had before. It lies beside the files for ssh and not beside the app: Git reads the settings for single folders from there, and an app on a stick would take them away. Then
    /// Git would quietly use the wrong name.
    /// </summary>
    private string Memory => Path.Combine(Path.GetDirectoryName(Setup.Servers)!, "git-before.json");

    // What the person wanted last. A Linux can need a minute to answer, and the switch may be off again by then.
    private volatile PcNow? wish;

    public async Task Change(PcNow pc)
    {
        wish = pc;
        bool signsOther = false;
        await Do(async () =>
        {
            var before = State;
            string signs = pc.SignsWith.Length == 0 ? "" : KeyNamed(Entries, pc.SignsWith).Id;
            signsOther = signs != Here.SignsWith;
            // Whatever can refuse comes first. From the first thing that is written on, the choice counts.
            if (pc.Git && !before.Git)
            {
                if (this.pc.Git is null) throw new DeskProblem(T("Git isn't installed on this PC. Install it, then switch this on. Nothing was changed."));
                if (this.pc.Ssh is null) throw new DeskProblem(T("The ssh of Windows isn't installed. Add “OpenSSH Client” in the optional features of Windows. Nothing was changed."));
            }
            if (pc.Windows && !before.Windows && this.pc.Ssh is null) throw new DeskProblem(T("The ssh of Windows isn't installed. Add “OpenSSH Client” in the optional features of Windows. Nothing was changed."));
            var linux = before.Linux.Intersect(pc.Linux.Where(one => one.IsOn).Select(one => one.Name));
            // A login that nobody wants any more doesn't stay in the list because of what it lacked.
            var lacking = before.LinuxNeeds.RemoveRange(before.LinuxNeeds.Keys.Where(name => LinuxName.Parts(name).Login.Length > 0 && !pc.Linux.Any(one => one.IsOn && one.Name == name)));
            bool isOther = pc.StartsWithWindows != before.StartsWithWindows || pc.WaitsForDrive != before.WaitsForDrive;
            if (isOther) this.pc.StartWithWindows(pc.StartsWithWindows, pc.WaitsForDrive);
            try { Keep(state => OfVault(id, here => here with { SignsWith = signs })(state) with { Windows = pc.Windows, Git = pc.Git, LockAfter = pc.LockAfter, LocksWithWindows = pc.LocksWithWindows, StartsWithWindows = pc.StartsWithWindows, WaitsForDrive = pc.WaitsForDrive, StartsWhenNeeded = pc.StartsWhenNeeded, Linux = [.. linux], LinuxNeeds = lacking }); }
            catch (Problem)
            {
                if (isOther) this.pc.StartWithWindows(before.StartsWithWindows, before.WaitsForDrive);
                throw;
            }
            await ApplyNow().ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        bool IsNew(LinuxNow one) => !State.Linux.Contains(one.Name) || State.WayOf(one.Name) != one.Way || State.LinuxMinutes.GetValueOrDefault(one.Name) != MinutesOf(one);
        static int MinutesOf(LinuxNow one) => one.Way == LinuxWay.UntilItStops ? one.Minutes : 0;
        LinuxNow[] more = [.. pc.Linux.Where(one => one.IsOn && IsNew(one))];
        if (more.Length == 0 && !State.LinuxToLeave.Any() && linuxTrouble is null)
        {
            // What signs the commits counts in every Linux too. Nobody waits for one that doesn't answer.
            if (signsOther) ApplyLater();
            return;
        }
        await DoInLinux(async () =>
        {
            foreach (var one in more)
                // A Linux is looked at when somebody turns it on, because looking starts it. Another way of opening the keys can need something else.
                if (IsNew(one) && await Look(one.Name, one.Way).ConfigureAwait(false) && wish!.Linux.Any(now => now.IsOn && now.Name == one.Name && now.Way == one.Way && now.Minutes == one.Minutes))
                    Keep(state => state with { Linux = state.Linux.Contains(one.Name) ? state.Linux : state.Linux.Add(one.Name), LinuxWays = one.Way == LinuxWay.App ? state.LinuxWays.Remove(one.Name) : state.LinuxWays.SetItem(one.Name, one.Way), LinuxMinutes = MinutesOf(one) is > 0 and var minutes ? state.LinuxMinutes.SetItem(one.Name, minutes) : state.LinuxMinutes.Remove(one.Name) });
            // It needs what lies beside the files for ssh, and it may be the first place in which the keys work at all, or have been the last.
            if (more.Any(one => State.Linux.Contains(one.Name))) await Do(async () => { await ApplyNow().ConfigureAwait(false); return true; }).ConfigureAwait(false);
            Problem? trouble = null;
            try { await ApplyToLinux().ConfigureAwait(false); }
            catch (Problem problem) { trouble = problem; }
            linuxTrouble = trouble;
            await LeaveNothing().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>The choice counts already. What could not be written is said until it works, and it is tried again.</summary>
    private async Task ApplyNow()
    {
        Problem? trouble = null;
        try { await Apply().ConfigureAwait(false); }
        catch (Problem problem) { trouble = problem; }
        settingsTrouble = trouble;
        Show();
    }

    public Task LookAt(string linux) => DoInLinux(async () =>
    {
        await Look(linux, wish?.Linux.FirstOrDefault(one => one.Name == linux && one.IsOn)?.Way ?? State.WayOf(linux)).ConfigureAwait(false);
        await LeaveNothing().ConfigureAwait(false);
    });

    /// <summary>To look at a Linux the app needs a file beside those for ssh. While the keys work nowhere, nothing of that stays.</summary>
    private async Task LeaveNothing()
    {
        if (!State.IsOnSomewhere && State.IsWritten) await Do(async () => { await ApplyNow().ConfigureAwait(false); return true; }).ConfigureAwait(false);
        Show();
    }

    /// <summary>The same as <see cref="Do(Action)"/> for work in a Linux. It has its own turn, so opening the vault and making a key never wait for a Linux that doesn't answer.</summary>
    private Task DoInLinux(Func<Task> work) => DoInLinux(async () => { await work().ConfigureAwait(false); return true; });

    private async Task<TMade> DoInLinux<TMade>(Func<Task<TMade>> work)
    {
        await oneLinux.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(work).ConfigureAwait(false); }
        catch (Exception error) when (InWords(error) is { } said) { throw said; }
        finally { oneLinux.Release(); }
    }

    /// <summary>Can this Linux be connected? What it lacks is kept, so the window can say it.</summary>
    private async Task<bool> Look(string linux, LinuxWay way)
    {
        var needs = LinuxNeeds.Nothing;
        try { await LookInto(linux, way).ConfigureAwait(false); }
        catch (Problem problem) when (Sentences.NeedsOf(problem.Reason) is not LinuxNeeds.Nothing) { needs = Sentences.NeedsOf(problem.Reason); }
        Note(state => state with { LinuxNeeds = needs == LinuxNeeds.Nothing ? state.LinuxNeeds.Remove(linux) : state.LinuxNeeds.SetItem(linux, needs) });
        return needs == LinuxNeeds.Nothing;
    }

    /// <summary>What ssh, Git and a Linux need from the vault and from what the person said about this PC.</summary>
    private sealed record Wanted(string Vault, IReadOnlyList<Entry> Entries, FolderPlace[] Folders, string[] Sites, PublicKey? Signs, VaultHere Here);

    /// <summary>Null while nobody has opened the vault since it was chosen, so nothing is known about it yet.</summary>
    private Wanted? WhatIsWanted()
    {
        var (its, _, known) = Held();
        if (known is not { } entries) return null;
        var here = State.Vaults.GetValueOrDefault(its) ?? new();
        var folders = here.Folders.Where(folder => entries.FirstOrDefault(entry => entry.Id == folder.Site)?.Current.Server is { Key: { } key } && entries.Any(entry => entry.Id == key)).ToArray();
        return new(its, entries, folders, [.. folders.Select(folder => folder.Site).Distinct()], PublicOf(entries, here.SignsWith), here);
    }

    /// <summary>Write into the settings of ssh and Git what the vault and the choices of the person say. It can run at any time and changes only what differs.</summary>
    private async Task Apply()
    {
        var state = State;
        if (!state.IsOnSomewhere)
        {
            await TakeBack().ConfigureAwait(false);
            return;
        }
        if (WhatIsWanted() is not { } wanted) return;
        // Whatever happens from here on, the next start knows that something may be there.
        Keep(now => now with { IsWritten = true });
        door ??= pc.Open(agent, Setup.LinkCopy);
        var setup = Setup;
        if (state.Windows) setup.TurnOn(wanted.Entries, wanted.Sites, wanted.Here.HiddenIn(""));
        else
        {
            setup.Update(wanted.Entries, wanted.Sites, wanted.Here.HiddenIn(""));
            setup.RemoveLine();
        }
        NoteOf(wanted.Vault, own => own with { Public = PublicPart.Write(wanted.Entries) });
        setup.Allow(state.Git ? wanted.Signs : null, !state.Git || wanted.Signs is null && wanted.Folders.All(folder => folder.Signs != true) ? [] : wanted.Sites.Select(site => (wanted.Entries.First(entry => entry.Id == site).Current.Server!.Git?.Address ?? "", KeyOf(wanted.Entries, site)!)));
        if (state.Git) WriteGit(state, wanted, setup);
        else LeaveGit();
    }

    /// <summary>The keys work nowhere here any more. Every part is tried, and what is still there is taken back at the next try.</summary>
    private async Task TakeBack()
    {
        Problem? first = null;
        void Try(Action undo)
        {
            try { undo(); }
            catch (Problem problem) { first ??= problem; }
        }
        if (State.IsWritten)
        {
            // Git first, because what it had before lies in the folder that goes then.
            Try(LeaveGit);
            Try(Setup.TurnOff);
        }
        if (door is not null) await door.DisposeAsync().ConfigureAwait(false);
        (door, isLent) = (null, false);
        NoteHere(own => own with { Public = "" });
        if (first is not null) throw first;
        // Without Git nobody can take its settings back, and nobody reads them either.
        if (!File.Exists(Memory)) Note(state => state with { IsWritten = false });
    }

    private static PublicKey? PublicOf(IReadOnlyList<Entry> entries, string key) => entries.FirstOrDefault(entry => entry.Id == key)?.Current.Key is { } its ? KeyIn(its.Public) : null;
    private static PublicKey? KeyOf(IReadOnlyList<Entry> entries, string site) => PublicOf(entries, entries.First(entry => entry.Id == site).Current.Server!.Key ?? "");

    private void LeaveGit()
    {
        if (pc.Git is not { } program || !File.Exists(Memory)) return;
        new GitSetup(program, Memory).TurnOff();
        gitDone = "";
    }

    private void WriteGit(PcState state, Wanted all, SshSetup setup)
    {
        if (pc.Git is not { } program || pc.Ssh is not { } ssh) return;
        var git = new GitSetup(program, Memory);
        var (wanted, places) = ForGit(state, all, setup, ssh);
        string next = string.Join('\n', wanted.Select(one => one.Key + "=" + one.Value).Concat(places.Select(place => place.Folder + "=" + place.Settings)));
        if (next == gitDone) return;
        git.TurnOn(wanted, places);
        gitDone = next;
    }

    /// <summary>The settings for everywhere, and the folders in which another account counts.</summary>
    private static (IReadOnlyDictionary<string, string> Wanted, GitFolder[] Places) ForGit(PcState state, Wanted all, SshSetup setup, string ssh)
    {
        var wanted = GitSetup.Wanted(ssh, setup.LinkCopy, setup.AllowedSigners, all.Signs, always: true, state.Windows ? null : setup.ForGit, starts: setup.Starts is not null);
        GitFolder[] places = [.. all.Folders.Select(folder => new GitFolder(folder.Folder, folder.Site, GitSetup.ForFolder(all.Entries.First(entry => entry.Id == folder.Site).Current.Server!, KeyOf(all.Entries, folder.Site)!, ssh, setup.ForFolder(folder.Site),
            (folder.Signs ?? (all.Signs is null ? null : true)) is { } always ? new(always, setup.LinkCopy, setup.AllowedSigners) : null, setup.Starts is null ? null : setup.LinkCopy)))];
        return (wanted, places);
    }

    /// <summary>Nothing waits for it, because the shell of Windows can take a moment to say whether BitLocker guards a drive.</summary>
    public Task<(string Name, DriveKind Kind)?> DriveAtSignIn() => Task.Run(() => pc.AppDrive is { Kind: not DriveKind.Fixed } drive ? drive : ((string, DriveKind)?)null);

    public Task<PcLines> LinesFor(string place) => Do(() => Lines(place));

    private PcLines Lines(string place)
    {
        string folder = pc.SshFolder, ours = Path.GetDirectoryName(Setup.Servers)!, above = T("At the top, before your own lines"), files = T("Your servers, their keys and the public halves of yours. No private key is among them.");
        var all = WhatIsWanted();
        if (place == "Windows") return new([new(Path.Combine(folder, "config"), above, [SshConfigWriter.IncludeLine]), new(ours, files, [])], []);
        if (place == "Git")
        {
            if (pc.Git is not { } program || pc.Ssh is not { } ssh) throw new Problem(Reason.Missing, "git");
            var (wanted, places) = ForGit(State, all ?? new("", [], [], [], null, new()), Setup, ssh);
            var lines = new GitSetup(program, Memory).Lines(wanted, places);
            return new([new(Path.Combine(Path.GetDirectoryName(folder)!, ".gitconfig"), "", [.. lines.All])], [.. lines.Replaced], all is not null);
        }
        // Git there gets a line only when it has to sign or a folder has an account of its own.
        bool leads = all is null || all.Signs is not null || all.Folders.Length > 0;
        return new([new("~/.ssh/config", above, [SshConfigWriter.IncludeLine]), new("~/.ssh/" + SshConfigWriter.Folder, files, []),
            .. leads ? [new FileLines("~/.gitconfig", T("At its end"), ["[includeIf \"gitdir:/\"]", $"path = ~/.ssh/{SshConfigWriter.Folder}/git"])] : Array.Empty<FileLines>(),
            new("~/.config/systemd/user", T("They connect this Linux with SSH Manager, and run only while something asks for a key."), []) { Files = T("Two small files of our own") }], [], all is not null);
    }

    // ---- Linux

    /// <summary>How long a Linux may think. The first one after the start of Windows takes a while. A test is less patient.</summary>
    internal TimeSpan LinuxPatience { get; set; } = TimeSpan.FromSeconds(60);

    private async Task<string> RunIn(string linux, string script)
    {
        using var bytes = new Secret(Encoding.UTF8.GetBytes(script));
        using var said = await RunIn(linux, bytes).ConfigureAwait(false);
        return Encoding.UTF8.GetString(said.Bytes);
    }

    private async Task<Secret> RunIn(string linux, Secret script)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(over.Token);
        patience.CancelAfter(LinuxPatience);
        try
        {
            var (code, said) = await pc.InLinux(linux, script, patience.Token).ConfigureAwait(false);
            if (code == 0) return said;
            said.Dispose();
            throw new Problem(code == LinuxSetup.ChangedMeanwhile ? Reason.ChangedMeanwhile : Reason.CannotRead, linux);
        }
        catch (OperationCanceledException) when (!over.IsCancellationRequested) { throw new Problem(Reason.NotReady, linux); }
    }

    /// <summary>Look at a Linux, and refuse it with the reason when nothing can lead its ssh to the keys.</summary>
    private async Task<LinuxFacts> LookInto(string linux, LinuxWay way)
    {
        if (way == LinuxWay.App)
        {
            // The Linux looks whether it can start the copy that it will use.
            Keep(state => state with { IsWritten = true });
            Directory.CreateDirectory(Path.GetDirectoryName(Setup.LinkCopy)!);
            if (!File.Exists(Setup.LinkCopy) && pc.Link is { } link) File.Copy(link, Setup.LinkCopy);
        }
        var facts = LinuxSetup.Read(await RunIn(linux, LinuxSetup.Look(way == LinuxWay.App ? Setup.LinkCopy : "")).ConfigureAwait(false));
        return facts.Lacks(way) is { } lacking ? throw new Problem(lacking, linux) : facts;
    }

    /// <summary>Every Linux gets what it should have, and one that was turned off loses it. One that doesn't answer holds back no other. The next change or the next start tries it again.</summary>
    private async Task ApplyToLinux()
    {
        Problem? first = null;
        async Task Try(Func<Task> work)
        {
            try { await work().ConfigureAwait(false); }
            catch (Problem problem) { first ??= problem; }
        }
        var there = pc.Linuxes;
        foreach (string gone in State.LinuxToLeave.ToArray())
            // Together with a Linux went everything that was in it.
            if (HereOf(there, gone) is not null) await Try(() => TakeFrom(gone)).ConfigureAwait(false);
            else Forget(gone);
        if (WhatIsWanted() is { } wanted)
            foreach (string name in State.Linux) if (HereOf(there, name) is { } one) await Try(() => BringTo(name, one.Id, wanted)).ConfigureAwait(false);
        if (first is not null) throw first;
    }

    private static LinuxHere? HereOf(IReadOnlyList<LinuxHere> there, string name) => there.FirstOrDefault(one => one.Name == LinuxName.Parts(name).Linux);

    /// <param name="linux">A Linux, or a login of it.</param>
    private async Task BringTo(string linux, string id, Wanted wanted)
    {
        LinuxFolder[] places = [.. wanted.Folders.Select(folder => new LinuxFolder(folder.Folder, folder.Site, folder.Signs))];
        KeysOfLogin Own() => new(State.WayOf(linux), State.LinuxFiles.GetValueOrDefault(linux) ?? ImmutableDictionary<string, string>.Empty) { Minutes = State.LinuxMinutes.GetValueOrDefault(linux) };
        string Mark() => id + " " + LinuxSetup.Mark(linux, wanted.Entries, wanted.Signs, places, Own(), wanted.Here.HiddenIn(linux));
        if (State.LinuxDone.GetValueOrDefault(linux) == Mark()) return;
        var facts = await LookInto(linux, State.WayOf(linux)).ConfigureAwait(false);
        // It runs now anyway, and what it has itself belongs into its configuration.
        NoteFiles(linux, LinuxKeys.Read(await RunIn(linux, LinuxKeys.Look()).ConfigureAwait(false)), wanted.Entries);
        var own = Own();
        string next = Mark();
        // That can take a minute, and the switch may be off again. From here on something of ours may be there, also when the answer gets lost. Both in one step: whoever switches it off later finds what to take back.
        bool isStillOn = false;
        Note(state => (isStillOn = state.Linux.Contains(linux) && state.WayOf(linux) == own.Way) ? state with { LinuxDone = state.LinuxDone.SetItem(linux, "") } : state);
        if (!isStillOn) return;
        await RunIn(linux, LinuxSetup.TurnOn(facts, linux, wanted.Entries, wanted.Signs, places, own, wanted.Here.HiddenIn(linux))).ConfigureAwait(false);
        Note(state => state with { LinuxDone = state.LinuxDone.SetItem(linux, next), LinuxTells = facts.TellsForwarding ? state.LinuxTells.Add(linux) : state.LinuxTells.Remove(linux) });
        Show();
    }

    private async Task TakeFrom(string linux)
    {
        var facts = LinuxSetup.Read(await RunIn(linux, LinuxSetup.Look("")).ConfigureAwait(false));
        await RunIn(linux, LinuxSetup.TurnOff(facts)).ConfigureAwait(false);
        Forget(linux);
    }

    private void Forget(string linux) => Note(state => state with { LinuxDone = state.LinuxDone.Remove(linux), LinuxTells = state.LinuxTells.Remove(linux), LinuxFiles = state.LinuxFiles.Remove(linux) });

    // ---- What the agent asks

    private AgentView ViewOf(IReadOnlyList<Entry> entries) => AgentView.Of(entries, SigningKeys(entries)) with { Linux = State.LinuxWithApp.ToDictionary(name => name, name => State.LinuxTells.Contains(name)) };

    public AgentView View => view;
    public bool IsPaused => pc.IsLocked;

    // One question at a time. Whoever waited behind another one looks first whether it was answered by that.
    private readonly SemaphoreSlim asking = new(1);
    // Ends the question for the password. Held under the same lock as the vault itself.
    private CancellationTokenSource? answered;

    private static string Where(Judgement what) => what.Server?.Name ?? GitSites.Of(what.Host)?.Name ?? (what.Host is null ? T("a server that it doesn't name") : T("a server that isn't in your list"));

    public async Task<bool> Unlock(Judgement what, AgentClient client, CancellationToken stop)
    {
        await asking.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            using var until = CancellationTokenSource.CreateLinkedTokenSource(stop);
            lock (turn)
            {
                if (vault is not null) return true;
                answered = until;
            }
            // The person may open the vault in the main window meanwhile. Then nobody has to answer here any more.
            try { await questions.Locked(AskerOf(client), what.IsGit ? "" : Where(what), what.Key!.Name, until.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
            finally { lock (turn) answered = null; }
            return vault is not null;
        }
        finally { asking.Release(); }
    }

    public async Task<bool> UnlockKey(Judgement what, AgentClient client, CancellationToken stop)
    {
        string id = what.Key!.Id;
        bool IsReady() => vault?.Find(id)?.Current.Key is { IsLocked: false };
        // A lock of the vault ends the question, because the password would unlock nothing any more.
        var untilLocked = Volatile.Read(ref unlocked).Token;
        if (vault is null) return false;
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(stop, untilLocked);
        try
        {
            await asking.WaitAsync(ends.Token).ConfigureAwait(false);
            try
            {
                // The question before this one may have unlocked it.
                if (!IsReady()) await questions.LockedKey(AskerOf(client), what.IsGit ? "" : Where(what), what.Key.Name, id, ends.Token).ConfigureAwait(false);
            }
            finally { asking.Release(); }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
        return IsReady();
    }

    public async Task<AgentAnswer> Ask(Judgement what, AgentClient client, CancellationToken stop)
    {
        await asking.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if (vault is null) return AgentAnswer.Deny;
            var asker = AskerOf(client);
            var answer = what.IsGit ? await questions.Sign(asker, what.Key!.Name, GitName, what.Reason == AgentReason.KeyAsksEveryTime ? WhyAsked.EachTime : WhyAsked.FirstSignature, stop).ConfigureAwait(false)
                : await questions.Use(asker, Where(what), what.Server is null && GitSites.Of(what.Host) is null ? what.Host?.Fingerprint ?? "" : "", what.Key!.Name, what.Reason switch
                {
                    AgentReason.KeyAsksEveryTime => WhyAsked.EachTime,
                    AgentReason.OtherKey or AgentReason.OtherLogin => WhyAsked.OtherKey,
                    AgentReason.Forwarded => WhyAsked.HandedOn,
                    AgentReason.OldProgram => WhyAsked.OldProgram,
                    _ => WhyAsked.NotInList
                }, what.CanBeAllowedUntilLocked, stop).ConfigureAwait(false);
            return answer switch { Allowed.Once => AgentAnswer.Once, Allowed.UntilLocked => AgentAnswer.UntilLocked, _ => AgentAnswer.Deny };
        }
        finally { asking.Release(); }
    }

    public Task<Secret?> AskPassphrase(Judgement what, AgentClient client, bool wasWrong, CancellationToken stop) =>
        vault?.Find(what.Key!.Id) is { } entry ? AskFor(entry, AskerOf(client), what.IsGit ? "" : Where(what), stop) : Task.FromResult<Secret?>(null);

    /// <summary>Ask for the passphrase of a key until it is right or the person gives up.</summary>
    private async Task<Secret?> AskFor(Entry entry, Asker asker, string? where, CancellationToken stop)
    {
        Secret? right = null;
        // A passphrase helps nobody once the vault is locked. The question goes then, so that it doesn't hold back the next one.
        // The token comes first, so a lock in between has ended it.
        var untilLocked = Volatile.Read(ref unlocked).Token;
        if (vault is null) return null;
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(stop, untilLocked);
        await asking.WaitAsync(ends.Token).ConfigureAwait(false);
        try
        {
            await questions.Passphrase(asker, where, entry.Current.Key!.Name, (typed, keep) => Do(() =>
            {
                try { OpenKey(entry, typed).Dispose(); }
                catch (Problem problem) when (problem.Reason is Reason.WrongPassphrase or Reason.KeyNeedsPassphrase) { return false; }
                right?.Dispose();
                right = new Secret(typed.Bytes);
                if (keep && Open() is var open && open.Find(entry.Id) is { Current.Key: { } key } now) open.Change(draft => draft.Change(now, key with { Passphrase = draft.Store(right.Bytes) }));
                return true;
            }), ends.Token).ConfigureAwait(false);
            return right;
        }
        catch (OperationCanceledException)
        {
            right?.Dispose();
            throw;
        }
        finally { asking.Release(); }
    }

    public void Used(AgentUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        uses.Add(use);
        if (use.WasSigned) Mark(use.What.IsGit ? "" : use.What.Server?.Id ?? "", use.What.Key?.Id);
        else if (use.What.Reason == AgentReason.AskedRecently)
        {
            silenced = (AskerOf(use.Client), DateTime.Now);
            Show();
        }
    }

    public void Missed(SshManager.NoKeyFits what)
    {
        ArgumentNullException.ThrowIfNull(what);
        // Only for the sites that everybody knows. Another server may open with a password, and then nothing is wrong.
        if (GitSites.Of(what.Host) is { } site) questions.NoKey(AskerOf(what.Client), new(site.Name, site.Address));
    }

    /// <summary>This window used a key itself.</summary>
    private void NoteUse(Entry key, Entry? server, string where)
    {
        var shown = KeyIn(key.Current.Key!.Public);
        if (shown is null) return;
        uses.Add(new(DateTimeOffset.UtcNow, new(Own, "Windows", true), new(AgentVerdict.Quiet, AgentReason.OwnServer) { Key = new(key.Id, key.Current.Key.Name, shown, false), Server = new(server?.Id ?? "", where, "", key.Id, [], false) }, true));
    }

    // ---- Said no

    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(10);
    private (Asker Who, DateTime Since)? silenced;

    public void AskAgain()
    {
        agent.AskAgain();
        silenced = null;
        Show();
    }

    // ---- Who asks

    private static Asker AskerOf(AgentClient client) => AskerOf(client.Program, client.Place, client.Folder);

    /// <summary>What a person calls the program. The agent names the programs above each other: "ssh · git · Visual Studio Code".</summary>
    internal static Asker AskerOf(string program, string place, string folder)
    {
        string[] names = program.Split(" · ", StringSplitOptions.RemoveEmptyEntries);
        if (place != "Windows") return new(names is [var one, ..] ? one : null, place);
        if (names.Contains("git", StringComparer.OrdinalIgnoreCase)) return new("Git", folder);
        return names switch
        {
            [] => new(null, ""),
            ["ssh"] => new("ssh", ""),
            ["ssh", .., var above] => new("ssh", above),
            [var first, ..] => new(first, "")
        };
    }
}
