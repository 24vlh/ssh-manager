using System.Collections.Immutable;
using System.Text;

namespace SshManager.Window;

/// <summary>The vault itself: open and locked, password and code, backups and other copies.</summary>
public sealed partial class RealDesk
{
    private readonly UseLog uses;
    private (int Number, DateTimeOffset At)? outside;
    private Paper? paper;

    public Vault? Vault => vault;
    public CodeShape CodeShape { get; } = new(RecoveryCode.Groups, RecoveryCode.Size, RecoveryCode.Letters, (group, typed) => RecoveryCode.CanBe(group, typed));

    public string FreePath(string name)
    {
        string path = Path.Combine(pc.VaultFolder, name + ".sshvault");
        for (int number = 2; File.Exists(path); number++) path = Path.Combine(pc.VaultFolder, $"{name} {number}.sshvault");
        return path;
    }

    // ---- Open and lock

    private static void Check(Secret password)
    {
        char[] letters = Letters(password);
        try { if (PasswordRules.Refuses(letters) is { } why) throw new Problem(why); }
        finally { Array.Clear(letters); }
    }

    // As letters for the parts of the engine that read them. The caller clears them.
    private static char[] Letters(Secret typed)
    {
        char[] letters = GC.AllocateArray<char>(Encoding.UTF8.GetCharCount(typed.Bytes), pinned: true);
        Encoding.UTF8.GetChars(typed.Bytes, letters);
        return letters;
    }

    public Task Create(string path, Secret password) => Do(() =>
    {
        Check(password);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Enter(Vault.Create(path, password));
    });

    public Task<bool> Open(Secret password) => Do(() =>
    {
        if (vault is not null)
        {
            Show();
            return true;
        }
        try
        {
            Enter(Vault.Open(State.Vault, password));
            return true;
        }
        catch (Problem problem) when (problem.Reason == Reason.WrongPassword) { return false; }
        catch (Problem problem) when (problem.Reason is Reason.Missing or Reason.Damaged or Reason.NotAVault)
        {
            // It went away while the person typed. The page says what is left to do.
            LookOutside();
            Show();
            throw;
        }
    });

    // Held only while one vault takes the place of another one or of none. Whoever keeps something of an open vault looks under it whether that vault is still the open one.
    private readonly Lock turn = new();

    /// <summary>From here on this vault is open, in place of another one or of none. What can't be looked at afterwards keeps nobody from their keys.</summary>
    private void Enter(Vault opened)
    {
        // What an interrupted save left behind becomes one whole file again. A drive without room for that keeps both files, and they open all the same.
        if (opened.From != OpenedFrom.Vault)
            try { opened.Change(_ => { }); }
            catch (Problem) { }
        Vault? before;
        // To check a password takes a second. Whoever locks Windows in that time wants the vault locked.
        bool stays;
        lock (turn)
            if (!(stays = over.IsCancellationRequested || (pc.IsLocked && State.LocksWithWindows)))
            {
                (before, vault) = (vault, opened);
                (id, names, lies, isFromBefore, lockedFor, lastSeen) = (opened.Id, null, VaultFile.Fine, opened.From == OpenedFrom.Previous, null, null);
                opened.Changed += WhenChanged;
                _ = answered?.CancelAsync();
            }
            else before = null;
        Remember(opened.Path, opened.Id);
        if (stays)
        {
            opened.Dispose();
            LookOutside();
            Show();
            throw new DeskProblem(T("Windows was locked in the meantime, so your vault stays locked too. Type the password once more."));
        }
        if (before is not null) Leave(before);
        Afterwards(opened.ForgetOld);
        // A lock that came in between has closed the list already, and nobody would close it again.
        Afterwards(() => { lock (turn) if (vault == opened) uses.Open(opened); });
        Afterwards(() => LookAtFiles(opened));
        Afterwards(() => LookAtBackups(opened));
        Afterwards(() => LookBeside(opened));
        Follow();
    }

    private DateTime changedAt = DateTime.MinValue;

    private void WhenChanged()
    {
        changedAt = DateTime.Now;
        Follow();
    }

