using System.Collections.Immutable;
using System.Security.Cryptography;

namespace SshManager;

/// <summary>Which file had the content: the vault, the save that was interrupted, or the copy from before the last save.</summary>
public enum OpenedFrom { Vault, Unfinished, Previous }

/// <summary>What lies on the drive, seen from an open vault. Gone and Broken have to be said: this program may hold the last whole copy, and the next save writes it.</summary>
public enum OnDrive { Same, Changed, Gone, Broken, CannotRead }

/// <summary>An open vault. Reading works from any thread and never waits. One change happens at a time, and it counts only once it is on the drive.</summary>
public sealed class Vault : IDisposable
{
    private readonly Lock gate = new();
    private readonly VaultDisk disk;
    private VaultKey key;
    private volatile VaultContent content;
    private byte[] known;
    private bool byCode;
    private volatile bool disposed;

    private Vault(VaultDisk disk, VaultKey key, VaultContent content, byte[]? file) => (this.disk, this.key, this.content, known) = (disk, key, content, Digest(file));

    public string Path => disk.Path;
    public string Name => System.IO.Path.GetFileNameWithoutExtension(disk.Path);
    public VaultData Data => Now.Data;
    public IEnumerable<Entry> Entries => Now.Data.Entries.Where(entry => !entry.IsRemoved);
    public Entry? Find(string id) => Entries.FirstOrDefault(entry => entry.Id == id);

    /// <summary>The random ID of the vault. It is readable and proves nothing.</summary>
    public string Id => Convert.ToHexStringLower(content.Id);

    /// <summary>The recovery code that opens this vault, or null.</summary>
    public (int Number, DateTimeOffset At)? Recovery => RecoveryOf(Now);

    private static (int Number, DateTimeOffset At)? RecoveryOf(VaultContent what) => what.Doors.FirstOrDefault(door => door.Kind == Door.Recovery) is { } door ? VaultFormat.ReadRecovery(door) : null;

    /// <summary>
    /// What can be read. A locked vault is no empty one, so it throws. Whoever took the one for the other would take every server out of ssh. A change that has begun takes the fields themselves, because it goes
    /// on to its end also when the vault is locked meanwhile.
    /// </summary>
    private VaultContent Now
    {
        get
        {
            var now = content;
            // Locking says so first and clears afterwards. So in this order nothing that was cleared gets out.
            ObjectDisposedException.ThrowIf(disposed, this);
            return now;
        }
    }

    /// <summary>It was opened with the recovery code, so a new password can be chosen without the old one.</summary>
    public bool WasOpenedByCode => byCode;

    /// <summary>Where the content came from. Anything but the vault itself has to be said, because the last save was interrupted or the vault is gone or broken.</summary>
    public OpenedFrom From { get; private init; }

    /// <summary>Something changed, here or on another PC. It comes on the thread that made the change.</summary>
    public event Action? Changed;

    internal Action<string>? Step { set => disk.Step = value; }

    // ---- Create and open

    public static Vault Create(string path, Secret password, PasswordCost? cost = null)
    {
        var disk = new VaultDisk(path);
        if (new[] { "", VaultDisk.New, VaultDisk.Previous }.Any(end => File.Exists(disk.Path + end))) throw new Problem(Reason.AlreadyThere, System.IO.Path.GetFileName(disk.Path));
        var key = VaultKey.Random();
        try
        {
            byte[] id = RandomNumberGenerator.GetBytes(VaultFormat.IdSize);
            using var uses = Secret.Random(VaultKey.Size);
            var (forUses, kept) = VaultFormat.Seal(key, uses.Bytes);
            var empty = new VaultContent(id, [VaultFormat.MakePasswordDoor(id, key, password, cost ?? PasswordCost.Measure())], new VaultData { PasswordSince = DateTimeOffset.UtcNow, UsesKey = forUses }.Saved(DateTimeOffset.UtcNow), ImmutableDictionary<string, byte[]>.Empty.Add(forUses, kept));
            byte[] file = disk.Save(there => there is null ? VaultFormat.Write(key, empty) : throw new Problem(Reason.AlreadyThere, System.IO.Path.GetFileName(disk.Path)), bytes => VaultFormat.Read(bytes, key));
            return new(disk, key, empty, file);
        }
        catch { key.Dispose(); throw; }
    }

