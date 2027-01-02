using System.Collections.Immutable;

namespace SshManager.Window;

using Site = SshManager.GitSite;

/// <summary>
/// Answers the window with the real engine. It owns the open vault, the agent that other programs ask, and what is written into the settings of ssh, Git and Linux. Everything can
/// be called from any thread. One change happens at a time, and after each one the window gets a new <see cref="Desk"/>.
/// </summary>
public sealed partial class RealDesk : IDesk, IAgentOwner, IAsyncDisposable
{
    private readonly IComputer pc;
    private readonly IQuestions questions;
    private readonly Action<Action> post;
    private readonly PcFile file;
    private readonly Agent agent;
    // One after the other: what writes the vault, the settings of ssh and Git, and backups.
    private readonly SemaphoreSlim one = new(1);
    private readonly Timer? clock;
    private volatile Vault? vault;
    private volatile Desk now = Desk.Empty;
    private volatile AgentView view = AgentView.Empty;
    // The ID of the vault, also while it is locked, and its names for that time. They change together with the vault, see Held. Null means that nobody knows the names yet, and that is no empty vault.
    private string id = "";
    private IReadOnlyList<Entry>? names;
    // It ends when this vault is not the open one any more, and with it every question that only makes sense then. A move to another place ends nothing.
    private CancellationTokenSource unlocked = new();
    private VaultFile lies;
    /// <summary>The drive of the vault, while it is away.</summary>
    private string away = "";
    private bool isFromBefore;
    // Why ssh and Git, or a Linux, don't have what they should have. Each part clears only its own words.
    // What went wrong, and not its words, because the person can choose another language meanwhile.
    private Exception? settingsTrouble, linuxTrouble;
    // The end of the app.
    private readonly CancellationTokenSource over = new();

    /// <param name="post">Runs something where the window lives. Without one it runs at once.</param>
    /// <param name="looksByItself">Look every few seconds what changed around the vault. A test does that itself.</param>
    public RealDesk(IComputer pc, IQuestions questions, Action<Action>? post = null, bool looksByItself = true)
    {
        ArgumentNullException.ThrowIfNull(pc);
        ArgumentNullException.ThrowIfNull(questions);
        (this.pc, this.questions, this.post) = (pc, questions, post ?? (run => run()));
        file = new(pc.DataFolder, pc.Name);
        agent = new(this);
        uses = new(pc.DataFolder);
        pc.Locked += WhenWindowsLocks;
        LookOutside();
        Show();
        // The pipe has a new name at each start, so ssh gets it also while the vault is locked. Then a program that needs a key can ask for the password.
        ApplyLater();
        // The folder of the program may lie somewhere else since the last time, and Windows would look for it at the old place.
        if (State.StartsWithWindows) Later(() =>
        {
            // The switch shows what is true.
            try { pc.StartWithWindows(true, State.WaitsForDrive); }
            catch (Problem) { Note(state => state with { StartsWithWindows = false }); Show(); }
            return Task.CompletedTask;
        });
        if (looksByItself) clock = new(_ => Tick(), null, Every, Every);
    }

    public Desk Now => now;
    public event Action? Changed;

    private PcState State => file.Now;
    private VaultHere Here => State.Vaults.GetValueOrDefault(id) ?? new();
    /// <summary>A choice of the person: written, or refused.</summary>
    private void Keep(Func<PcState, PcState> change) => file.Change(change);
    /// <summary>What was seen or done already. It never fails, see <see cref="PcFile.Note"/>.</summary>
    private void Note(Func<PcState, PcState> change) => file.Note(change);
    private void NoteHere(Func<VaultHere, VaultHere> change) => NoteOf(id, change);
    /// <summary>The same for a job that belongs to one vault. Another one can be chosen while it goes on.</summary>
    private void NoteOf(string vault, Func<VaultHere, VaultHere> change) => file.Note(OfVault(vault, change));
    private VaultHere HereOf(Vault open) => State.Vaults.GetValueOrDefault(open.Id) ?? new();

    private static Func<PcState, PcState> OfVault(string id, Func<VaultHere, VaultHere> change) => state =>
    {
        if (id.Length == 0) return state;
        var before = state.Vaults.GetValueOrDefault(id) ?? new();
        var next = change(before);
        return next == before ? state : state with { Vaults = state.Vaults.SetItem(id, next) };
    };