    /// <summary>The window shows it, and ssh and Git follow. Whoever changes the vault or what this PC knows about it ends with this.</summary>
    private void Follow()
    {
        Show();
        ApplyLater();
    }

    /// <summary>From here on no key works any more. It never touches the drive of the vault, which may not answer. What is known about the vault now holds until somebody could look again.</summary>
    public void Lock()
    {
        Vault? open;
        lock (turn)
        {
            if ((open = vault) is null) return;
            // ssh keeps the servers of this moment, also when the last change isn't written for it yet.
            names = State.IsOnSomewhere || isLent || file.Unread.Length > 0 ? PublicPart.Read(PublicPart.Write(open.Entries)) : null;
            (vault, outside, lies, isFromBefore) = (null, open.Recovery, lies == VaultFile.GoneWhileOpen ? VaultFile.Missing : VaultFile.Fine, false);
        }
        Leave(open);
        Show();
        Later(() =>
        {
            Afterwards(uses.WriteOwed);
            LookOutside();
            Show();
            return Task.CompletedTask;
        });
    }

    /// <summary>This vault is not the open one any more. Everything that came from it goes.</summary>
    private void Leave(Vault before)
    {
        agent.Forget();
        before.Changed -= WhenChanged;
        uses.Close(before);
        Drop(ref paper);
        Drop(ref compared);
        Drop(ref found);
        silenced = null;
        before.Dispose();
        // Whoever listens does it on another thread, so that nobody who locks waits for them.
        _ = Interlocked.Exchange(ref unlocked, new()).CancelAsync();
    }

    /// <summary>Keep something with secrets for as long as this vault is the open one. When it was locked in the meantime, nothing is kept.</summary>
    private void Hold<T>(Vault open, ref T? place, T next) where T : class, IDisposable
    {
        T? before;
        lock (turn)
        {
            if (vault != open)
            {
                next.Dispose();
                throw new LockedProblem();
            }
            (before, place) = (place, next);
        }
        before?.Dispose();
    }

    private static void Drop<T>(ref T? place) where T : class, IDisposable => Interlocked.Exchange(ref place, null)?.Dispose();

    private void SaveUses(Vault open)
    {
        // The list is a help. A drive that is full must not keep a vault open.
        try { uses.Save(open); }
        catch (Problem) { }
    }

    // Why this program locked it by itself, or null.
    private Reason? lockedFor;

    /// <summary>What can be known without the password. Nothing changes when a vault was opened or another one was chosen in the meantime.</summary>
    private void LookOutside()
    {
        string path = State.Vault, its = State.IdOf(path);
        (int, DateTimeOffset)? code = null;
        var there = VaultFile.Fine;
        if (path.Length > 0)
            try { (its, code) = (Vault.ReadId(path), Vault.ReadRecovery(path)); }
            catch (Problem problem)
            {
                // The engine opens what an interrupted save left beside it.
                if (problem.Reason != Reason.MadeByNewerVersion && !File.Exists(path + ".new") && !File.Exists(path + ".previous")) there = problem.Reason is Reason.Missing or Reason.CannotRead ? VaultFile.Missing : VaultFile.Damaged;
            }
        string gone = path.Length > 0 ? pc.Away(path) ?? "" : "";
        lock (turn)
        {
            if (vault is not null || State.Vault != path) return;
            if (its != id) (names, copies) = (null, new([], [], [], false, null));
            // The settings of this PC may have been read only now.
            names ??= PublicPart.Read(State.Vaults.GetValueOrDefault(its)?.Public ?? "");
            (outside, lies, id, away) = (code, there, its, gone);
        }
    }

    /// <param name="its">The ID of the vault there, or null when nobody has opened it yet.</param>
    private void Remember(string path, string? its = null) => Note(state =>
    {
        // A backup or a file on a stick isn't a vault of this PC.
        ImmutableArray<string> others = [.. state.Others.Prepend(state.Vault).Where(other => other.Length > 0 && !IsSame(other, path) && !IsBackup(other)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8)];
        return state with
        {
            Vault = path, Others = others.SequenceEqual(state.Others) ? state.Others : others,
            Ids = others.Append(path).Select(one => (Path: one, Id: its is not null && IsSame(one, path) ? its : state.IdOf(one))).Where(one => one.Id.Length > 0).ToImmutableDictionary(one => one.Path, one => one.Id)
        };
    });