    public static Vault Open(string path, Secret password) => Open(path, new Dictionary<string, VaultKey?>(), (head, tried) =>
    {
        // The vault and its older copy usually have the same door, and each try takes a second.
        if (head.Password is not { } door) throw new Problem(Reason.Damaged);
        string which = Convert.ToHexString(SHA256.HashData([.. head.Id, .. door.Content]));
        if (!tried.TryGetValue(which, out var key))
        {
            try { key = VaultFormat.OpenPasswordDoor(head.Id, door, password); }
            catch (Problem problem) when (problem.Reason == Reason.WrongPassword) { }
            tried[which] = key;
        }
        return key ?? throw new Problem(Reason.WrongPassword);
    }, false);

    public static Vault OpenWithRecoveryCode(string path, ReadOnlySpan<char> code)
    {
        using var read = RecoveryCode.Read(code);
        return Open(path, [], (head, _) => VaultFormat.OpenRecoveryDoor(head.Id, head.Recovery ?? throw new Problem(Reason.NoRecoveryCode), read), true);
    }

    /// <summary>The ID of the vault in a file, without its password. It says which vault it claims to be, and proves nothing.</summary>
    public static string ReadId(string path) => Convert.ToHexStringLower(VaultFormat.ReadHead(VaultDisk.Read(path) ?? throw new Problem(Reason.Missing, System.IO.Path.GetFileName(path))).Id);

    /// <summary>What can be read without the password: whether there is a recovery code, and which one.</summary>
    public static (int Number, DateTimeOffset At)? ReadRecovery(string path) =>
        VaultFormat.ReadHead(VaultDisk.Read(path) ?? throw new Problem(Reason.Missing, System.IO.Path.GetFileName(path))).Recovery is { } door ? VaultFormat.ReadRecovery(door) : null;

    internal static Vault Open(string path, VaultKey key) => Open(path, [], (_, _) => { return key.Copy(); }, false);

    private static Vault Open(string path, Dictionary<string, VaultKey?> tried, Func<VaultHead, Dictionary<string, VaultKey?>, VaultKey> unlock, bool byCode)
    {
        var disk = new VaultDisk(path);
        var good = new List<(string End, VaultKey Key, VaultContent Content, byte[] File)>();
        var keys = new HashSet<VaultKey>();
        VaultKey? taken = null;
        Problem? first = null;
        try
        {
            foreach (string end in new[] { "", VaultDisk.New, VaultDisk.Previous })
            {
                // The copy of the last save can open with a password that was given up. It only helps when the vault itself is gone or broken.
                if (end == VaultDisk.Previous && (good.Count > 0 || !IsLost(first))) break;
                try
                {
                    byte[] file = VaultDisk.Read(disk.Path + end) ?? throw new Problem(Reason.Missing, System.IO.Path.GetFileName(disk.Path));
                    var key = unlock(VaultFormat.ReadHead(file), tried);
                    keys.Add(key);
                    good.Add((end, key, VaultFormat.Read(file, key), file));
                }
                catch (Problem problem) { if (end.Length == 0) first = problem; }
            }
            if (good.Count == 0) throw first!;
            // A change counts once it is in place. So the vault itself decides what opens it, and a file beside it only helps when the vault is gone or broken. Whoever types the password or the code of a change
            // that was cut off has to know that the one from before still counts.
            var main = good[0];
            if (main.End.Length > 0 && !IsLost(first)) throw first is { Reason: Reason.WrongPassword or Reason.WrongRecoveryCode or Reason.NoRecoveryCode } ? new Problem(Reason.NotInPlaceYet, System.IO.Path.GetFileName(disk.Path)) : first!;
            var content = main.Content;
            // The next save writes over the other file, so what is only there comes along. A new recovery code gives a vault a new key under the same password. If that was interrupted, both files open and have
            // different keys: the content is encrypted again, and the doors of the other key stay behind.
            foreach (var other in good.Skip(1).Where(other => other.Content.Id.AsSpan().SequenceEqual(main.Content.Id)))
                content = Join(content, Same(other.Key, main.Key) ? other.Content : Rekeyed(other.Content, other.Key, main.Key, content.Blobs) with { Doors = content.Doors });
            taken = main.Key;
            return new(disk, main.Key, content, main.End.Length == 0 ? main.File : null)
            {
                byCode = byCode, From = main.End switch { VaultDisk.New => OpenedFrom.Unfinished, VaultDisk.Previous => OpenedFrom.Previous, _ => good.Count == 1 ? OpenedFrom.Vault : OpenedFrom.Unfinished }
            };
        }
        finally { foreach (var key in keys.Where(key => key != taken)) key.Dispose(); }
    }

