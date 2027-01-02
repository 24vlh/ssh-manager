using System.IO;
using System.Collections.Immutable;

namespace SshManager.Window.Tests;

/// <summary>Key files outside the vault, all of them invented. No test of the window opens a real file.</summary>
internal sealed partial class Invented
{
    private const string Profile = @"C:\Users\mira", Home = "/home/mira";
    public const string DiskFolder = Profile + @"\.ssh", StickFolder = @"F:\keys";
    // A public key made for this list. Nobody has its private half.
    private static readonly PublicKey Known = Generated();
    private static PublicKey Generated() { using var key = PrivateKey.NewEd25519(); return key.Public; }

    private static FileNow File(FilePlace place, string name, string kind, string fingerprint, string comment, bool isProtected, params FileTrouble[] trouble) =>
        new(place, (place.IsLinux ? Home + "/.ssh/" : place.Folder.Length > 0 ? place.Folder + @"\" : DiskFolder + @"\") + name, name, kind)
        {
            Fingerprint = fingerprint.Length == 0 ? "" : "SHA256:" + fingerprint, Comment = comment, Format = name.EndsWith(".ppk", StringComparison.Ordinal) ? KeyFormat.Putty : KeyFormat.OpenSsh, Size = kind.StartsWith("RSA", StringComparison.Ordinal) ? 1823 : 411, HasPassphrase = isProtected,
            Trouble = [.. trouble], CanBeRepaired = trouble.Length > 0 && !trouble.Any(one => one is FileTrouble.IsLink or FileTrouble.OtherOwner) && fingerprint.Length > 0
        };

    private static string Print(string id) => Usual.Keys.First(key => key.Id == id).Fingerprint["SHA256:".Length..];

    private readonly Dictionary<FilePlace, FilesNow> places = new()
    {
        [FilePlace.ThisPc] = new(FilePlace.ThisPc, DiskFolder,
        [
            File(FilePlace.ThisPc, "id_ed25519", "Ed25519", Print("k1"), "mira@studio", false),
            File(FilePlace.ThisPc, "id_rsa", "RSA 2048", Print("k4"), "old laptop", false, FileTrouble.OpenToOthers),
            File(FilePlace.ThisPc, "printer.pem", T("Kind not known yet"), "", "", true, FileTrouble.NoHalf),
            File(FilePlace.ThisPc, "work_key", "Ed25519", "Nb5VcXz1AsDf2GhJkLm3QwErTy4UiOp6ZxCvBn7MqWe", "mira@client.example", true)
        ], [("notes.key", T("Not a key"))]),
        [new("Ubuntu")] = new(new("Ubuntu"), "~/.ssh", [File(new("Ubuntu"), "id_ed25519", "Ed25519", "Uu3BnTuQw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8Mm3", "mira@ubuntu", true), File(new("Ubuntu"), "deploy", "ECDSA 256", "Dd3PlOyQw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8Mm3", "", false, FileTrouble.OpenToOthers, FileTrouble.BadLines)], []),
        [new("Ubuntu", "root")] = new(new("Ubuntu", "root"), "~/.ssh", [], []),
        [new(Folder: StickFolder)] = new(new(Folder: StickFolder), StickFolder, [File(new(Folder: StickFolder), "router.ppk", "RSA 3072", "Rr5TuEzQw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8Mm3", "router in the cellar", false)], [])
    };

    /// <summary>A Linux in which keys are open in every way.</summary>
    public void HasOpenKeys()
    {
        FilePlace ubuntu = new("Ubuntu");
        places[ubuntu] = places[ubuntu] with
        {
            Files =
            [
                .. places[ubuntu].Files.Select(file => file.Name == "id_ed25519" ? file with { Ready = new(true, null, true) } : file),
                File(ubuntu, "nas", "Ed25519", "Nn7BnTuQw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8Mm3", "mira@ubuntu", true) with { Ready = new(true, At(0, 14, 30)) },
                File(ubuntu, "work", "Ed25519", "Ww9BnTuQw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8Mm3", "mira@client.example", true) with { Ready = new(false) }
            ]
        };
    }

    /// <summary>The next key that is written anywhere outside the vault meets a drive that protects nothing.</summary>
    public bool HasNoRights { get; set; }
    /// <summary>What the next answer about a file says beside the list.</summary>
    public string Word { get; set; } = "";
    public Access NextAccess { get; set; } = Access.Opens;
    /// <summary>What the window asked the desk to do with files, in its words, so that a test sees that nothing else happened.</summary>
    public List<string> Done { get; } = [];

    private void MayWrite(bool evenOpen)
    {
        if (HasNoRights && !evenOpen) throw new NoRightsProblem(T("This place protects no file, as most USB sticks and some network drives. Everybody who gets hold of {0} there can use the key. Nothing was written.", T("the file")));
    }

    private FilesNow There(FilePlace place) => places.GetValueOrDefault(place) ?? new(place, place.IsLinux ? "~/.ssh" : place.Folder, [], []);
    private FilesNow Put(FilePlace place, Func<ImmutableArray<FileNow>, IEnumerable<FileNow>> change)
    {
        var there = There(place);
        places[place] = there = there with { Files = [.. change(there.Files).OrderBy(file => file.Name, StringComparer.Ordinal)] };
        return there with { Word = Word };
    }

    public async Task<ImmutableArray<LinuxLogin>> Logins(string linux)
    {
        await Work();
        MayRefuse();
        return [new("mira", 1000, "/home/mira", true), new("root", 0, "/root", false), new("shop", 1001, "/home/shop", false)];
    }

    public async Task<FilesNow> LookAt(FilePlace place)
    {
        await Work();
        MayRefuse();
        return There(place);
    }

    public async Task<FilesNow> LookAt(IReadOnlyList<string> files)
    {
        await Work();
        MayRefuse();
        var all = places.Values.SelectMany(place => place.Files).Where(file => files.Contains(file.Path)).ToImmutableArray();
        var place = new FilePlace(Folder: Path.GetDirectoryName(files[0]) ?? "");
        ImmutableArray<FileNow> halves = [.. files.Where(file => file.EndsWith(".pub", StringComparison.Ordinal)).Select(file => new FileNow(place, file, Path.GetFileName(file), "Ed25519") { IsPublicOnly = true, Fingerprint = Known.Fingerprint, Comment = "leo@workshop", Size = 98, Proven = Known })];
        return new(place, place.Folder, [.. all, .. halves], [.. files.Where(file => !file.EndsWith(".pub", StringComparison.Ordinal) && all.All(one => one.Path != file)).Select(file => (Path.GetFileName(file), T("Not a key")))]);
    }

    public string PublicLine(FileNow file) => "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIInventedInventedInventedInventedInvented2 " + file.Comment;

    public async Task<FileNow?> Try(FileNow file, Secret? passphrase)
    {
        await Work();
        MayRefuse();
        if (file.HasPassphrase && (passphrase is null || Text(passphrase) != Passphrase)) return null;
        var known = file with { Proven = Known, Kind = file.Fingerprint.Length == 0 ? "RSA 3072" : file.Kind, Fingerprint = file.Fingerprint.Length == 0 ? "SHA256:Pp5RiNtQw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8Mm3" : file.Fingerprint, CanBeRepaired = !file.Trouble.IsEmpty };
        Put(file.Place, files => files.Select(one => one.Path == file.Path ? known : one));
        return known;
    }

    public async Task<KeyNow?> TakeIn(FileNow file, Secret? passphrase)
    {
        await Work();
        MayRefuse();
        if (passphrase is not null && Text(passphrase) != Passphrase) return null;
        Done.Add("take in " + file.Name);
        var key = Key("file" + Now.Keys.Length, file.Comment.Length > 0 ? file.Comment : file.Name, file.Kind, [], false, !file.HasPassphrase ? Protection.None : passphrase is null ? Protection.Asked : Protection.Kept, null, file.Fingerprint.Replace("SHA256:", "", StringComparison.Ordinal), 0) with { IsInBackup = false };
        Set(Now with { Keys = Now.Keys.Add(key) });
        return key;
    }

    public async Task<FilesNow?> PutThere(KeyNow key, FilePlace place, string name, Secret? passphrase, Secret password, bool evenOpen = false)
    {
        await Work();
        MayRefuse();
        if (Text(password) != Password) return null;
        MayWrite(evenOpen);
        Done.Add($"put {key.Name} into {place.Name}/{name}");
        return Put(place, files => files.Add(File(place, name, key.Kind, key.Fingerprint["SHA256:".Length..], key.Name, passphrase is not null || key.Protection != Protection.None)));
    }

    public async Task<FilesNow> MakeThere(FilePlace place, string name, KeyKind kind, string comment, Secret? passphrase, string? intoVault, bool evenOpen = false, bool forPutty = false)
    {
        await Work();
        MayRefuse();
        MayWrite(evenOpen);
        Done.Add($"make {place.Name}/{name} {kind}" + (forPutty ? " for PuTTY" : "") + (intoVault is null ? "" : " and " + intoVault));
        const string print = "Nn3WmAdeQw7eRt2YuIo9PaSd4FgHj6KlZx1CvBn8Mm3";
        string made = KindChoice.WordsOf(kind);
        if (intoVault is not null) Set(Now with { Keys = Now.Keys.Add(Key("made" + Now.Keys.Length, intoVault, made, [], false, passphrase is null ? Protection.None : Protection.Kept, null, print, 0) with { IsInBackup = false }) });
        return Put(place, files => files.Add(File(place, name, made, print, comment, passphrase is not null)));
    }

    public async Task<FilesNow> Repair(FileNow file)
    {
        await Work();
        MayRefuse();
        Done.Add("repair " + file.Name);
        return Put(file.Place, files => files.Select(one => one.Path == file.Path ? file with { Trouble = [], CanBeRepaired = false } : one));
    }

    public async Task<FileUse> WhoUses(FileNow file)
    {
        await Work();
        MayRefuse();
        var key = Now.IsOpen ? Now.Keys.FirstOrDefault(one => one.Fingerprint == file.Fingerprint) : null;
        return new(!Now.IsOpen ? null : key?.Name ?? "", key?.IsInBackup == true, key?.Opens ?? [], file.Name.StartsWith("id_", StringComparison.Ordinal) ? [] : ["client-web", "client-old"], file.Name == "work_key" ? ["core.sshCommand"] : [], file.Name.StartsWith("id_", StringComparison.Ordinal), []);
    }

    public async Task<FilesNow?> OpenThere(FileNow file, Secret? passphrase, int minutes, bool atStart)
    {
        await Work();
        MayRefuse();
        if (passphrase is null ? file.Ready is not { AtStart: true } : Text(passphrase) != Passphrase) return null;
        Done.Add($"open {file.Name} {(atStart ? "always" : $"{minutes}")}");
        return Put(file.Place, files => files.Select(one => one.Path == file.Path ? one with { Ready = new(true, minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null, atStart) } : one));
    }

    public async Task<FilesNow> CloseThere(IReadOnlyList<FileNow> files)
    {
        await Work();
        MayRefuse();
        Done.Add("close " + string.Join(" ", files.Select(file => file.Name)));
        return Put(files[0].Place, all => all.Select(one => files.Any(file => file.Path == one.Path) ? one with { Ready = one.Ready! with { IsOpen = false, Until = null } } : one));
    }

    public async Task<FilesNow> Delete(FileNow file)
    {
        await Work();
        MayRefuse();
        Done.Add("delete " + file.Name);
        return Put(file.Place, files => files.Where(one => one.Path != file.Path));
    }

    public async Task<AccessNow> TryAccess(FilePlace place, string server)
    {
        await Work();
        MayRefuse();
        string said = NextAccess == Access.Opens ? "Authenticated to 192.168.1.20 ([192.168.1.20]:22) using \"publickey\"." : $"mira@{server}: Permission denied (publickey).";
        return new(NextAccess, Sentences.Of(new AccessResult(NextAccess, "", "", [], said), server, "Home", place), said);
    }
}