    private static bool IsSame(string one, string two) => PcState.IsSame(one, two);
    private bool IsBackup(string path) => SshManager.Backups.Read(path) is not null || pc.GoesAway(path);

    public void Choose(string path) => DoNow(() =>
    {
        if (Here.Backup is { } place && IsSame(place.Folder, path) && !Directory.Exists(path)) throw new DeskProblem(T("The folder {0} isn't there. Connect its drive and try again.", path));
        if (Directory.Exists(path)) path = SshManager.Backups.List(State.IdOf(State.Vault), path) is [var newest, ..] ? newest.Path : throw new DeskProblem(T("There is no backup of this vault in {0} any more.", path));
        Lock();
        lockedFor = null;
        Remember(path);
        LookOutside();
        Follow();
    });

    public void ForgetOthers() => DoNow(() =>
    {
        // At once and not with the next note: whoever does this on somebody else's PC may leave right after it.
        Keep(state =>
        {
            string own = state.IdOf(state.Vault);
            return state with
            {
                Others = [], Ids = own.Length == 0 ? state.Ids.Clear() : ImmutableDictionary<string, string>.Empty.Add(state.Vault, own),
                Vaults = state.Vaults.RemoveRange(state.Vaults.Keys.Where(one => one != own && one != id))
            };
        });
        Show();
    });

    /// <summary>
    /// The copy that was just made holds the vault from now on. What this PC knows about it stays, because the vault is the same, and so do the permissions. When somebody locked the vault while the
    /// copy was written, the copy counts all the same, and it is locked too. It may be the only good one.
    /// </summary>
    private void Go(Vault before, Vault next)
    {
        bool isOpen;
        lock (turn)
            if (isOpen = vault == before)
            {
                vault = next;
                next.Changed += WhenChanged;
            }
        // Another vault was chosen meanwhile. That is what counts then.
        bool isSame = IsSame(State.Vault, before.Path);
        if (isOpen)
        {
            before.Changed -= WhenChanged;
            Drop(ref compared);
            before.Dispose();
            lies = VaultFile.Fine;
        }
        else next.Dispose();
        if (isSame) Remember(next.Path, before.Id);
        if (!isOpen) LookOutside();
    }

    public Task MoveIn(string path) => Do(() =>
    {
        var open = Open();
        string from = open.Path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var at = SshManager.Backups.Read(from)?.At ?? File.GetLastWriteTime(from);
        var next = open.CopyTo(path);
        var place = new BackupPlace(Path.GetDirectoryName(from)!, at, true, KeysOf(next));
        Note(OfVault(open.Id, here => here with { Backup = here.Backup ?? place }));
        Go(open, next);
        if (vault == next) Afterwards(() => LookAtBackups(next));
        Show();
    });

    public Task SaveAgain(string path) => Do(() =>
    {
        var open = Open();
        if (IsSame(Path.GetFullPath(path), open.Path))
        {
            open.Change(_ => { });
            lies = VaultFile.Fine;
        }
        else Go(open, open.CopyTo(path));
        Show();
    });

    // ---- Password and recovery code

    public Task<NewCode?> OpenWithCode(Secret code, Secret password) => Do(() =>
    {
        Check(password);
        char[] letters = Letters(code);
        Vault opened;
        try { opened = Vault.OpenWithRecoveryCode(State.Vault, letters); }
        catch (Problem problem) when (problem.Reason == Reason.WrongRecoveryCode) { return null; }
        finally { Array.Clear(letters); }
        NewRecoveryCode next;
        try { next = opened.ChangePassword(null, password, withCode: true)!; }
        catch { opened.Dispose(); throw; }
        try { Enter(opened); }
        catch (DeskProblem problem)
        {
            next.Dispose();
            throw WithoutCode(problem);
        }
        catch { next.Dispose(); throw; }
        return ToNewPaper(opened, next);
    });