    /// <summary>The file of the vault itself is gone or broken. Any other reason means that it lies there and opens with something else.</summary>
    private static bool IsLost(Problem? why) => why is null or { Reason: Reason.Missing or Reason.Damaged or Reason.NotAVault };

    // ---- Read

    /// <summary>A file or a passphrase, decrypted. Dispose it at once after use.</summary>
    public Secret Read(string blob)
    {
        var now = Now;
        return VaultFormat.Open(key, blob, now.Blobs.TryGetValue(blob, out byte[]? bytes) ? bytes : throw new Problem(Reason.Missing));
    }

    /// <summary>
    /// Look at the vault on the drive and take over what another PC saved. Nothing is written, and only a copy that <see cref="ForgetOld"/> could not take away yet goes. It throws when another vault lies there or the
    /// password was changed elsewhere.
    /// </summary>
    public OnDrive Refresh()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (disk.StillHasOld) disk.Forget();
            byte[]? file;
            try { file = VaultDisk.Read(Path); }
            catch (Problem problem) when (problem.Reason == Reason.CannotRead) { return OnDrive.CannotRead; }
            if (file is null) return OnDrive.Gone;
            if (Digest(file).AsSpan().SequenceEqual(known)) return OnDrive.Same;
            if (ReadOwn(file) is not { } there) return OnDrive.Broken;
            content = Join(content, there);
            known = Digest(file);
        }
        Changed?.Invoke();
        return OnDrive.Changed;
    }

    /// <summary>
    /// After a new password or a new code the copy from before the last save has to go, because it still opens with what is over. If the program ended in that moment, it is still there. Call it after opening.
    /// </summary>
    public void ForgetOld()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            try
            {
                if (VaultDisk.Read(Path + VaultDisk.Previous) is { } old && VaultFormat.ReadHead(old).Id.AsSpan().SequenceEqual(content.Id) && HasOtherKey(old)) disk.Forget();
            }
            // Broken or held: it opens nothing now, or the next opening looks again.
            catch (Problem) { }
        }
    }

    /// <summary>
    /// Other files in the folder of this vault that hold it too and have a save that this one never saw. A cloud program makes such a file when two PCs save at the same time. An older copy
    /// has nothing new, and one that opens with another password can't be judged. The second value names what the copy has, so it changes with each save there.
    /// </summary>
    public IReadOnlyList<(string Path, string Save)> CopiesBeside()
    {
        var found = new List<(string, string)>();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            string[] files;
            try { files = Directory.GetFiles(System.IO.Path.GetDirectoryName(Path)!, "*.sshvault"); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return found; }
            foreach (string path in files.Order(StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(path, Path, StringComparison.OrdinalIgnoreCase) || Backups.Read(path) is not null) continue;
                try
                {
                    if (VaultDisk.Read(path) is { } file && VaultFormat.ReadHead(file).Id.AsSpan().SequenceEqual(content.Id) && VaultFormat.Read(file, key).Data.LastSave is var last && !content.Data.Knows(last)) found.Add((path, last.Id));
                }
                catch (Problem) { }
            }
        }
        return found;
    }

    /// <summary>Take over what another copy of this vault has, as if another PC had saved it here. The copy stays as it is.</summary>
    public void PutTogether(string copy)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            byte[] file = VaultDisk.Read(copy) ?? throw new Problem(Reason.Missing, System.IO.Path.GetFileName(copy));
            if (!VaultFormat.ReadHead(file).Id.AsSpan().SequenceEqual(content.Id)) throw new Problem(Reason.OtherVault, System.IO.Path.GetFileName(copy));
            var other = VaultFormat.Read(file, key);
            Save(content, key, now => Join(now, other));
        }
        Changed?.Invoke();
    }

    // ---- Change

    /// <summary>Change entries and save. What another PC saved meanwhile becomes part of it. When this throws, nothing has changed.</summary>
    public void Change(Action<Draft> change)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var next = content;
            bool made = false;
            Save(next, key, now =>
            {
                if (made) return now;
                made = true;
                var draft = new Draft(now, key);
                change(draft);
                return draft.Done();
            });
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Change or remove entries so that it can be taken back. The answer brings their state from before back, with their files. They stay encrypted until then, and after a new
    /// password or a new recovery code nothing can open them any more.
    /// </summary>
    public Action ChangeWithReturn(IReadOnlyCollection<Entry> entries, Action<Draft> change)
    {
        ArgumentNullException.ThrowIfNull(entries);
        VaultKey with;
        KeyValuePair<string, byte[]>[] kept;
        var blobs = entries.SelectMany(entry => entry.Current.Blobs).ToHashSet();
        lock (gate) (with, kept) = (key, [.. content.Blobs.Where(blob => blobs.Contains(blob.Key))]);
        Change(change);
        return () => Change(draft =>
        {
            if (key != with) throw new Problem(Reason.KeyChangedElsewhere);
            foreach (var (id, blob) in kept) draft.Store(id, blob);
            foreach (var entry in entries) draft.BringBack(entry.Id, entry.Current);
        });
    }

    /// <summary>Open a backup or another copy with what opens this vault now. It throws <see cref="Reason.KeyChangedElsewhere"/> when something else opens it.</summary>
    public Vault OpenCopy(string path)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return Open(path, key);
        }
    }

    /// <summary>
    /// A new password. The vault gets a new key with it, so the old password and the recovery code open only older copies.
    /// </summary>
    /// <param name="current">The password of now. Null is right only after the vault was opened with the recovery code.</param>
    /// <param name="withCode">Prepare the next recovery code too. It counts after <see cref="Keep"/>. Until then the vault has none and says so.</param>
    public NewRecoveryCode? ChangePassword(Secret? current, Secret next, bool withCode, PasswordCost? cost = null)
    {
        NewRecoveryCode? code;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (current is not null) Prove(current);
            else if (!byCode) throw new Problem(Reason.WrongPassword);
            NewKey(next, cost ?? PasswordCost.Measure(), DateTimeOffset.UtcNow);
            code = withCode ? Prepare(null) : null;
        }
        Changed?.Invoke();
        return code;
    }

    /// <summary>Make the next recovery code. Nothing in the vault changes before the person has it on paper and <see cref="Keep"/> is called.</summary>
    public NewRecoveryCode PrepareRecoveryCode(Secret password)
    {
        lock (gate)
        {
            var cost = Prove(password);
            if (RecoveryOf(content) is null) return Prepare(null);
            var fresh = VaultKey.Random();
            try { return Prepare((fresh, VaultFormat.MakePasswordDoor(content.Id, fresh, password, cost))); }
            catch { fresh.Dispose(); throw; }
        }
    }

    /// <summary>The person has the code on paper. From now on it opens the vault, and the one before opens only older copies.</summary>
    public void Keep(NewRecoveryCode code)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ObjectDisposedException.ThrowIf(code.IsOver, code);
            // Another password or code came after this one was shown. Keeping it would bring back what the person has just ended.
            if (code.Of != key) throw new Problem(Reason.CodeOutdated);
            VaultContent With(VaultContent now, params ReadOnlySpan<Door> doors) => now with { Doors = [.. doors], Data = now.Data with { Codes = code.Number } };
            if (code.Next is { } next)
            {
                // The paper goes with a lock, and its key with it. The vault has one of its own, so that this change comes to its end.
                NewKey(() => next.Key.Copy(), (now, _) => With(now, next.Password, code.Door));
            }
            else Save(content, key, now => now.Doors.Any(door => door.Kind == Door.Recovery) ? throw new Problem(Reason.CodeOutdated) : With(now, [.. now.Doors, code.Door]));
        }
        Changed?.Invoke();
    }

    /// <summary>End the recovery code. The vault gets a new key, because somebody may have the paper and an older copy.</summary>
    public void EndRecoveryCode(Secret password)
    {
        lock (gate) NewKey(password, Prove(password));
        Changed?.Invoke();
    }

    /// <summary>The vault got a new key on another PC. Its password opens it, and what is only here comes along.</summary>
    public void Rejoin(Secret password)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            using var there = Open(Path, password);
            if (!there.content.Id.AsSpan().SequenceEqual(content.Id)) throw new Problem(Reason.OtherVault);
            var mine = Rekeyed(content, key, there.key, there.content.Blobs);
            var (old, before, seen) = (key, content, known);
            (key, content, known) = (there.key.Copy(), Join(there.content, mine with { Doors = there.content.Doors }), there.known);
            try { Save(content, key, now => now); }
            catch { key.Dispose(); (key, content, known) = (old, before, seen); throw; }
            old.Dispose();
        }
        Changed?.Invoke();
    }

    /// <summary>The bytes of the saved vault for a backup, proven to open.</summary>
    internal byte[] Whole()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (VaultDisk.Read(Path) is { } file)
                try { VaultFormat.Read(file, key); return file; }
                catch (Problem problem) when (problem.Reason is Reason.Damaged or Reason.NotAVault) { }
            return VaultFormat.Write(key, content);
        }
    }

    internal bool Opens(byte[] file)
    {
        try { VaultFormat.Read(file, key); return true; }
        catch (Problem) { return false; }
    }

    /// <summary>Another password or recovery code belongs to it than to this vault now. A broken file of now is something else.</summary>
    internal bool HasOtherKey(byte[] file)
    {
        try { VaultFormat.Read(file, key); return false; }
        catch (Problem problem) { return problem.Reason == Reason.KeyChangedElsewhere; }
    }

    /// <summary>This copy opens with the password of now and has the last change.</summary>
    internal bool IsUpToDate(byte[] file)
    {
        try { return VaultFormat.Read(file, key).Data.Knows(content.Data.LastSave); }
        catch (Problem) { return false; }
    }

    /// <summary>
    /// The same vault at another place, already open. That is how a backup from a stick becomes the vault of a PC. The file that it came from stays, and a file that lies there already is never replaced.
    /// </summary>
    public Vault CopyTo(string path)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var place = new VaultDisk(path);
            if (new[] { "", VaultDisk.New, VaultDisk.Previous }.Any(end => File.Exists(place.Path + end))) throw new Problem(Reason.AlreadyThere, System.IO.Path.GetFileName(place.Path));
            byte[] whole = VaultFormat.Write(key, content);
            place.Save(there => there is null ? whole : throw new Problem(Reason.AlreadyThere, System.IO.Path.GetFileName(place.Path)), bytes => VaultFormat.Read(bytes, key));
            return Open(place.Path, key);
        }
    }

    /// <summary>This copy of the vault opens with the password of now and gives the same bytes back for this file.</summary>
    internal bool Holds(byte[] copy, StoredFile file)
    {
        try
        {
            using var own = Read(file.Blob);
            using var there = VaultFormat.Open(key, file.Blob, VaultFormat.Read(copy, key).Blobs.GetValueOrDefault(file.Blob) ?? throw new Problem(Reason.Missing));
            return own.Bytes.SequenceEqual(there.Bytes);
        }
        catch (Problem) { return false; }
    }

    internal (VaultKey Key, VaultContent Content) Inside => (key, content);

    /// <summary>For <see cref="UseLog"/>. Dispose it after use.</summary>
    internal VaultKey OpenUsesKey()
    {
        using var kept = Read(Data.UsesKey ?? throw new Problem(Reason.Missing));
        return new(kept.Bytes);
    }

    /// <summary>
    /// Lock. From here on nothing can be read any more. The key is cleared at once, or right after a save or a look at the drive that is under way. A drive that doesn't answer holds nobody who locks.
    /// </summary>
    public void Dispose()
    {
        disposed = true;
        if (!gate.TryEnter())
        {
            _ = Task.Run(() => { lock (gate) Clear(); });
            return;
        }
        try { Clear(); }
        finally { gate.Exit(); }
    }

    private void Clear()
    {
        key.Dispose();
        content = content with { Data = new(), Blobs = ImmutableDictionary<string, byte[]>.Empty };
    }

    // ---- Inside

    // Called with the gate held. The fields change only when the new vault is on the drive.
    private void Save(VaultContent mine, VaultKey with, Func<VaultContent, VaultContent> change, bool forget = false)
    {
        var next = mine;
        byte[] file = disk.Save(there =>
        {
            // A broken file has nothing to take over. It is replaced by the good content of this program and stays as ".previous".
            if (there is not null && !Digest(there).AsSpan().SequenceEqual(known) && ReadOwn(there) is { } other) next = forget
                // The new key is not on the drive yet, so what came in between still has the old one.
                ? Join(next, Rekeyed(other, key, with, next.Blobs) with { Doors = next.Doors })
                : Join(next, other);
            next = change(next);
            next = next with { Data = next.Data.Saved(DateTimeOffset.UtcNow) };
            next = next with { Blobs = next.Blobs.RemoveRange(next.Blobs.Keys.Except(next.Data.Blobs)) };
            return VaultFormat.Write(with, next);
        }, bytes => VaultFormat.Read(bytes, with), forget);
        (content, known) = (next, Digest(file));
    }

    /// <summary>What another program saved in this vault, or null when the file is broken. Another vault or another password is for the person to decide.</summary>
    private VaultContent? ReadOwn(byte[] file)
    {
        try
        {
            if (!VaultFormat.ReadHead(file).Id.AsSpan().SequenceEqual(content.Id)) throw new Problem(Reason.OtherVault, System.IO.Path.GetFileName(Path));
            return VaultFormat.Read(file, key);
        }
        catch (Problem problem) when (problem.Reason is Reason.Damaged or Reason.NotAVault) { return null; }
    }

    // Only the password opens the vault afterwards.
    /// <param name="since">The password is a new one from this moment on. Null when it stays the same.</param>
    private void NewKey(Secret password, PasswordCost cost, DateTimeOffset? since = null) =>
        NewKey(VaultKey.Random, (now, fresh) => now with { Doors = [VaultFormat.MakePasswordDoor(content.Id, fresh, password, cost)], Data = now.Data with { PasswordSince = since ?? now.Data.PasswordSince } });

    private void NewKey(Func<VaultKey> make, Func<VaultContent, VaultKey, VaultContent> doors)
    {
        var fresh = make();
        try { Save(doors(Rekeyed(content, key, fresh, ImmutableDictionary<string, byte[]>.Empty), fresh), fresh, now => now, forget: true); }
        catch { fresh.Dispose(); throw; }
        key.Dispose();
        (key, byCode) = (fresh, false);
    }

    private NewRecoveryCode Prepare((VaultKey Key, Door Password)? next)
    {
        char[] letters = RecoveryCode.Make();
        try
        {
            using var read = RecoveryCode.Read(letters);
            // The number goes on also after a time without a code, so no two papers have the same one.
            var (number, at) = (Math.Max(RecoveryOf(content)?.Number ?? 0, content.Data.Codes) + 1, DateTimeOffset.UtcNow);
            var door = VaultFormat.MakeRecoveryDoor(content.Id, next?.Key ?? key, read, number, at);
            // Nobody copies a code by hand that was not seen to work.
            VaultFormat.OpenRecoveryDoor(content.Id, door, read).Dispose();
            return new(letters, number, at, key, door, next);
        }
        catch { Array.Clear(letters); throw; }
    }

    /// <summary>
    /// The person at the keyboard knows the password, or this fails. Ask it before anything secret leaves the vault.
    /// An open vault only lets keys work, so somebody who finds the PC unlocked can use them for a moment and take none away.
    /// </summary>
    public void Confirm(Secret password)
    {
        lock (gate) Prove(password);
    }

    private PasswordCost Prove(Secret password)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var door = content.Doors.First(door => door.Kind == Door.Password);
        VaultFormat.OpenPasswordDoor(content.Id, door, password).Dispose();
        return new(BitConverter.ToInt32(door.Content, 0), BitConverter.ToInt32(door.Content, 4), BitConverter.ToInt32(door.Content, 8));
    }

    // One blob after the other, so only one secret is open at a time.
    private static VaultContent Rekeyed(VaultContent old, VaultKey from, VaultKey to, ImmutableDictionary<string, byte[]> there)
    {
        var blobs = there.ToBuilder();
        foreach (var (id, bytes) in old.Blobs)
        {
            if (blobs.ContainsKey(id)) continue;
            using var open = VaultFormat.Open(from, id, bytes);
            blobs[id] = VaultFormat.Seal(to, id, open.Bytes);
        }
        return old with { Blobs = blobs.ToImmutable() };
    }

    private static VaultContent Join(VaultContent one, VaultContent two)
    {
        var data = VaultData.Join(one.Data, two.Data);
        var later = data.LastSave == one.Data.LastSave ? one : two;
        var other = later == one ? two : one;
        // The same key, so every recovery code of both is good. The one with the higher number stays.
        var recovery = new[] { one, two }.SelectMany(side => side.Doors).Where(door => door.Kind == Door.Recovery).OrderByDescending(door => VaultFormat.ReadRecovery(door).Number).ThenBy(door => Convert.ToHexString(door.Content), StringComparer.Ordinal).Take(1);
        return new(one.Id, [.. later.Doors.Where(door => door.Kind != Door.Recovery), .. recovery], data, later.Blobs.AddRange(other.Blobs.Where(blob => !later.Blobs.ContainsKey(blob.Key))));
    }

    private static bool Same(VaultKey one, VaultKey two)
    {
        using var first = one.Open();
        using var second = two.Open();
        return CryptographicOperations.FixedTimeEquals(first.Bytes, second.Bytes);
    }

    private static byte[] Digest(byte[]? file) => file is null ? [] : SHA256.HashData(file);
}

