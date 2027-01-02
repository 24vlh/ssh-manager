using System.Collections.Immutable;
using System.Text;

namespace SshManager.Window;

/// <summary>Key files outside the vault, on this PC and in a login of a Linux.</summary>
public sealed partial class RealDesk
{
    // ---- Looking

    public Task<ImmutableArray<LinuxLogin>> Logins(string linux) => DoInLinux<ImmutableArray<LinuxLogin>>(async () => [.. LinuxKeys.ReadLogins(await RunIn(linux, LinuxKeys.Logins).ConfigureAwait(false))]);

    public async Task<FilesNow> LookAt(FilePlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        var there = place.IsLinux ? await DoInLinux(() => LookIn(place.Name)).ConfigureAwait(false) : await Do(() => LookHere(place)).ConfigureAwait(false);
        return Shown(place, place.IsLinux ? "~/.ssh" : FolderOf(place), there);
    }

    public async Task<FilesNow> LookAt(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (string file in files) RefuseLinux(file);
        var place = new FilePlace(Folder: files.Count == 1 && Directory.Exists(files[0]) ? files[0] : Path.GetDirectoryName(files.FirstOrDefault()) ?? "");
        return await Do(() =>
        {
            var found = KeyFolder.Look(files);
            var shown = Shown(place, place.Folder, found);
            // Whoever picks a public half wants to see what it is.
            FileNow[] halves = [.. files.Where(file => file.EndsWith(".pub", StringComparison.OrdinalIgnoreCase) && found.Keys.All(key => !IsSame(key.Path + ".pub", file))).Select(file => Half(place, file)).OfType<FileNow>()];
            var named = found.Keys.Select(key => key.Path).Concat(found.LeftOut.Select(left => left.Path)).Concat(halves.Select(half => half.Path)).ToArray();
            var others = files.Where(file => !Directory.Exists(file) && !named.Any(path => IsSame(path, file) || IsSame(path + ".pub", file))).Select(file => (Path.GetFileName(file), T("Not a key")));
            return shown with { Files = [.. shown.Files, .. halves], LeftOut = [.. shown.LeftOut, .. others] };
        }).ConfigureAwait(false);
    }

    private KeysThere LookHere(FilePlace place)
    {
        string folder = FolderOf(place);
        return Directory.Exists(folder) ? KeyFolder.Look(folder) : place.IsAccount ? new([], []) : throw new Problem(Reason.Missing, folder);
    }

    private async Task<KeysThere> LookIn(string linux)
    {
        var there = LinuxKeys.Read(await RunIn(linux, LinuxKeys.Look()).ConfigureAwait(false));
        // ssh there may use a file that is new, or miss one that is gone.
        if (State.Linux.Contains(linux) && NoteFiles(linux, there, Entries)) ApplyLater();
        return there;
    }

    /// <summary>Remember which keys of the vault a login has itself.</summary>
    /// <param name="adds">These are not all that lie there.</param>
    /// <returns>It is something else than before.</returns>
    private bool NoteFiles(string linux, KeysThere there, IReadOnlyList<Entry> entries, bool adds = false)
    {
        var files = ImmutableDictionary.CreateBuilder<string, string>();
        foreach (var file in there.Keys.OrderBy(file => file.Name, StringComparer.Ordinal))
            // Only what ssh takes as it is. A public half that nobody has proven may belong to another key.
            if (file is { Format: not KeyFormat.Putty, IsOpenToOthers: false, HasBadLines: false, Owner.Length: 0, Public: { } shown, Half: not PublicHalf.NotProven } && entries.Whole(shown) is { } entry)
                files.TryAdd(entry.Id, file.Name);
        var before = State.LinuxFiles.GetValueOrDefault(linux) ?? ImmutableDictionary<string, string>.Empty;
        if (adds) foreach (var file in before) files.TryAdd(file.Key, file.Value);
        if (before.Count == files.Count && files.All(file => before.GetValueOrDefault(file.Key) == file.Value)) return false;
        Note(state => state with { LinuxFiles = files.Count == 0 ? state.LinuxFiles.Remove(linux) : state.LinuxFiles.SetItem(linux, files.ToImmutable()) });
        Show();
        return true;
    }

    private string FolderOf(FilePlace place)
    {
        RefuseLinux(place.Folder);
        return place.IsAccount ? pc.SshFolder : place.Folder;
    }