    // The new password is in the vault, and the old code is not. Whoever hears only that it was locked would type the old one.
    private static DeskProblem WithoutCode(Exception error) => new(T("The vault was locked in the meantime. Your new password counts already. There is no recovery code now, so make one after you have opened the vault."), error);

    public Task<(bool IsRight, NewCode? Code)> ChangePassword(Secret now, Secret next, bool withCode) => Do<(bool, NewCode?)>(() =>
    {
        Check(next);
        var open = Open();
        NewRecoveryCode? code;
        try { code = open.ChangePassword(now, next, withCode); }
        catch (Problem problem) when (problem.Reason == Reason.WrongPassword) { return (false, null); }
        HasNewKey(open);
        return (true, code is null ? null : ToNewPaper(open, code));
    });

    public Task<NewCode?> MakeCode(Secret password) => Do(() =>
    {
        var open = Open();
        try { return ToPaper(open, open.PrepareRecoveryCode(password)); }
        catch (Problem problem) when (problem.Reason == Reason.WrongPassword) { return null; }
    });

    /// <summary>A recovery code that the person is writing down.</summary>
    private sealed record Paper(NewCode Shown, NewRecoveryCode Made) : IDisposable
    {
        public void Dispose() => Made.Dispose();
    }

    private NewCode ToPaper(Vault open, NewRecoveryCode made)
    {
        var shown = new NewCode(made.Number, () => Secret.FromText(made.Letters), (group, typed) => RecoveryCode.IsGroup(made.Letters, group, typed));
        Hold(open, ref paper, new(shown, made));
        return shown;
    }

    private NewCode ToNewPaper(Vault open, NewRecoveryCode made)
    {
        try { return ToPaper(open, made); }
        catch (LockedProblem problem) { throw WithoutCode(problem); }
    }

    public Task KeepCode(NewCode code) => Do(() =>
    {
        var open = Open();
        if (paper is not { } own || own.Shown != code) throw new Problem(Reason.CodeOutdated);
        open.Keep(own.Made);
        Drop(ref paper);
        HasNewKey(open);
    });

    public void DropCode(NewCode code)
    {
        if (paper is { } own && own.Shown == code) Drop(ref paper);
    }

    public Task<bool> EndCode(Secret password) => Do(() =>
    {
        var open = Open();
        try { open.EndRecoveryCode(password); }
        catch (Problem problem) when (problem.Reason == Reason.WrongPassword) { return false; }
        HasNewKey(open);
        return true;
    });

    /// <summary>Something else opens the vault now. The backups from before still open with what is over.</summary>
    private void HasNewKey(Vault open)
    {
        Afterwards(() => LookAtBackups(open));
        Show();
    }

    private static bool Knows(Vault open, Secret password)
    {
        try { open.Confirm(password); return true; }
        catch (Problem problem) when (problem.Reason == Reason.WrongPassword) { return false; }
    }

    // ---- Backups

    private sealed record Copies(ImmutableArray<BackupFile> All, ImmutableArray<BackupFile> Old, ImmutableArray<(string Name, bool IsKey)> OnlyInOld, bool IsAway, SaveMark? Has)
    {
        /// <summary>Why the folder is there and doesn't show what it has.</summary>
        public Problem? Unread { get; init; }
    }

    private volatile Copies copies = new([], [], [], false, null);
    private DateTime failedAt = DateTime.MinValue;

    public ImmutableArray<BackupFile> Backups => copies.All;

    private static BackupFile Shown(Backup backup) => new(backup.Path, backup.At, backup.IsAutomatic);
    private static ImmutableArray<string> KeysOf(Vault open) => [.. open.Entries.Where(entry => entry.Current.Key is not null).Select(entry => entry.Id)];

    private void LookAtBackups(Vault open)
    {
        var next = LookInBackups(open);
        // They belong to this vault. Another one can be the open one by now.
        lock (turn) if (vault == open) copies = next;
    }

