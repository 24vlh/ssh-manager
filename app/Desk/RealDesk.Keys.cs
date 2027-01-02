using System.Collections.Immutable;
using System.Text;

namespace SshManager.Window;

/// <summary>The keys: what they open, how they come into the vault and how they leave it.</summary>
public sealed partial class RealDesk
{
    // By the blob of a file: whether it has a passphrase, and its form. A file in the vault never changes.
    private readonly Dictionary<string, (bool HasPassphrase, KeyFormat Format)> looked = [];
    // By the entry of a key: where its file lies on this PC too.
    private volatile IReadOnlyList<KeyOnPc> liesHere = [];

    private void LookAtFiles(Vault open)
    {
        try { liesHere = Directory.Exists(pc.SshFolder) ? KeysOnPc.Look(open, [pc.SshFolder]) : []; }
        catch (Problem) { liesHere = []; }
    }

    private Protection ProtectionOf(Vault open, KeyEntry key)
    {
        if (key.Passphrase is not null) return Protection.Kept;
        return key.PrivateFile is { } file && LookInto(open, file).HasPassphrase ? Protection.Asked : Protection.None;
    }

    private (bool HasPassphrase, KeyFormat Format) LookInto(Vault open, StoredFile file)
    {
        lock (looked)
        {
            if (!looked.TryGetValue(file.Blob, out var its))
            {
                using var bytes = open.Read(file.Blob);
                var read = KeyFile.Read(bytes.Bytes);
                looked[file.Blob] = its = (read?.IsEncrypted == true, read?.Format ?? KeyFormat.OpenSsh);
            }
            return its;
        }
    }

    private ImmutableArray<KeptFile> FilesOf(Vault open, KeyEntry key) =>
        [.. key.Originals.Select(one => LookInto(open, one.File) is var its ? new KeptFile(one.File.Name, one.File.Size, its.Format) { Id = one.File.Blob, Folder = one.Folder, Protection = one.Passphrase is not null ? Protection.Kept : its.HasPassphrase ? Protection.Asked : Protection.None } : null!), .. key.PublicFile is { } shown ? [new KeptFile(shown.Name, shown.Size)] : Array.Empty<KeptFile>()];