    /// <summary>Windows shows the files of a Linux as a folder. The rights look different from there, and a file that is written there belongs to the usual login.</summary>
    private static void RefuseLinux(string path)
    {
        if (path.StartsWith(@"\\wsl.localhost\", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\wsl$\", StringComparison.OrdinalIgnoreCase)) throw new DeskProblem(T("This lies in a Linux. Choose that Linux in the list of places instead."));
    }

    private FilesNow Shown(FilePlace place, string folder, KeysThere there)
    {
        var (_, open, known) = Held();
        // While the vault is locked the window says nothing about what is in it.
        var entries = open is null ? null : known;
        return new(place, folder, [.. there.Keys.Select(file => Shown(place, file, null, entries)).OrderBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase)],
            [.. there.LeftOut.Select(left => (NameIn(left.Path), Sentences.Of(new Problem(left.Reason, NameIn(left.Path))).Message))]);
    }

    private static string NameIn(string path) => path[(path.LastIndexOfAny(path.StartsWith('/') ? ['/'] : ['/', '\\']) + 1)..];

    private static FileNow Shown(FilePlace place, KeyThere file, PublicKey? proven, IReadOnlyList<Entry>? entries)
    {
        if (proven is not null) file = file with { Public = proven, Half = file.Half == PublicHalf.NotProven ? proven.Equals(file.Public) ? PublicHalf.Fits : PublicHalf.OfAnotherKey : file.Half };
        var trouble = new List<FileTrouble>();
        void If(bool isSo, FileTrouble what) { if (isSo) trouble.Add(what); }
        If(file.IsALink, FileTrouble.IsLink);
        If(file.Owner.Length > 0, FileTrouble.OtherOwner);
        If(file.IsOpenToOthers, FileTrouble.OpenToOthers);
        If(file.HasBadLines, FileTrouble.BadLines);
        If(file.Half == PublicHalf.OfAnotherKey, FileTrouble.OtherHalf);
        If(file.Half == PublicHalf.Missing, FileTrouble.NoHalf);
        return new(place, file.Path, file.Name, file.Public is { } shown ? Sentences.Of(shown) : T("Kind not known yet"), InVault(file.Public, entries))
        {
            Fingerprint = file.Public?.Fingerprint ?? "", Comment = file.Comment, Format = file.Format, Size = file.Size, HasPassphrase = file.IsEncrypted, Trouble = [.. trouble], CanBeRepaired = file.CanBeRepaired, There = file, Proven = proven,
            Ready = file is { IsEncrypted: true, Open: { } open } ? new(open.IsOpen, open.Until?.LocalDateTime, open.AtStart, open.UpTo, open.IsOther) : null
        };
    }

    /// <summary>The name of the key that the vault has whole. A public half alone doesn't count, or somebody would delete the last private file.</summary>
    private static string? InVault(PublicKey? shown, IReadOnlyList<Entry>? entries, bool orHalf = false) =>
        entries is null || shown is null ? null : (entries.Whole(shown) ?? (orHalf ? entries.Half(shown) : null)) is { } same ? NameOf(entries, same.Id) : "";

    private FileNow? Half(FilePlace place, string path)
    {
        if (new FileInfo(path) is not { Exists: true, Length: > 0 and <= KeyFile.Most } file) return null;
        if (!PublicKey.TryReadLine(File.ReadAllText(path).TrimStart('\uFEFF').Split('\n')[0].Trim(), out var shown, out string comment)) return null;
        var (_, open, known) = Held();
        return new(place, path, Path.GetFileName(path), Sentences.Of(shown), InVault(shown, open is null ? null : known, orHalf: true)) { Fingerprint = shown.Fingerprint, Comment = comment, Size = file.Length, IsPublicOnly = true, Proven = shown };
    }

    private static KeyThere There(FileNow file) => file.There ?? throw new DeskProblem(T("This is only the public half of a key. It opens nothing."));

    public string PublicLine(FileNow file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return (file.Proven ?? file.There?.Public)?.Line(file.Comment) ?? throw new DeskProblem(T("{0} shows its public half only after its passphrase was typed.", file.Name));
    }

    // ---- With the private half

    /// <summary>The content of the file, if it is still the one that the person saw.</summary>
    private Task<Secret> Content(FileNow file)
    {
        var there = There(file);
        return file.Place.IsLinux ? DoInLinux(async () =>
        {
            using var script = new Secret(Encoding.UTF8.GetBytes(LinuxKeys.Fetch(there)));
            using var said = await RunIn(file.Place.Name, script).ConfigureAwait(false);
            return LinuxKeys.Fetched(said, there);
        }) : Do(() => KeyFolder.Read(there));
    }

    public async Task<FileNow?> Try(FileNow file, Secret? passphrase)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var bytes = await Content(file).ConfigureAwait(false);
        return await Do(() =>
        {
            var read = KeyFile.Read(bytes.Bytes) ?? throw new Problem(Reason.NotAKey, file.Name);
            if (!read.IsUsable) throw new Problem(Reason.KeyNotSupported, file.Name);
            try
            {
                using var key = read.Open(read.IsEncrypted ? passphrase : null);
                var (_, open, known) = Held();
                return Shown(file.Place, There(file), key.Public, open is null ? null : known);
            }
            catch (Problem problem) when (problem.Reason is Reason.WrongPassphrase or Reason.KeyNeedsPassphrase) { return null; }
        }).ConfigureAwait(false);
    }