    private Copies LookInBackups(Vault open)
    {
        if (HereOf(open).Backup is not { } place) return new([], [], [], false, null);
        if (!Directory.Exists(place.Folder)) return new([], [], [], true, copies.Has);
        IReadOnlyList<Backup> all, old;
        try { (all, old) = (SshManager.Backups.List(open, place.Folder), SshManager.Backups.WithOldKey(open, place.Folder)); }
        catch (Problem problem)
        {
            // The folder is there and doesn't show what it has. So nobody can say that a backup is good, and none is made there.
            return new([], [], [], true, copies.Has) { Unread = problem };
        }
        SaveMark? has = null;
        var gone = open.Data.Entries.Where(entry => entry.IsRemoved && entry.Current.Was is not null).ToDictionary(entry => entry.Id);
        ImmutableArray<string> keys = [];
        foreach (var backup in all.Except(old))
        {
            if (gone.Count == 0 && has is not null) break;
            try
            {
                using var copy = open.OpenCopy(backup.Path);
                if (has is null) (has, keys) = (copy.Data.LastSave, KeysOf(copy));
                foreach (var entry in copy.Entries) gone.Remove(entry.Id);
            }
            catch (Problem) { }
        }
        // What the drive really has counts, and not what was written down once.
        if (all.Count > 0 && (place.At != all[0].At || !place.Keys.SequenceEqual(keys))) NoteOf(open.Id, here => here with { Backup = place with { At = all[0].At, Keys = keys } });
        return new([.. all.Select(Shown)], [.. old.Select(Shown)], old.Count == 0 ? [] : [.. gone.Values.Select(entry => (entry.Current.Was!.Name, entry.Current.Was.IsKey))], false, has);
    }

    public Task BackUp(string folder, bool byItself) => Do(() => BackUp(Open(), folder, byItself, isAutomatic: false));

    private void BackUp(Vault open, string folder, bool byItself, bool isAutomatic)
    {
        try
        {
            if (!Directory.Exists(folder)) throw new DeskProblem(T("The folder {0} isn't there. Is its drive connected? Nothing was changed.", folder));
            var made = SshManager.Backups.Make(open, folder, isAutomatic: isAutomatic);
            failedAt = DateTime.MinValue;
            // What it has is looked up in it right after this. After a lock the next opening does that.
            NoteOf(open.Id, here => here with { Backup = new(folder, made.At, byItself, here.Backup?.Keys ?? []) });
        }
        catch (Problem problem) when (HereOf(open).Backup is { } last && IsSame(last.Folder, folder))
        {
            failedAt = DateTime.Now;
            NoteOf(open.Id, here => here with { Backup = here.Backup! with { Why = problem.Reason, About = problem.Detail } });
            Show();
            throw;
        }
        Afterwards(() => LookAtBackups(open));
        Show();
    }

    public Task DeleteOldBackups() => Do(() =>
    {
        var open = Open();
        if (HereOf(open).Backup is not { } place) return;
        IReadOnlyList<Backup> left;
        try { left = SshManager.Backups.DeleteOld(open, place.Folder).Left; }
        catch (Problem problem) when (problem.Reason == Reason.NotInBackup) { throw new DeskProblem(T("No backup has everything that is in your vault now. Back up first. Nothing was deleted."), problem); }
        Afterwards(() => LookAtBackups(open));
        Show();
        if (left.Count > 0) throw new DeskProblem(Count("One older backup is still there, because Windows didn't let us delete it. Does another program use it?", "{0} older backups are still there, because Windows didn't let us delete them. Does another program use them?", left.Count));
    });

    /// <summary>Look at the vault on its drive and at the drive of the backups. Make the backup that is due.</summary>
    private void LookAround(Vault open)
    {
        try
        {
            var found = open.Refresh() is OnDrive.Gone or OnDrive.Broken or OnDrive.CannotRead ? VaultFile.GoneWhileOpen : VaultFile.Fine;
            if (found != lies)
            {
                lies = found;
                Show();
            }
        }
        catch (Problem problem) when (problem.Reason is Reason.KeyChangedElsewhere or Reason.OtherVault)
        {
            lockedFor = problem.Reason;
            Lock();
            // Its file has another code now than the one that was open, and that is what the person has to know.
            LookOutside();
            Show();
            return;
        }
        if (HereOf(open).Backup is not { } place) return;
        bool was = copies.IsAway;
        if (Directory.Exists(place.Folder) == was) LookAtBackups(open);
        if (copies.IsAway != was) Show();
        if (copies.IsAway || !place.ByItself || copies.Has == open.Data.LastSave || DateTime.Now - changedAt < TimeSpan.FromSeconds(3) || DateTime.Now - failedAt < Quiet) return;
        // The page of the vault shows why it failed.
        Later(() =>
        {
            // Another one may have been made while this one waited for its turn.
            if (vault is { } now && HereOf(now).Backup is { ByItself: true } still && copies.Has != now.Data.LastSave) BackUp(now, still.Folder, byItself: true, isAutomatic: true);
            return Task.CompletedTask;
        });
    }