/// <summary>Changes that are saved together.</summary>
public sealed class Draft
{
    private readonly VaultKey key;
    private readonly DateTimeOffset at = DateTimeOffset.UtcNow;
    private VaultContent content;

    internal Draft(VaultContent content, VaultKey key) => (this.content, this.key) = (content, key);
    internal VaultContent Done() => content;

    /// <summary>The entries as they are now, also with what another PC just saved.</summary>
    public IEnumerable<Entry> Entries => content.Data.Entries.Where(entry => !entry.IsRemoved);

    /// <summary>Encrypt a file or a passphrase. Name the ID in an entry, or it is not kept.</summary>
    public string Store(ReadOnlySpan<byte> secret)
    {
        var (id, blob) = VaultFormat.Seal(key, secret);
        content = content with { Blobs = content.Blobs.Add(id, blob) };
        return id;
    }

    /// <summary>Two files of this vault with the same content. Each has an ID of its own, so only the content says it.</summary>
    internal bool IsSame(StoredFile one, ReadOnlySpan<byte> bytes)
    {
        if (one.Size != bytes.Length || !content.Blobs.TryGetValue(one.Blob, out byte[]? blob)) return false;
        using var open = VaultFormat.Open(key, one.Blob, blob);
        return open.Bytes.SequenceEqual(bytes);
    }