    /// <summary>
    /// The vault was locked while something needed it. The words are true for every job that changes something once, because nothing after that needs the vault: it is an <see cref="Afterwards"/>. A job that has done
    /// something already and can't go on says so itself.
    /// </summary>
    private sealed class LockedProblem(Exception? inner = null) : DeskProblem(T("The vault was locked in the meantime. Nothing was changed."), inner);

    private Vault Open() => vault ?? throw new LockedProblem();

    /// <summary>One look at the vault, or at what is known while it is locked. The two never mix: between them the list would be empty, and ssh would lose every server.</summary>
    private (string Id, Vault? Open, IReadOnlyList<Entry>? Entries) Held()
    {
        // Whoever takes the vault away does it under the same lock and closes it afterwards.
        lock (turn) return vault is { } open ? (open.Id, open, [.. open.Entries]) : (id, null, names);
    }

    private IReadOnlyList<Entry> Entries => Held().Entries ?? [];

    // ---- One thing after the other

    /// <summary>Do something that takes a moment, away from the window. What the engine refuses comes back in words.</summary>
    private async Task<TMade> Do<TMade>(Func<Task<TMade>> work)
    {
        await one.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(work).ConfigureAwait(false); }
        catch (Exception error) when (InWords(error) is { } said) { throw said; }
        finally { one.Release(); }
    }

    private Task<TMade> Do<TMade>(Func<TMade> work) => Do(() => Task.FromResult(work()));
    private Task Do(Action work) => Do(() => { work(); return true; });

    /// <summary>The same for something small that the window waits for.</summary>
    private void DoNow(Action work)
    {
        try { work(); }
        catch (Exception error) when (InWords(error) is { } said) { throw said; }
    }

    /// <summary>What follows a job that is done, for example another look at the backups. The job stays done, also when the vault was locked right after it.</summary>
    private static void Afterwards(Action look)
    {
        try { look(); }
        catch (Exception error) when (InWords(error) is not null) { }
    }

    /// <summary>What the person reads for an error that can happen on any PC. Null for a mistake of ours.</summary>
    private static DeskProblem? InWords(Exception error) => error switch
    {
        DeskProblem said => said,
        Problem problem => Sentences.Of(problem),
        ObjectDisposedException => new LockedProblem(error),
        IOException or UnauthorizedAccessException => new(T("Windows didn't let us read or write a file: {0}", error.Message), error),
        _ => null
    };

    // What nobody waits for. A test can. A Linux has its own lane, because it can need a minute to answer, and nothing else waits for that.
    private Task later = Task.CompletedTask, linuxLater = Task.CompletedTask;
    private readonly Lock lane = new();
    private readonly SemaphoreSlim oneLinux = new(1);
    internal Task Settled { get { lock (lane) return Task.WhenAll(later, linuxLater); } }
    /// <summary>ssh and Git have what was changed so far. A Linux may still be busy.</summary>
    private Task Written { get { lock (lane) return later; } }
    // One look at every Linux waits already, and it brings whatever is true when it begins.
    private bool linuxWaits;

    /// <param name="tell">Gets why it failed, or nothing when it went well.</param>
    private void Later(Func<Task> work, Action<Exception?>? tell = null)
    {
        lock (lane) later = After(later, one, work, tell);
    }

    private async Task After(Task before, SemaphoreSlim turnOf, Func<Task> work, Action<Exception?>? tell)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
        Exception? trouble = null;
        await turnOf.WaitAsync().ConfigureAwait(false);
        try
        {
            // The next start does it.
            if (over.IsCancellationRequested) return;
            await work().ConfigureAwait(false);
        }
        catch (Exception error) when (InWords(error) is not null) { trouble = error; }
        catch (OperationCanceledException) { return; }
        finally { turnOf.Release(); }
        tell?.Invoke(trouble);
    }

    /// <summary>ssh, Git and every Linux get what the vault and the person say, or lose it.</summary>
    private void ApplyLater()
    {
        var state = State;
        if (state.IsOnSomewhere || (state.IsWritten && !isLent)) Later(Apply, said => Tell(ref settingsTrouble, said));
        if (state.Linux.IsEmpty && !state.LinuxToLeave.Any()) return;
        lock (lane)
        {
            // A Linux that doesn't answer takes a minute. Ten changes must not become ten minutes.
            if (linuxWaits) return;
            linuxWaits = true;
            linuxLater = After(linuxLater, oneLinux, async () =>
            {
                Task written;
                lock (lane) (linuxWaits, written) = (false, later);
                // It needs what lies beside the files for ssh.
                await written.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                await ApplyToLinux().ConfigureAwait(false);
            }, said => Tell(ref linuxTrouble, said));
        }
    }

    private void Tell(ref Exception? trouble, Exception? found)
    {
        bool isSame = Said(trouble) == Said(found);
        trouble = found;
        if (!isSame) Show();
    }

    private static string Said(Exception? trouble) => trouble is null ? "" : InWords(trouble)?.Message ?? "";

    /// <summary>The person chose another language. Everything that is in words here is put into words again.</summary>
    public void SpeakAgain() => Show();

    // ---- What the window sees

    // One picture after the other. Without this a picture that was begun while the vault was open could come after the one of the lock.
    private readonly Lock picture = new();

    /// <summary>Put a new picture of everything together and say so.</summary>
    private void Show()
    {
        lock (picture)
            while (true)
            {
                var (_, open, known) = Held();
                var entries = known ?? [];
                try
                {
                    view = ViewOf(entries);
                    now = Make(open, entries);
                    break;
                }
                // The vault was locked, or another one took its place, while this one was read.
                catch (ObjectDisposedException) when (vault != open) { }
            }
        post(() => Changed?.Invoke());
    }

    private Desk Make(Vault? open, IReadOnlyList<Entry> entries)
    {
        var state = State;
        var there = pc.Linuxes;
        // The usual login of each, and every other one that the person wanted.
        var logins = state.Linux.Concat(state.LinuxNeeds.Keys).Where(name => LinuxName.Parts(name).Login.Length > 0 && HereOf(there, name) is not null).Distinct();
        var linux = there.Select(one => one.Name).Concat(logins).OrderBy(name => LinuxName.Parts(name).Linux, StringComparer.CurrentCultureIgnoreCase).ThenBy(name => LinuxName.Parts(name).Login, StringComparer.Ordinal).Select(name =>
        {
            var made = new LinuxNow(name, state.Linux.Contains(name)) { Way = state.WayOf(name), Minutes = state.LinuxMinutes.GetValueOrDefault(name), Files = state.LinuxFiles.GetValueOrDefault(name)?.Count ?? 0 };
            return state.LinuxNeeds.GetValueOrDefault(name) is not LinuxNeeds.Nothing and var needs ? made with { WhyNot = Sentences.Of(needs, made.Shown), Needs = needs } : made;
        });
        var shown = new PcNow(state.Windows, state.Git, NameOf(entries, Here.SignsWith), [.. linux], state.LockAfter, state.StartsWithWindows) { HasGit = pc.Git is not null, LocksWithWindows = state.LocksWithWindows, StartsWhenNeeded = state.StartsWhenNeeded, WaitsForDrive = state.WaitsForDrive };
        string trouble = Said(settingsTrouble ?? linuxTrouble);
        var made = state.Vault.Length == 0 ? Desk.Empty with { Pc = shown }
            : open is not null ? new Desk(MakeVault(open), true, shown, MakePlaces(entries), MakeKeys(open, entries), Here.Left) { Silenced = silenced?.Who.Words ?? "", Tunnels = MakeTunnels() }
            : new Desk(MakeVault(null), false, shown, [], [], Here.Left);
        return made with { Trouble = trouble, IsForgetful = file.IsOwed && file.Unread.Length == 0, Unread = file.Unread, IsRaised = pc.IsRaised };
    }

    /// <summary>The name of an entry. Two PCs can give two keys the same name. Then the second one gets a number, so that the person can tell them apart and choose either.</summary>
    private static string NameOf(IReadOnlyList<Entry> entries, string? id)
    {
        if (id is null || entries.FirstOrDefault(entry => entry.Id == id)?.Current is not { } now) return "";
        if (now.Key is not { } key) return now.Server?.Name ?? "";
        int before = entries.Count(entry => entry.Current.Key?.Name == key.Name && string.CompareOrdinal(entry.Id, id) < 0);
        return before == 0 ? key.Name : $"{key.Name} ({Number(before + 1)})";
    }

    private static Entry KeyNamed(IReadOnlyList<Entry> entries, string name) => entries.FirstOrDefault(entry => entry.Current.Key is not null && NameOf(entries, entry.Id) == name) ?? throw new DeskProblem(T("The key {0} isn't in your vault any more.", name));

    public void Leave(string hint)
    {
        NoteHere(here => here with { Left = here.Left.Contains(hint) ? here.Left : here.Left.Add(hint) });
        Show();
    }

    // ---- Every few seconds

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
    private int isTicking, ticks;
    private sealed record Seen(DateTimeOffset At, TimeSpan Alone);
    // Nothing right after the vault was opened. From then on it counts.
    private volatile Seen? lastSeen;

    /// <summary>What another PC saved, whether the drives are there, and whether the person has gone.</summary>
    /// <param name="at">For a test. Otherwise it is now.</param>
    internal void Tick(DateTimeOffset? at = null)
    {
        if (over.IsCancellationRequested) return;
        // This comes first and by itself. A drive that doesn't answer can hold up the rest, and the vault of somebody who has gone is locked all the same.
        var gone = Gone(at ?? DateTimeOffset.UtcNow);
        if (vault is not null && State.LockAfter is > 0 and var minutes && gone >= TimeSpan.FromMinutes(minutes)) Lock();
        if (Interlocked.Exchange(ref isTicking, 1) == 1) return;
        try
        {
            if (file.Unread.Length > 0 && file.ReadAgain())
            {
                LookOutside();
                // Only now it is known where they lie.
                if (vault is { } known) Afterwards(() => LookAtBackups(known));
                Follow();
            }
            if (silenced is { } said && DateTime.Now - said.Since > Quiet) { silenced = null; Show(); }
            if (file.IsOwed)
            {
                file.WriteOwed();
                if (!file.IsOwed) Show();
            }
            // Once a minute is enough for what follows.
            bool isMinute = ++ticks % 12 == 0;
            // Another program may have held the settings only for a moment.
            if (isMinute && settingsTrouble is not null) Later(Apply, said => Tell(ref settingsTrouble, said));
            if (vault is not { } open)
            {
                // The page waits for a stick or for somebody who unlocks the drive, and it goes on by itself. It also says so when the drive goes.
                string path = State.Vault;
                if (path.Length > 0 && ((pc.Away(path) ?? "") != away || lies == VaultFile.Missing && File.Exists(path)))
                {
                    LookOutside();
                    Show();
                }
                return;
            }
            if (isMinute)
            {
                // One that starts with its Linux runs by then, and somebody has to keep that Linux running.
                if (State.Tunnels.Values.Any(all => all.Any(one => one.StartsWithLinux))) _ = LookAtTunnelsQuietly();
                SaveUses(open);
                if (LookBeside(open)) Show();
            }
            LookAround(open);
        }
        // Nobody waits for this. The next one looks again, and an error here must not take the keys away.
        catch (Exception error) when (InWords(error) is not null) { }
        finally { Volatile.Write(ref isTicking, 0); }
    }

    /// <summary>
    /// The longest time without the person since the last look. The clock of the app stands still while the PC sleeps, and whoever wakes it up touches it. So the time between the last touch before
    /// and the first one after it counts as well.
    /// </summary>
    private TimeSpan Gone(DateTimeOffset at)
    {
        var alone = pc.Alone;
        var gone = lastSeen is { } last && at - last.At - alone + last.Alone is var between && between > alone ? between : alone;
        lastSeen = new(at, alone);
        return gone;
    }

    private void WhenWindowsLocks()
    {
        if (State.LocksWithWindows) Lock();
    }

    /// <summary>The keys stop at once. What is just being written comes to its end, and what has not begun is for the next start.</summary>
    public async ValueTask DisposeAsync()
    {
        if (over.IsCancellationRequested) return;
        await over.CancelAsync().ConfigureAwait(false);
        pc.Locked -= WhenWindowsLocks;
        Lock();
        if (clock is not null) await clock.DisposeAsync().ConfigureAwait(false);
        await Settled.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        // A backup or a move that the person began. Work in a Linux can need the other turn too, so it comes first here as well.
        await oneLinux.WaitAsync().ConfigureAwait(false);
        await one.WaitAsync().ConfigureAwait(false);
        // What a terminal got for one login doesn't stay.
        if (State is { IsWritten: true, IsOnSomewhere: false })
            try { await TakeBack().ConfigureAwait(false); }
            catch (Problem) { }
        if (door is not null) await door.DisposeAsync().ConfigureAwait(false);
        Afterwards(uses.WriteOwed);
        one.Dispose();
        oneLinux.Dispose();
        over.Dispose();
    }
}