    // ---- Another copy of the vault

    /// <summary>Other copies of the vault, open for as long as the person chooses from them.</summary>
    private sealed class Compared : IDisposable
    {
        private readonly List<Vault> copies = [];
        public Dictionary<string, (Comparison With, DifferenceLine Line)> Lines { get; } = [];

        public Comparison Add(Vault open, Vault copy)
        {
            copies.Add(copy);
            return new(open, copy);
        }

        public void Dispose()
        {
            foreach (var copy in copies) copy.Dispose();
        }
    }

    private Compared? compared;

    public Task<ImmutableArray<Difference>?> Compare(string? path, Secret? password = null) => Do<ImmutableArray<Difference>?>(() =>
    {
        var open = Open();
        var found = new List<Difference>();
        var all = new Compared();
        void Look(Vault copy, DateTime? from)
        {
            var with = all.Add(open, copy);
            foreach (var line in with.Lines.Where(line => line.There is not null))
            {
                string which = line.Kind + " " + line.Id;
                if (!all.Lines.TryAdd(which, (with, line))) continue;
                var kind = line.Kind == SshManager.Difference.OnlyThere ? DifferenceKind.OnlyThere : DifferenceKind.Changed;
                string detail = kind == DifferenceKind.OnlyThere ? About(line.There!) : string.Join(", ", Differs(line.Here!, line.There!).Select(one => T("{0} {1}, now {2}", one.What, one.There, one.Here)));
                found.Add(new(which, kind, line.Name, detail.Length > 0 ? detail : T("Another file or passphrase"), line.IsKey) { From = from });
            }
        }
        bool isWhole = false;
        try
        {
            if (path is null)
                foreach (var backup in copies.All)
                    try { Look(open.OpenCopy(backup.Path), backup.At); }
                    // Something old opens this one, or it is damaged. The others have what they have.
                    catch (Problem) { }
            else
            {
                if (CopyAt(open, path, password) is not { } copy) return null;
                Look(copy, null);
            }
            isWhole = true;
        }
        finally { if (!isWhole) all.Dispose(); }
        Hold(open, ref compared, all);
        return [.. found.OrderBy(one => one.Kind).ThenByDescending(one => one.IsKey).ThenBy(one => one.Name, StringComparer.CurrentCultureIgnoreCase)];
    });

    /// <summary>Another copy with what opens this vault now, or with its own password. Null when neither opens it.</summary>
    private static Vault? CopyAt(Vault open, string path, Secret? password)
    {
        try { return open.OpenCopy(path); }
        catch (Problem problem) when (problem.Reason == Reason.KeyChangedElsewhere)
        {
            if (password is null) return null;
            try { return Vault.Open(path, password); }
            catch (Problem wrong) when (wrong.Reason == Reason.WrongPassword) { return null; }
        }
    }

    public Task<BackupTest?> TestBackup(string path, Secret? password = null) => Do<BackupTest?>(() =>
    {
        var open = Open();
        using var copy = CopyAt(open, path, password);
        if (copy is null) return null;
        var keys = KeyProof.Of(copy);
        ImmutableArray<string> With(Proof proof) => [.. keys.Where(key => key.Proof == proof).Select(key => key.Name)];
        return new BackupTest(With(Proof.Good), [.. With(Proof.NeedsPassphrase), .. With(Proof.NotUsable)], With(Proof.PublicOnly), [.. keys.Where(key => key.Why is not null).Select(key => (key.Name, Sentences.InBackup(key.Why!)))],
            copy.Entries.Count(entry => entry.Current.Server is not null),
            [.. new Comparison(open, copy).Lines.Where(line => line.Here is not null).Select(line => (line.Here!.Key?.Name ?? line.Here.Server?.Name ?? "", line.IsKey))]);
    });