    public async Task<KeyNow?> TakeIn(FileNow file, Secret? passphrase)
    {
        ArgumentNullException.ThrowIfNull(file);
        Open();
        var bytes = await Content(file).ConfigureAwait(false);
        return await Do(() =>
        {
            Vault open;
            FoundKey key;
            try
            {
                open = Open();
                key = KeyImport.From(There(file), bytes, open);
            }
            catch
            {
                bytes.Dispose();
                throw;
            }
            using (key)
            {
                if (passphrase is not null && !key.Unlock(passphrase)) return null;
                if ((key.Entry ?? open.Entries.Whole(key.Public)?.Id) is { } own) throw new DeskProblem(T("Your vault has this key already, as {0}.", NameOf(Entries, own)));
                string name = FreeName(NameFor(key.Path, key.Comment), open.Entries.Select(entry => entry.Current.Key?.Name).OfType<string>(), " "), made = "";
                open.Change(draft => made = key.AddTo(draft, name, draft.Entries.Half(key.Public)));
                Afterwards(() => LookAtFiles(open));
                if (file.Place.IsLinux && State.Linux.Contains(file.Place.Name)) NoteFiles(file.Place.Name, new([There(file) with { Public = key.Public, Half = PublicHalf.Fits }], []), Entries, adds: true);
                Follow();
                return Now.Keys.FirstOrDefault(one => one.Id == made) ?? throw new DeskProblem(T("The vault was locked in the meantime. The key {0} is in it already.", name));
            }
        }).ConfigureAwait(false);
    }

    // ---- Putting one there