    private ImmutableArray<KeyNow> MakeKeys(Vault open, IReadOnlyList<Entry> entries)
    {
        var here = Here;
        var kept = here.Backup?.Keys ?? [];
        var signs = SigningKeys(entries);
        var all = new List<KeyNow>();
        foreach (var entry in entries)
        {
            if (entry.Current.Key is not { } key) continue;
            var known = PublicKey.TryReadBase64(key.Public, out var read) ? read : null;
            all.Add(new(entry.Id, NameOf(entries, entry.Id), known is null ? T("Kind not known yet") : Sentences.Of(known), Opens(entries, here, entry.Id), signs.Contains(entry.Id), ProtectionOf(open, key),
                here.Used.TryGetValue(entry.Id, out var at) ? at : null, liesHere.FirstOrDefault(file => file.Entry == entry.Id)?.Path ?? "")
            {
                Fingerprint = known?.Fingerprint ?? "", Comment = key.Comment, Added = key.Added.LocalDateTime, AsksEachTime = key.Ask == AskWhen.EveryTime, IsLocked = key.IsLocked, IsInBackup = kept.Contains(entry.Id),
                IsPublicOnly = !key.IsWhole, Files = FilesOf(open, key)
            });
        }
        return [.. all.OrderBy(key => key.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The names of the servers and sites, and "GitHub in D:\Code\Client" for an account in a folder.</summary>
    private static ImmutableArray<string> Opens(IReadOnlyList<Entry> entries, VaultHere here, string key) =>
    [
        .. from entry in entries
           where entry.Current.Server?.Key == key
           let server = entry.Current.Server!
           select IsUsual(entries, entry) ? server.Name : T("{0} in {1}", SiteName(server.Address), here.Folders.FirstOrDefault(folder => folder.Site == entry.Id)?.Folder ?? T("a folder on another PC"))
    ];

    /// <summary>The keys that sign for Git on this PC: the usual one, and those of the accounts in single folders.</summary>
    private IEnumerable<string> SigningKeys(IReadOnlyList<Entry> entries)
    {
        var here = Here;
        if (!State.Git && State.Linux.IsEmpty) return [];
        bool isUsual = here.SignsWith.Length > 0;
        var keys = entries.Where(entry => here.Folders.Any(folder => folder.Site == entry.Id && (folder.Signs ?? isUsual))).Select(entry => entry.Current.Server?.Key).OfType<string>();
        return isUsual ? keys.Append(here.SignsWith) : keys;
    }

    private void CheckKeyName(string name, string? own = null)
    {
        if (name.Trim().Length == 0) throw new DeskProblem(T("The key needs a name."));
        if (Entries.FirstOrDefault(entry => entry.Id != own && string.Equals(entry.Current.Key?.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase)) is { } other) throw new DeskProblem(T("Another key has the name {0}.", other.Current.Key!.Name));
    }

    private static string FreeName(string wanted, IEnumerable<string> taken, string between)
    {
        var all = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string name = wanted;
        for (int number = 2; all.Contains(name); number++) name = $"{wanted}{between}{Number(number)}";
        return name;
    }

    // ---- Take in what lies on the PC

    /// <summary>What was found, with the content of the key files, for as long as the person chooses from it.</summary>
    private sealed record Found(FoundKeys All, Dictionary<string, FoundKey> Keys, Dictionary<string, FoundHalf> Halves, Dictionary<string, FoundServer> Servers, Dictionary<string, string> Names) : IDisposable
    {
        public void Dispose() => All.Dispose();
    }

    private Found? found;

    public void DropFound() => Drop(ref found);

    public Task<ImmutableArray<FoundThing>> Look(IReadOnlyList<string>? files) => Do(() => Look(files, null));

    public Task<ImmutableArray<FoundThing>> LookInside(string folder) => Do(() => Look([], Path.GetFullPath(folder)));

    /// <param name="inside">The folder that is searched with all folders in it. It brings keys only.</param>
    private ImmutableArray<FoundThing> Look(IReadOnlyList<string>? files, string? inside)
    {
        var open = Open();
        // In many folders the same name comes again and again, so there each file is shown with its way.
        string Shown(string path) => inside is null ? Path.GetFileName(path) : Path.GetRelativePath(inside, path);
        // Whoever chooses a folder with an old configuration, or the configuration itself, means its servers too.
        string[] copies = files is null ? [] : [.. files.Select(FolderOfSettings).OfType<string>().Distinct()];
        FoundServer[] servers = files is null ? [.. SshConfigReader.Read(pc.SshFolder, pc.User)] : [.. copies.SelectMany(copy => SshConfigReader.Read(copy, pc.User).Select(server => server with { KeyFiles = [.. server.KeyFiles.Select(path => InCopy(copy, path))] })).DistinctBy(server => server.Name, StringComparer.OrdinalIgnoreCase)];
        // The configuration can name a key that lies in another folder.
        string[] paths = [.. files is null ? Directory.Exists(pc.SshFolder) ? [pc.SshFolder] : Array.Empty<string>() : [.. files, .. copies], .. servers.SelectMany(server => server.KeyFiles).Where(File.Exists)];
        FoundKeys all;
        try { all = inside is null ? KeyImport.Look(paths, open) : KeyImport.LookInside(inside, open); }
        catch (Problem problem) when (inside is not null && problem.Reason == Reason.TooLarge) { throw new DeskProblem(T("More than {0} files lie in this folder. Choose a smaller one inside it.", Number(KeyImport.MostInside))); }
        var things = new List<FoundThing>();
        var taken = open.Entries.Select(entry => entry.Current.Key?.Name).OfType<string>().ToList();
        var keys = new Dictionary<string, FoundKey>();
        foreach (var key in all.Keys)
        {
            string which = "key " + Number(things.Count), kind = key.Public is { } known ? Sentences.Of(known) : T("kind not known yet");
            string detail = key.Key.Format == KeyFormat.Putty ? T("{0}, {1}, made with PuTTY", Shown(key.Path), kind) : $"{Shown(key.Path)}, {kind}";
            if (key.Entry is { } own)
            {
                things.Add(new(which, Shown(key.Path), T("In your vault already, as {0}", open.Find(own)!.Current.Key!.Name), FoundState.Known));
                continue;
            }
            if (keys.Values.FirstOrDefault(key.IsSameFile) is { } twin)
            {
                things.Add(new(which, Shown(key.Path), T("The same file as {0}", inside is null ? twin.Path : Shown(twin.Path)), FoundState.Known));
                continue;
            }
            // Another file of one key comes to that key and makes no second one.
            string? main = open.Entries.Whole(key.Public)?.Current.Key!.Name ?? (key.Public is null ? null : keys.FirstOrDefault(one => key.Public.Equals(one.Value.Public)) is { Key: { } first } ? things.First(thing => thing.Id == first).Name : null);
            if (main is not null)
            {
                keys[which] = key;
                things.Add(new(which, Shown(key.Path), T("{0}. Another file of the key {1}", detail, main), key.NeedsPassphrase ? FoundState.NeedsPassphrase : FoundState.New) { IsOpen = !key.Key.IsEncrypted });
                continue;
            }
            // Its public half waits in the vault already, and the entry keeps its name.
            string? half = open.Entries.Half(key.Public)?.Current.Key!.Name;
            string name = half ?? FreeName(NameFor(key.Path, key.Comment), taken, " ");
            if (half is null) taken.Add(name);
            keys[which] = key;
            things.Add(new(which, name, half is null ? detail : T("{0}. Your vault has its public half already", detail), key.NeedsPassphrase ? FoundState.NeedsPassphrase : FoundState.New) { IsOpen = !key.Key.IsEncrypted });
        }
        // In the usual folder many a public half lies alone, because its key is in the vault or on another PC. Only one that somebody chose is meant.
        var halves = new Dictionary<string, FoundHalf>();
        FoundHalf[] meant = files is null ? [] : inside is not null ? [.. all.Halves] : [.. all.Halves.Where(half => files.Any(file => IsSame(Path.GetFullPath(file), half.Path)) || !copies.Any(copy => IsSame(Path.GetFullPath(copy), Path.GetDirectoryName(half.Path)!)))];
        foreach (var half in meant)
        {
            string which = "half " + Number(things.Count);
            if ((open.Entries.Whole(half.Public) ?? open.Entries.Half(half.Public)) is { } own) things.Add(new(which, Shown(half.Path), T("In your vault already, as {0}", own.Current.Key!.Name), FoundState.Known));
            else
            {
                string name = FreeName(NameFor(half.Path, half.Comment), taken, " ");
                taken.Add(name);
                halves[which] = half;
                things.Add(new(which, name, T("{0}, {1}. Only the public half, so it opens nothing", Shown(half.Path), Sentences.Of(half.Public)), FoundState.New) { IsHalf = true });
            }
        }
        var places = new Dictionary<string, FoundServer>();
        foreach (var server in servers)
        {
            string which = "server " + Number(things.Count);
            string who = $"{server.Login}@{server.Address}", detail = keys.FirstOrDefault(key => server.KeyFiles.Contains(key.Value.Path)).Key is { } its ? T("{0}, with the key {1}", who, things.First(thing => thing.Id == its).Name) : who;
            // A command in the configuration can start programs, so it stays out, and the person has to know.
            if (server.LeftOut.Count > 0) detail = T("{0}. Without {1}, because that can start programs", detail, string.Join(", ", server.LeftOut));
            if (open.Entries.Any(entry => string.Equals(entry.Current.Server?.Name, server.Name, StringComparison.OrdinalIgnoreCase))) things.Add(new(which, server.Name, T("In your vault already"), FoundState.Known, true));
            else
            {
                places[which] = server;
                things.Add(new(which, server.Name, detail, FoundState.New, true));
            }
        }
        foreach (var left in all.LeftOut)
            things.Add(new("left " + left.Path, Shown(left.Path), left.Reason == Reason.NotReady ? T("It lies only in the cloud. Open it once, so that it comes onto this PC.") : Sentences.Of(new Problem(left.Reason, Path.GetFileName(left.Path))).Message, FoundState.NotAKey));
        // Each by its name, as long as somebody can read them.
        foreach (string file in all.NoKeys.Take(MostNamed)) things.Add(new("left " + file, Shown(file), T("Not a key"), FoundState.NotAKey));
        if (all.NoKeys.Count - MostNamed is > 0 and var more) things.Add(new("more", Count("{0} more file", "{0} more files", more), T("Not a key"), FoundState.NotAKey) { Files = more });
        // Somebody who chose a file wants to hear about each. In the usual folder the other files are no surprise.
        string[] named = [.. all.Keys.SelectMany(key => new[] { key.Path, key.Path + ".pub" }), .. meant.Select(half => half.Path), .. all.LeftOut.Select(left => left.Path)];
        foreach (string file in (files ?? []).Where(file => (servers.Length == 0 || FolderOfSettings(file) is null) && !named.Any(path => IsSame(path, Path.GetFullPath(file)) || Directory.Exists(file) && IsSame(Path.GetDirectoryName(path)!, Path.GetFullPath(file)))))
            things.Add(new("left " + file, Path.GetFileName(file), Directory.Exists(file) ? T("There is no key and no server in this folder") : T("Not a key"), FoundState.NotAKey));
        Hold(open, ref found, new(all, keys, halves, places, things.ToDictionary(thing => thing.Id, thing => thing.Name)));
        return [.. things.OrderBy(thing => thing.IsServer)];
    }

    private const int MostNamed = 200;

    /// <summary>The folder with the configuration of ssh that the person means with this file or folder, or null when there is none.</summary>
    private static string? FolderOfSettings(string file) =>
        Directory.Exists(file) ? new[] { file, Path.Combine(file, ".ssh") }.FirstOrDefault(folder => File.Exists(Path.Combine(folder, "config")))
        : File.Exists(file) && string.Equals(Path.GetFileName(file), "config", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(Path.GetFullPath(file)) : null;

    /// <summary>An old configuration can name its keys with the full path of the PC from before. In the copy they lie beside it, and a key of this PC with the same name is another one.</summary>
    private static string InCopy(string copy, string path) =>
        path.Split('/', '\\') is [.., var folder, var name] && folder.Equals(".ssh", StringComparison.OrdinalIgnoreCase) && Path.Combine(copy, name) is var beside && File.Exists(beside) ? beside : path;

    // "id_ed25519" says nothing, and most people have written something into the comment.
    private static string NameFor(string path, string comment)
    {
        string own = Path.GetFileNameWithoutExtension(path);
        bool isUsual = own is "id_rsa" or "id_ed25519" or "id_ecdsa" or "id_dsa" or "id_ed25519_sk" or "id_ecdsa_sk" or "identity";
        return isUsual && comment.Trim() is { Length: > 0 and <= 40 } said ? said : own;
    }

    public Task<string?> TakeIn(IReadOnlyList<string> things, IReadOnlyDictionary<string, Secret> passphrases) => Do<string?>(() =>
    {
        var open = Open();
        if (found is not { } all || !things.Any(which => all.Names.ContainsKey(which))) throw new DeskProblem(T("This list is out of date. Open it again."));
        var keys = all.Keys.Where(key => things.Contains(key.Key)).ToArray();
        var halves = all.Halves.Where(half => things.Contains(half.Key)).ToArray();
        var servers = all.Servers.Where(server => things.Contains(server.Key)).Select(server => server.Value).ToArray();
        foreach (var (which, typed) in passphrases) if (all.Keys.TryGetValue(which, out var key) && !key.Unlock(typed)) return which;
        var at = DateTimeOffset.UtcNow;
        open.Change(draft => BringIn(draft, [.. keys.Select(key => (all.Names[key.Key], key.Value))], [.. halves.Select(half => (all.Names[half.Key], half.Value))], servers, all.All.Keys, at));
        Drop(ref found);
        Afterwards(() => LookAtFiles(open));
        Show();
        return null;
    });

    /// <param name="seen">All keys that were found, also those that stay out. A server can name one that the vault has already.</param>
    private static void BringIn(Draft draft, (string Name, FoundKey Key)[] keys, (string Name, FoundHalf Half)[] halves, IReadOnlyList<FoundServer> servers, IReadOnlyList<FoundKey> seen, DateTimeOffset at)
    {
        // The same key can lie in several files.
        var own = new Dictionary<string, string>();
        var files = new Dictionary<string, string>();
        foreach (var (name, key) in keys)
        {
            // An old file can show only with its passphrase which key it is.
            if (draft.Entries.Whole(key.Public) is { } same) key.AddFileTo(draft, files[key.Path] = same.Id);
            // The file that would have given the name may have stayed out.
            else files[key.Path] = key.AddTo(draft, FreeName(name, draft.Entries.Select(entry => entry.Current.Key?.Name).OfType<string>(), " "), draft.Entries.Half(key.Public));
        }
        foreach (var entry in draft.Entries) if (entry.Current.Key is { Public.Length: > 0, IsWhole: true } there) own.TryAdd(there.Public, entry.Id);
        // The whole key may have come in with the same press.
        foreach (var (name, half) in halves) if (!own.ContainsKey(half.Public.Base64) && draft.Entries.Half(half.Public) is null) half.AddTo(draft, name);
        var places = draft.Entries.Where(entry => entry.Current.Server is not null).ToDictionary(entry => entry.Current.Server!.Name, entry => entry.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var server in servers.OrderBy(server => server.Through.Length > 0))
        {
            string? key = server.KeyFiles.Select(path => files.GetValueOrDefault(path) ?? (seen.FirstOrDefault(key => key.Path == path)?.Public is { } shown ? own.GetValueOrDefault(shown.Base64) : null)).FirstOrDefault(id => id is not null);
            places[server.Name] = draft.Add(new ServerEntry
            {
                Name = server.Name, Address = server.Address, Port = server.Port, Login = server.Login, Key = key, Added = at, Through = places.GetValueOrDefault(server.Through),
                Git = GitSites.Find(server.Address) is null ? null : new(), IsForAddress = GitSites.Find(server.Address) is not null && draft.Entries.All(entry => entry.Current.Server?.Address != server.Address),
                HostKeys = GitSites.Find(server.Address) is { } site ? Trusted(site, at) : [.. server.HostKeys.Select(host => new HostKey(host.Base64, at))]
            });
        }
    }

    // ---- Make and change

    public Task<KeyNow> MakeKey(string name, KeyKind kind, Secret? passphrase, string? comment = null) => Do(() =>
    {
        var open = Open();
        CheckKeyName(name);
        comment = CheckComment(comment ?? name);
        using var key = New(kind);
        using var file = KeyFile.Write(key, comment, passphrase);
        string of = kind switch { KeyKind.Rsa or KeyKind.Rsa3072 => "id_rsa_", KeyKind.Ecdsa or KeyKind.Ecdsa384 or KeyKind.Ecdsa521 => "id_ecdsa_", _ => "id_ed25519_" } + string.Concat(name.Select(letter => char.IsAsciiLetterOrDigit(letter) ? char.ToLowerInvariant(letter) : '_'));
        string made = AddNew(open, key, file, name, of, comment, passphrase);
        return Now.Keys.FirstOrDefault(own => own.Id == made) ?? throw new DeskProblem(T("The vault was locked in the meantime. The key {0} is in it already.", name));
    });

    /// <summary>It stands on one line behind the public half. Servers and sites show it.</summary>
    private static string CheckComment(string comment) => comment.Any(char.IsControl) ? throw new DeskProblem(T("The comment is one line without special signs.")) : comment.Trim() is { Length: <= 200 } good ? good : throw new DeskProblem(T("The comment is too long. It can have 200 letters."));

    /// <param name="of">The name of its file.</param>
    private static string AddNew(Vault open, PrivateKey key, Secret file, string name, string of, string comment, Secret? passphrase)
    {
        byte[] shown = Encoding.UTF8.GetBytes(key.Public.Line(comment) + "\n");
        string made = "";
        open.Change(draft => made = draft.Add(new KeyEntry
        {
            Name = name.Trim(), Public = key.Public.Base64, Comment = comment, Added = DateTimeOffset.UtcNow, Passphrase = passphrase is null ? null : draft.Store(passphrase.Bytes),
            PrivateFile = new(of, draft.Store(file.Bytes), file.Length), PublicFile = new(of + ".pub", draft.Store(shown), shown.Length)
        }));
        return made;
    }

    private static Entry Find(Vault open, string id) => open.Find(id) ?? throw new DeskProblem(T("It isn't in your vault any more."));

    public void Change(KeyNow key) => DoNow(() =>
    {
        var open = Open();
        var entry = Find(open, key.Id);
        CheckKeyName(key.Name, key.Id);
        string comment = CheckComment(key.Comment);
        open.Change(draft =>
        {
            var next = entry.Current.Key! with { Name = key.Name.Trim(), Ask = key.AsksEachTime ? AskWhen.EveryTime : AskWhen.ElsewhereOnly };
            // The public file is this line, so it is written anew. The private file stays as it is, byte for byte.
            if (comment != next.Comment && KeyIn(next.Public) is { } shown)
            {
                byte[] line = Encoding.UTF8.GetBytes(shown.Line(comment) + "\n");
                next = next with { PublicFile = next.PublicFile is { } own ? new(own.Name, draft.Store(line), line.Length) : null };
            }
            draft.Change(entry, next with { Comment = comment });
        });
    });

    public void LockKey(string id) => DoNow(() =>
    {
        var open = Open();
        var entry = Find(open, id);
        open.Change(draft => draft.Change(entry, entry.Current.Key! with { IsLocked = true }));
    });

    public Task<bool> UnlockKey(string id, Secret password) => Do(() =>
    {
        var open = Open();
        if (!Knows(open, password)) return false;
        var entry = Find(open, id);
        if (entry.Current.Key is { IsLocked: true } key) open.Change(draft => draft.Change(entry, key with { IsLocked = false }));
        return true;
    });

    public Task<bool> Try(KeyNow key, Secret? passphrase) => Do(() =>
    {
        ArgumentNullException.ThrowIfNull(key);
        var open = Open();
        var entry = Find(open, key.Id);
        try
        {
            using var own = OpenKey(entry, passphrase);
            byte[] proof = "proof"u8.ToArray();
            var known = entry.Current.Key!.Public;
            if (!own.Public.Verify(proof, own.Sign(proof)) || known.Length > 0 && known != own.Public.Base64) throw new Problem(Reason.KeyDoesNotMatch, key.Name);
            // An old file shows its public half only now.
            if (known.Length == 0) open.Change(draft => draft.Change(entry, entry.Current.Key with { Public = own.Public.Base64 }));
            return true;
        }
        catch (Problem problem) when (problem.Reason is Reason.WrongPassphrase or Reason.KeyNeedsPassphrase) { return false; }
    });

    public Action Remove(string id)
    {
        Action back = () => { };
        DoNow(() =>
        {
            var open = Open();
            var entry = Find(open, id);
            // A site goes with its accounts in folders. Each is an entry of its own.
            Entry[] with = [entry, .. entry.Current.Server is { IsGit: true } site && IsUsual(Entries, entry) ? open.Entries.Where(other => other.Id != id && other.Current.Server is { IsGit: true } own && IsSameAddress(own, site)) : []];
            var undo = open.ChangeWithReturn(with, draft => { foreach (var one in with) draft.Remove(one); });
            // Found where they are taken out. Settings that can't be read yet are changed later, and only then it is known what was there.
            ImmutableArray<FolderPlace> folders = [];
            NoteOf(open.Id, here =>
            {
                folders = [.. here.Folders.Where(folder => with.Any(one => one.Id == folder.Site))];
                return folders.IsEmpty ? here : here with { Folders = here.Folders.RemoveRange(folders) };
            });
            Follow();
            back = () =>
            {
                if (vault != open) throw new DeskProblem(T("The vault was locked since then. “Bring something back” on the page Vault finds it in a backup."));
                undo();
                NoteOf(open.Id, here => folders.IsEmpty ? here : here with { Folders = here.Folders.AddRange(folders) });
                Follow();
            };
        });
        return () => DoNow(back);
    }

    public Action ForgetPassphrase(string key, string file = "")
    {
        Action back = () => { };
        DoNow(() =>
        {
            var open = Open();
            var entry = Find(open, key);
            var undo = open.ChangeWithReturn([entry], draft =>
            {
                var its = entry.Current.Key!;
                draft.Change(entry, file.Length == 0 || file == its.PrivateFile?.Blob ? its with { Passphrase = null } : its with { Others = [.. its.Others.Select(one => one.File.Blob == file ? one with { Passphrase = null } : one)] });
            });
            // It was opened for use, and from now on the person is asked.
            agent.CloseKeys();
            back = () =>
            {
                if (vault != open) throw new DeskProblem(T("The vault was locked since then, so this can't be undone. Type the passphrase when we ask for it."));
                undo();
            };
        });
        return () => DoNow(back);
    }

    // ---- Out of the vault

    public Task<ImmutableArray<string>?> WriteFiles(KeyNow key, KeyFilesWanted wanted, Secret? passphrase, Secret? password, bool evenOpen = false) => Do<ImmutableArray<string>?>(() =>
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var open = Open();
        if (wanted.Form != KeyForm.Half && !(password is not null && Knows(open, password))) return null;
        var entry = OnlyWith(Find(open, key.Id).Current.Key!, wanted.File);
        string? called = wanted.Name.Trim() is { Length: > 0 } name ? name : null;
        IReadOnlyList<string> made = wanted.Form switch
        {
            KeyForm.Putty => [KeyExport.WritePutty(open, entry, wanted.Folder, passphrase, evenOpen, called)],
            KeyForm.Half => [KeyExport.WriteHalf(open, entry, wanted.Folder, called)],
            _ => KeyExport.Write(open, entry, wanted.Folder, wanted.WithHalf, evenOpen, called)
        };
        return [.. made.Select(path => Path.GetFileName(path))];
    });

    public Task<KeyCopyAnswer> CopyToVault(KeyNow key, string path, Secret itsPassword, Secret password, bool withServers) => Do(() =>
    {
        ArgumentNullException.ThrowIfNull(key);
        var open = Open();
        if (!Knows(open, password)) return new KeyCopyAnswer(true, false);
        if (IsSame(Path.GetFullPath(path), open.Path)) throw new DeskProblem(T("This is the vault that is open. Choose another one."));
        Vault other;
        try { other = Vault.Open(path, itsPassword); }
        catch (Problem problem) when (problem.Reason == Reason.WrongPassword) { return new KeyCopyAnswer(false, true); }
        using (other)
        {
            // A backup stays as it was made, or it would no longer be one.
            if (other.Id == open.Id) throw new DeskProblem(T("This is a copy of the vault that is open, for example a backup. Choose another vault."));
            return new KeyCopyAnswer(false, false, other.Name, KeyCopy.To(open, other, Find(open, key.Id).Id, withServers));
        }
    });

    private static KeyEntry OnlyWith(KeyEntry key, string file) => file.Length == 0 ? key : key.With(key.Originals.FirstOrDefault(one => one.File.Blob == file) ?? throw new DeskProblem(T("The vault doesn't have this file any more.")));

    public Task<Secret?> ReadPassphrase(string key, Secret password, string file = "") => Do(() =>
    {
        var open = Open();
        if (!Knows(open, password)) return null;
        return OnlyWith(Find(open, key).Current.Key!, file).Passphrase is { } kept ? open.Read(kept) : throw new DeskProblem(T("The vault doesn't have this passphrase any more."));
    });

    public async Task PutAway(KeyNow key)
    {
        Secret? typed = null;
        // The key has to prove itself before its file goes. Without a passphrase in the vault only the person can open it.
        if (Open().Find(key.Id) is { Current.Key: { Passphrase: null } } entry && key.Protection == Protection.Asked) typed = await AskFor(entry, new(Own, ""), null, default).ConfigureAwait(false) ?? throw new OperationCanceledException();
        using (typed) await PutAway(key, typed).ConfigureAwait(false);
    }

    private Task PutAway(KeyNow key, Secret? passphrase) => Do(() =>
    {
        var open = Open();
        LookAtFiles(open);
        var there = liesHere.Where(file => file.Entry == key.Id).ToArray();
        if (HereOf(open).Backup is null) throw new DeskProblem(T("There is no backup yet. Back up first. Nothing was deleted."));
        var proven = new List<ProvenFile>();
        var stuck = new List<(string Name, Problem Why)>();
        try
        {
            foreach (var file in there) proven.Add(Prove(open, file, key.Name, passphrase));
            // From here on nothing needs the vault, so a lock doesn't stop halfway.
            foreach (var file in proven)
                try { file.Delete(); }
                catch (Problem problem) { stuck.Add((Path.GetFileName(file.Path), problem)); }
        }
        finally { foreach (var file in proven) file.Dispose(); }
        Afterwards(() => LookAtFiles(open));
        Show();
        if (stuck is [var (left, why), ..]) throw stuck.Count == there.Length ? why : new DeskProblem(T("{0} is still there, because Windows didn't let us delete it. The other files of this key are gone.", left), why);
    });

    private ProvenFile Prove(Vault open, KeyOnPc file, string key, Secret? passphrase)
    {
        Problem? last = null;
        // The newest one usually has it. Any other that has it is as good.
        foreach (var backup in copies.All)
            try { return KeysOnPc.Prove(open, file, backup.Path, passphrase); }
            catch (Problem problem) when (problem.Reason is Reason.NotInBackup or Reason.Missing or Reason.CannotRead) { last = problem; }
        throw last ?? new Problem(Reason.NotInBackup, key);
    }

    /// <summary>For ssh of the engine. The key stays open only for one signature.</summary>
    private PrivateKey OpenKey(Entry entry, Secret? typed = null)
    {
        var open = Open();
        var key = open.Find(entry.Id)?.Current.Key ?? throw new Problem(Reason.Missing, T("The key"));
        if (key.PrivateFile is not { } file) throw new Problem(Reason.Missing, key.Name);
        if (key.IsLocked) throw new DeskProblem(T("You have locked the key {0}. Unlock it first, in its menu on the page Keys.", key.Name));
        using var bytes = open.Read(file.Blob);
        var read = KeyFile.Read(bytes.Bytes) ?? throw new Problem(Reason.NotAKey, key.Name);
        if (!read.IsEncrypted) return read.Open();
        if (key.Passphrase is { } kept)
        {
            using var passphrase = open.Read(kept);
            return read.Open(passphrase);
        }
        return typed is null ? throw new Problem(Reason.KeyNeedsPassphrase, key.Name) : read.Open(typed);
    }

    public string PublicLine(string key) => KeyNamed(Entries, key).Current.Key is { } own && PublicKey.TryReadBase64(own.Public, out var shown) ? shown.Line(own.Comment.Length > 0 ? own.Comment : own.Name) : throw new DeskProblem(T("The public half of {0} isn't known yet. Use the key once, then we know it.", key));
}