    public Task Take(IReadOnlyList<string> differences) => Do(() =>
    {
        var open = Open();
        if (compared is not { } all || differences.Any(which => !all.Lines.ContainsKey(which))) throw new DeskProblem(T("This list is out of date. Open it again."));
        Comparison.Take(open, differences.Select(which => all.Lines[which]));
        Drop(ref compared);
    });

    public void DropCopies() => Drop(ref compared);

    private string About(EntryVersion state) => state.Key is { } key ? PublicKey.TryReadBase64(key.Public, out var known) ? Sentences.Of(known) : T("Key") : state.Server is { } server ? Who(server) : "";

    /// <summary>What a person would see of two states of an entry, only where they differ.</summary>
    private List<(string What, string Here, string There)> Differs(EntryVersion here, EntryVersion there)
    {
        var all = new List<(string, string, string)>();
        void Add(string what, string? own, string? other) { if (own != other) all.Add((what, own is { Length: > 0 } ? own : T("none"), other is { Length: > 0 } ? other : T("none"))); }
        var entries = Entries;
        if (here.Key is { } key && there.Key is { } otherKey)
        {
            Add(T("Name"), key.Name, otherKey.Name);
            Add(T("Asks each time"), YesNo(key.Ask == AskWhen.EveryTime), YesNo(otherKey.Ask == AskWhen.EveryTime));
            Add(T("Locked"), YesNo(key.IsLocked), YesNo(otherKey.IsLocked));
            Add(T("Passphrase"), key.Passphrase is null ? T("typed by you") : T("kept"), otherKey.Passphrase is null ? T("typed by you") : T("kept"));
            if (!key.Others.IsEmpty || !otherKey.Others.IsEmpty) Add(T("Original files"), Files(key), Files(otherKey));
        }
        if (here.Server is { } server && there.Server is { } otherServer)
        {
            Add(T("Name"), server.Name, otherServer.Name);
            Add(T("Address"), server.Address, otherServer.Address);
            Add(T("Port"), Number(server.Port), Number(otherServer.Port));
            Add(T("Login"), server.Login, otherServer.Login);
            if (server.Key != otherServer.Key) Add(T("Key"), NameOf(entries, server.Key), NameOf(entries, otherServer.Key) is { Length: > 0 } other ? other : T("another one"));
            static string Rule(ServerEntry one) => one.Ask is { } rule ? YesNo(rule == AskWhen.EveryTime) : T("As its key says");
            if (server.Through != otherServer.Through) Add(T("Through"), NameOf(entries, server.Through), NameOf(entries, otherServer.Through));
            Add(T("Server key"), First(server), First(otherServer));
            Add(T("Asks each time"), Rule(server), Rule(otherServer));
            Add(T("Hands keys on"), YesNo(server.MayForward), YesNo(otherServer.MayForward));
            Add(T("Name in commits"), server.Git?.Name, otherServer.Git?.Name);
            Add(T("Email in commits"), server.Git?.Address, otherServer.Git?.Address);
        }
        return all;
        static string Files(KeyEntry own) => string.Join(", ", own.Originals.Select(one => one.File.Name));
        static string YesNo(bool it) => it ? T("yes") : T("no");
        static string First(ServerEntry own) => own.HostKeys is [var host, ..] && PublicKey.TryReadBase64(host.Public, out var known) ? known.Fingerprint : "";
    }