    public async Task<FilesNow?> PutThere(KeyNow key, FilePlace place, string name, Secret? passphrase, Secret password, bool evenOpen = false)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(place);
        var ready = await Do<(Secret File, string Line)?>(() =>
        {
            var open = Open();
            return Knows(open, password) ? KeyExport.ForAccount(open, Find(open, key.Id).Current.Key!, passphrase) : null;
        }).ConfigureAwait(false);
        if (ready is not { } it) return null;
        using (it.File) await Write(place, name, it.File, it.Line, evenOpen).ConfigureAwait(false);
        return await After(place, T("The key is there.")).ConfigureAwait(false);
    }

    private static PrivateKey New(KeyKind kind) => kind switch { KeyKind.Rsa => PrivateKey.NewRsa(), KeyKind.Rsa3072 => PrivateKey.NewRsa(3072), KeyKind.Ecdsa => PrivateKey.NewEcdsa(), KeyKind.Ecdsa384 => PrivateKey.NewEcdsa(384), KeyKind.Ecdsa521 => PrivateKey.NewEcdsa(521), _ => PrivateKey.NewEd25519() };

    public async Task<FilesNow> MakeThere(FilePlace place, string name, KeyKind kind, string comment, Secret? passphrase, string? intoVault, bool evenOpen = false, bool forPutty = false)
    {
        ArgumentNullException.ThrowIfNull(place);
        // Whatever can refuse comes first, so that no file is left for which the vault has no place.
        if (intoVault is not null) DoNow(() => { Open(); CheckKeyName(intoVault); });
        var (key, file) = await Task.Run(() =>
        {
            var made = New(kind);
            return (made, forPutty ? KeyFile.WriteForPutty(made, comment, passphrase) : KeyFile.Write(made, comment, passphrase));
        }).ConfigureAwait(false);
        using (key)
        using (file)
        {
            await Write(place, name, file, forPutty ? null : key.Public.Line(comment), evenOpen).ConfigureAwait(false);
            string word = "";
            if (intoVault is not null)
            {
                bool isIn = false;
                try { await Do(() =>
                {
                    // The vault has the form of ssh. A file for PuTTY can be made from it at any time.
                    using var kept = KeyFile.Write(key, comment, passphrase);
                    AddNew(Open(), key, kept, intoVault, forPutty ? Path.GetFileNameWithoutExtension(name) : name, comment, passphrase);
                    isIn = true;
                    Follow();
                }).ConfigureAwait(false); }
                // The file is there and works, so this is no failure.
                catch (DeskProblem) when (isIn) { }
                catch (DeskProblem) { word = T("The key is there. Your vault doesn't have it yet. Take it in from the list."); }
            }
            return await After(place, word.Length > 0 ? word : T("The key is there."), word).ConfigureAwait(false);
        }
    }

    private Task Write(FilePlace place, string name, Secret file, string? line, bool evenOpen) => place.IsLinux ? DoInLinux(async () =>
    {
        using var script = LinuxKeys.Put(name, file, line, evenOpen);
        using var said = await RunIn(place.Name, script).ConfigureAwait(false);
        LinuxKeys.Confirm(Encoding.UTF8.GetString(said.Bytes), name);
    }) : Do(() => { KeyFolder.Put(FolderOf(place), name, file, line, evenOpen); });

    /// <summary>What lies there now. The job is done, so a place that doesn't answer any more doesn't make it a failure.</summary>
    /// <param name="done">What to say when it can't be looked at.</param>
    private async Task<FilesNow> After(FilePlace place, string done, string word = "")
    {
        try { return await LookAt(place).ConfigureAwait(false) with { Word = word }; }
        catch (DeskProblem problem) { return new(place, "", [], []) { Word = done + " " + problem.Message }; }
    }

    // ---- Repairing and deleting

    public async Task<FilesNow> Repair(FileNow file)
    {
        ArgumentNullException.ThrowIfNull(file);
        // The half beside it may have shown itself as a wrong one only after the passphrase.
        var there = There(file);
        if (file.Place.IsLinux) await DoInLinux(async () => { LinuxKeys.Confirm(await RunIn(file.Place.Name, LinuxKeys.Repair(there, file.Proven)).ConfigureAwait(false), file.Name); }).ConfigureAwait(false);
        else await Do(() => KeyFolder.Repair(there, file.Proven)).ConfigureAwait(false);
        return await After(file.Place, T("{0} is repaired.", file.Name)).ConfigureAwait(false);
    }

    public async Task<FileUse> WhoUses(FileNow file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var there = There(file);
        FileUsers users;
        KeysThere all;
        if (file.Place.IsLinux)
            (users, all) = await DoInLinux(async () => (LinuxKeys.UsersOf(there, await RunIn(file.Place.Name, LinuxKeys.Settings).ConfigureAwait(false)), await LookIn(file.Place.Name).ConfigureAwait(false))).ConfigureAwait(false);
        else
            (users, all) = await Do(() =>
            {
                var git = pc.Git is { } program ? new GitSetup(program, Memory) : null;
                // The two settings that can name a key file.
                var said = new[] { "user.signingKey", "core.sshCommand" }.Select(name => KeyValuePair.Create(name, git?.Get(name) ?? "")).Where(one => one.Value.Length > 0);
                return (SshConfigReader.UsersOf(there.Path, new ConfigHere(pc.SshFolder), said), LookHere(file.Place));
            }).ConfigureAwait(false);
        var (_, open, known) = Held();
        var entries = known ?? [];
        var shown = file.Proven ?? there.Public;
        var own = open is null ? null : entries.Whole(shown);
        return new(InVault(shown, open is null ? null : entries), own is not null && HereOf(open!).Backup?.Keys.Contains(own.Id) == true, own is null ? [] : Opens(entries, HereOf(open!), own.Id), [.. users.Hosts], [.. users.Git], users.IsUsual,
            [.. all.Keys.Where(other => other.Path != there.Path && shown is not null && shown.Equals(other.Public) && other.Half != PublicHalf.NotProven).Select(other => other.Name)]);
    }

    public async Task<FilesNow?> OpenThere(FileNow file, Secret? passphrase, int minutes, bool atStart)
    {
        ArgumentNullException.ThrowIfNull(file);
        var there = There(file);
        if (!State.Linux.Contains(file.Place.Name)) throw new DeskProblem(T("{0} doesn't use the keys of SSH Manager yet. Switch it on first.", file.Place.Shown));
        try
        {
            await DoInLinux(async () =>
            {
                using var script = LinuxSetup.OpenKey(there, passphrase, minutes, atStart);
                using var said = await RunIn(file.Place.Name, script).ConfigureAwait(false);
                return LinuxKeys.Confirm(Encoding.UTF8.GetString(said.Bytes), file.Name);
            }).ConfigureAwait(false);
        }
        catch (DeskProblem problem) when (problem.InnerException is Problem { Reason: Reason.WrongPassphrase }) { return null; }
        return await LookAt(file.Place).ConfigureAwait(false);
    }

    public async Task<FilesNow> CloseThere(IReadOnlyList<FileNow> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var place = files[0].Place;
        await DoInLinux(async () => LinuxKeys.Confirm(await RunIn(place.Name, LinuxSetup.CloseKeys(files.Select(There))).ConfigureAwait(false), files[0].Name)).ConfigureAwait(false);
        return await LookAt(place).ConfigureAwait(false);
    }

    public async Task<FilesNow> Delete(FileNow file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var there = There(file);
        // A key without its file would stay open until this Linux stops.
        if (there.Open is { IsOpen: true }) await DoInLinux(async () => LinuxKeys.Confirm(await RunIn(file.Place.Name, LinuxSetup.CloseKeys([there])).ConfigureAwait(false), file.Name)).ConfigureAwait(false);
        bool isWhole = file.Place.IsLinux ? await DoInLinux(async () => LinuxKeys.Confirm(await RunIn(file.Place.Name, LinuxKeys.Delete(there)).ConfigureAwait(false), file.Name)).ConfigureAwait(false) : await Do(() => KeyFolder.Delete(there)).ConfigureAwait(false);
        if (vault is { } open) { Afterwards(() => LookAtFiles(open)); Show(); }
        string word = isWhole ? "" : T("The private half is gone. The public one could not be deleted. It opens nothing.");
        return await After(file.Place, T("{0} is deleted.", file.Name), word).ConfigureAwait(false);
    }

    // ---- Trying a login

    /// <summary>How long the ssh of this PC may need. A program can ask the person for the password of the vault in between.</summary>
    internal TimeSpan SshPatience { get; set; } = TimeSpan.FromSeconds(60);

    public async Task<AccessNow> TryAccess(FilePlace place, string server)
    {
        ArgumentNullException.ThrowIfNull(place);
        AccessResult result;
        if (place.IsLinux) result = await DoInLinux(async () => AccessTest.ReadLinux(await RunIn(place.Name, AccessTest.Script(server)).ConfigureAwait(false))).ConfigureAwait(false);
        // This one holds up nothing else: the agent may need the same turn to answer it.
        else
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(over.Token);
            patience.CancelAfter(SshPatience);
            try { result = pc.Ssh is null ? new(Access.NoSsh, "", "", [], "") : AccessTest.Read(await pc.AskSsh(AccessTest.Words(server), patience.Token).ConfigureAwait(false)); }
            catch (OperationCanceledException) when (!over.IsCancellationRequested) { throw Sentences.Of(new Problem(Reason.NotReady, "ssh")); }
            catch (Exception error) when (InWords(error) is { } said) { throw said; }
        }
        // A key of the vault stands in the configuration as a file with the name of its entry.
        string key = result.Key.Replace('\\', '/');
        string name = key.Contains("/" + SshConfigWriter.Folder + "/", StringComparison.OrdinalIgnoreCase) ? NameOf(Entries, NameIn(key)[..^4]) : NameIn(key);
        return new(result.Kind, Sentences.Of(result, server.Trim(), name, place), result.Said);
    }
}