    /// <summary>The key with the private files that another state of it has too. Two PCs can each have taken in one, and none gets lost when the person chooses a state.</summary>
    public KeyEntry Together(KeyEntry chosen, KeyEntry other)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(other);
        if (!chosen.IsWhole || chosen.Public != other.Public) return chosen;
        foreach (var one in other.Originals)
        {
            using var bytes = VaultFormat.Open(key, one.File.Blob, content.Blobs[one.File.Blob]);
            if (!chosen.Originals.Any(own => IsSame(own.File, bytes.Bytes))) chosen = chosen with { Others = chosen.Others.Add(one) };
        }
        return chosen;
    }

    public string Add(KeyEntry entry) => Put(EntryVersion.NewId(), [], entry, null);
    public string Add(ServerEntry entry) => Put(EntryVersion.NewId(), [], null, entry);

    /// <summary>Replace the state that the person saw. If another PC changed the entry since then, both states stay and the person chooses.</summary>
    public void Change(Entry seen, KeyEntry entry) => Put(seen.Id, seen.Versions, entry, null);
    public void Change(Entry seen, ServerEntry entry) => Put(seen.Id, seen.Versions, null, entry);
    public void Remove(Entry seen) => Put(seen.Id, seen.Versions, null, null);

    /// <summary>Bring an entry back that was removed or changed. It counts as newer than everything that is known here.</summary>
    internal void BringBack(string id, EntryVersion state) =>
        Put(id, [state, .. content.Data.Entries.Where(entry => entry.Id == id).SelectMany(entry => entry.Versions)], state.Key, state.Server);

    internal void Store(string id, byte[] blob) => content = content with { Blobs = content.Blobs.SetItem(id, blob) };

    private string Put(string id, IEnumerable<EntryVersion> seen, KeyEntry? key, ServerEntry? server)
    {
        var made = new Entry { Id = id, Versions = [EntryVersion.After(seen, key, server, at)] };
        var data = content.Data;
        int place = data.Entries.ToList().FindIndex(entry => entry.Id == id);
        content = content with { Data = data with { Entries = place < 0 ? data.Entries.Add(made) : data.Entries.SetItem(place, Entry.Join(data.Entries[place], made)) } };
        return id;
    }
}