    private static string Number(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The two states of an entry between which the person chooses next. With three there is another question after this one.</summary>
    private static (EntryVersion Mine, EntryVersion Other)? Twice(Entry entry)
    {
        if (entry.Choices is not { Length: > 1 } choices) return null;
        var mine = choices.FirstOrDefault(state => state.Pc == Environment.MachineName) ?? choices[0];
        return (mine, choices.First(state => state != mine));
    }

    private ImmutableArray<Conflict> MakeConflicts(Vault open) =>
        [.. from entry in open.Entries
            let both = Twice(entry)
            where both is not null
            select new Conflict(entry.Id, entry.Current.Key?.Name ?? entry.Current.Server!.Name, both.Value.Mine.At.LocalDateTime, both.Value.Other.Pc, both.Value.Other.At.LocalDateTime, [.. Differs(both.Value.Mine, both.Value.Other)])];

    private ImmutableArray<VaultCopy> beside = [];

    /// <returns>There is another one now, or one less.</returns>
    private bool LookBeside(Vault open)
    {
        ImmutableArray<VaultCopy> found = [.. open.CopiesBeside().Select(copy => new VaultCopy(copy.Path, copy.Save))];
        if (found.SequenceEqual(beside)) return false;
        beside = found;
        return true;
    }

    public Task PutTogether(VaultCopy copy) => Do(() =>
    {
        var open = Open();
        open.PutTogether(copy.Path);
        if (LookBeside(open)) Show();
    });

    public void Settle(Conflict conflict, bool takeOther) => DoNow(() =>
    {
        var open = Open();
        if (open.Find(conflict.Id) is not { } entry || Twice(entry) is not { } both) return;
        var seen = entry with { Versions = [both.Mine, both.Other] };
        var (chosen, other) = takeOther ? (both.Other, both.Mine) : (both.Mine, both.Other);
        open.Change(draft => { if (chosen.Key is { } key) draft.Change(seen, other.Key is { } its ? draft.Together(key, its) : key); else draft.Change(seen, chosen.Server!); });
    });

    // ---- What the page of the vault shows

    private VaultNow MakeVault(Vault? open)
    {
        string path = open?.Path ?? State.Vault;
        var code = open is null ? outside : open.Recovery;
        var place = Here.Backup;
        var seen = copies;
        // A folder in which none is left any more is no backup.
        var backup = place is null || (!seen.IsAway && seen.All.IsEmpty && open is not null) ? null : new BackupNow(place.Folder, place.At, place.ByItself, (seen.Unread ?? place.Problem) is { } fault ? Sentences.Of(fault).Message : "")
        {
            IsAway = seen.IsAway, IsOnDriveOfVault = open is not null && SshManager.Backups.IsOnDriveOf(open, place.Folder)
        };
        return new(SshManager.Backups.Read(path)?.Name ?? Path.GetFileNameWithoutExtension(path), path, open?.Data.PasswordSince.LocalDateTime ?? default, code is { } known ? (known.Number, known.At.LocalDateTime) : null,
            open is null ? [] : [.. open.Entries.Where(entry => entry.Current.Key?.Passphrase is not null).Select(entry => entry.Current.Key!.Name).Order(StringComparer.CurrentCultureIgnoreCase)], backup)
        {
            File = lies, Away = open is null && lies == VaultFile.Missing ? away : "", IsFromBefore = isFromBefore, WhyLocked = open is null ? lockedFor switch
            {
                null => "",
                Reason.OtherVault => T("Another vault lies in this place now, so we locked yours."),
                _ => T("Its password or its recovery code was changed on another PC, so we locked it here. Use the password of now.")
            } : "", IsBackup = open is not null && IsBackup(path), Others = State.Others,
            Conflicts = open is null ? [] : MakeConflicts(open), Copies = open is null ? [] : beside, OldBackups = open is null ? [] : seen.Old, OnlyInOldBackups = open is null ? [] : seen.OnlyInOld
        };
    }

    public ImmutableArray<UseNow> Uses => [.. uses.Lines.Select(line => new UseNow(line.At.LocalDateTime, line.Key.Length > 0 ? line.Key : T("Unknown"), line.IsGit ? T("Signed a commit") : line.Server.Length > 0 ? line.Server : T("A server that didn't say its name"),
        line.Program == Own ? T("You, with Connect") : AskerOf(line.Program, line.Place, line.Folder).Words, line.WasSigned ? "" : Sentences.Of(line.Reason), line.IsGit))];
}
