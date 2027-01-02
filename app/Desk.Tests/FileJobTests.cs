using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;

namespace SshManager.Window.Tests;

/// <summary>Key files outside the vault, on this PC and in a login of a Linux. Every account in here is invented and lies in a folder of the test.</summary>
public sealed class FileJobTests : DeskTest
{
    private const string Mira = "/home/mira";

    private const UnixFileMode Mine = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private async Task<RealDesk> Opened(params string[] keys)
    {
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        foreach (string key in keys) await desk.MakeKey(key, KeyKind.Usual, null);
        return desk;
    }

    /// <summary>A key file as ssh-keygen leaves it.</summary>
    private static PublicKey Lay(string folder, string name, string? passphrase = null, bool withHalf = true, PrivateKey? own = null)
    {
        Directory.CreateDirectory(folder);
        using var key = own is null ? PrivateKey.NewEd25519() : null;
        using var phrase = passphrase is null ? null : Secret.FromText(passphrase);
        using var file = KeyFile.Write(own ?? key!, "mira@studio", phrase);
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, file.Bytes);
        File.SetUnixFileMode(path, Mine);
        if (withHalf) File.WriteAllText(path + ".pub", (own ?? key!).Public.Line("mira@studio") + "\n");
        return (own ?? key!).Public;
    }

    private string Ssh(FilePlace place) => place.IsLinux ? Path.Combine(HomeOf(place.Login), ".ssh") : Pc.SshFolder;

    // Everything has to work the same way in all three.
    public static TheoryData<string> Places => ["", "Ubuntu", "root@Ubuntu"];
    private FilePlace Place(string name)
    {
        if (name.Length == 0) return FilePlace.ThisPc;
        HaveLinux("Ubuntu");
        return FilePlace.In(name);
    }

    private static FileNow One(FilesNow there, string name) => there.Files.Single(file => file.Name == name);

    // ---- Without a vault

    [Theory, MemberData(nameof(Places))]
    public async Task Key_files_are_shown_and_made_before_there_is_a_vault(string name)
    {
        var place = Place(name);
        var desk = Start();
        Assert.Null(desk.Now.Vault);
        Assert.Empty((await desk.LookAt(place)).Files);
        var known = Lay(Ssh(place), "id_ed25519", "blue kettle");
        var there = await desk.LookAt(place);
        var file = Assert.Single(there.Files);
        Assert.Equal(("id_ed25519", "Ed25519", known.Fingerprint, "mira@studio", true, null), (file.Name, file.Kind, file.Fingerprint, file.Comment, file.HasPassphrase, file.InVault));
        Assert.Empty(file.Trouble);
        Assert.Equal(known.Line("mira@studio"), desk.PublicLine(file));

        // The passphrase is tried, and a wrong one says no.
        Assert.Null(await desk.Try(file, Typed("red kettle")));
        Assert.Null(await desk.Try(file, null));
        Assert.True((await desk.Try(file, Typed("blue kettle")))!.IsProven);

        // A new one, and nothing that lies there already is touched.
        there = await desk.MakeThere(place, "work", KeyKind.Ecdsa, "mira@work", Typed("green kettle"), null);
        Assert.Equal(["id_ed25519", "work"], there.Files.Select(one => one.Name));
        Assert.Equal(("ECDSA 256", true, ""), (One(there, "work").Kind, One(there, "work").HasPassphrase, there.Word));
        Assert.Equal(Mine, File.GetUnixFileMode(Path.Combine(Ssh(place), "work")));
        byte[] before = File.ReadAllBytes(Path.Combine(Ssh(place), "work"));
        await Refused(() => desk.MakeThere(place, "work", KeyKind.Usual, "", null, null));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(Ssh(place), "work")));
        // Every size, and the file for PuTTY, which has both halves in one.
        foreach (var (kind, words) in new[] { (KeyKind.Rsa3072, "RSA 3072"), (KeyKind.Ecdsa384, "ECDSA 384"), (KeyKind.Ecdsa521, "ECDSA 521") }) Assert.Equal(words, One(await desk.MakeThere(place, "k" + words[^3..], kind, "", null, null), "k" + words[^3..]).Kind);
        there = await desk.MakeThere(place, "mine.ppk", KeyKind.Usual, "mira@putty", Typed("green kettle"), null, forPutty: true);
        Assert.StartsWith("PuTTY-User-Key-File-3: ssh-ed25519", File.ReadAllText(Path.Combine(Ssh(place), "mine.ppk")), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Ssh(place), "mine.ppk.pub")));
        Assert.Equal(Mine, File.GetUnixFileMode(Path.Combine(Ssh(place), "mine.ppk")));
        Assert.Equal(("mira@putty", true), (One(there, "mine.ppk").Comment, One(there, "mine.ppk").HasPassphrase));
        Assert.Empty(One(there, "mine.ppk").Trouble);
        Assert.True((await desk.Try(One(there, "mine.ppk"), Typed("green kettle")))!.IsProven);
        await Refused(() => desk.MakeThere(place, "mine.ppk", KeyKind.Usual, "", null, null, forPutty: true));
        // Without a vault nothing can go into one, and then no file is made either.
        await Assert.ThrowsAnyAsync<DeskProblem>(() => desk.MakeThere(place, "other", KeyKind.Usual, "", null, "Other"));
        await Assert.ThrowsAnyAsync<DeskProblem>(() => desk.TakeIn(file, Typed("blue kettle")));
        Assert.False(File.Exists(Path.Combine(Ssh(place), "other")));
    }

    [Fact]
    public async Task Files_that_somebody_picks_are_shown_also_a_public_half_alone()
    {
        string folder = Path.Combine(Folder, "picked");
        var one = Lay(folder, "one");
        var half = Lay(folder, "half");
        File.Delete(Path.Combine(folder, "half"));
        File.WriteAllText(Path.Combine(folder, "letter.txt"), "Dear Mira");
        var desk = Start();
        string At(string name) => Path.Combine(folder, name);
        var there = await desk.LookAt([At("one"), At("one.pub"), At("half.pub"), At("letter.txt"), At("gone")]);
        Assert.Equal([("one", one.Fingerprint, false), ("half.pub", half.Fingerprint, true)], there.Files.Select(file => (file.Name, file.Fingerprint, file.IsPublicOnly)));
        Assert.Equal(["letter.txt", "gone"], there.LeftOut.Select(left => left.Name));
        Assert.Equal(half.Line("mira@studio"), desk.PublicLine(there.Files[1]));
        await Refused(() => desk.Delete(there.Files[1]));
        Assert.True(File.Exists(At("half.pub")));
        // A folder shows what lies in it.
        Assert.Equal(["one"], (await desk.LookAt([folder])).Files.Select(file => file.Name));
        // Windows shows a Linux as a folder. From there the rights and the owner are wrong.
        Assert.Contains("Choose that Linux", await Refused(() => desk.LookAt([@"\\wsl.localhost\Ubuntu\home\mira\.ssh\id_ed25519"])), StringComparison.Ordinal);
        Assert.Contains("Choose that Linux", await Refused(() => desk.LookAt(new FilePlace(Folder: @"\\wsl$\Ubuntu\home"))), StringComparison.Ordinal);
    }

    // ---- With a vault

    [Theory, MemberData(nameof(Places))]
    public async Task A_key_goes_into_the_vault_and_from_the_vault_into_an_account(string name)
    {
        var place = Place(name);
        Lay(Ssh(place), "id_ed25519", "blue kettle");
        var desk = await Opened("Home");
        var file = One(await desk.LookAt(place), "id_ed25519");
        Assert.Equal("", file.InVault);
        Assert.Null(await desk.TakeIn(file, Typed("red kettle")));
        Assert.Single(desk.Now.Keys);
        var taken = await desk.TakeIn(file, Typed("blue kettle"));
        Assert.NotNull(taken);
        Assert.Equal(Protection.Kept, taken.Protection);
        Assert.Equal(taken.Name, One(await desk.LookAt(place), "id_ed25519").InVault);
        Assert.True(File.Exists(Path.Combine(Ssh(place), "id_ed25519")));
        Assert.Contains("already", await Refused(() => desk.TakeIn(file, Typed("blue kettle"))), StringComparison.Ordinal);

        // Out of the vault it needs the password of the vault. The file can get a passphrase that the vault doesn't need.
        var home = desk.Now.Keys.Single(key => key.Name == "Home");
        Assert.Null(await desk.PutThere(home, place, "home", null, Typed("copper lantern")));
        Assert.False(File.Exists(Path.Combine(Ssh(place), "home")));
        var there = await desk.PutThere(home, place, "home", Typed("green kettle"), Typed());
        Assert.NotNull(there);
        Assert.Equal(("Home", true, home.Fingerprint), (One(there, "home").InVault, One(there, "home").HasPassphrase, One(there, "home").Fingerprint));
        Assert.NotNull(await desk.Try(One(there, "home"), Typed("green kettle")));
        // The key in the vault stays as it was.
        Assert.Equal(Protection.None, desk.Now.Keys.Single(key => key.Name == "Home").Protection);

        // A new key can go into both places at once.
        there = await desk.MakeThere(place, "both", KeyKind.Usual, "mira@both", null, "Both");
        Assert.Equal("Both", One(there, "both").InVault);
        Assert.Contains(desk.Now.Keys, key => key.Name == "Both");
        // A name that the vault has already is refused before there is a file.
        await Refused(() => desk.MakeThere(place, "again", KeyKind.Usual, "", null, "Both"));
        // The vault keeps a key for PuTTY in the form of ssh, and it is the same key.
        there = await desk.MakeThere(place, "putty.ppk", KeyKind.Ecdsa384, "", Typed("green kettle"), "Putty", forPutty: true);
        Assert.Equal(("Putty", KeyFormat.OpenSsh, Protection.Kept), (One(there, "putty.ppk").InVault, desk.Now.Keys.Single(key => key.Name == "Putty").Files[0].Format, desk.Now.Keys.Single(key => key.Name == "Putty").Protection));
        Assert.False(File.Exists(Path.Combine(Ssh(place), "again")));

        // While the vault is locked the list says nothing about what is in it.
        desk.Lock();
        Assert.All((await desk.LookAt(place)).Files, one => Assert.Null(one.InVault));
    }

    [Theory, MemberData(nameof(Places))]
    public async Task What_ssh_refuses_is_named_and_repaired(string name)
    {
        var place = Place(name);
        string ssh = Ssh(place);
        Lay(ssh, "open", withHalf: false);
        File.SetUnixFileMode(Path.Combine(ssh, "open"), Mine | UnixFileMode.OtherRead);
        Lay(ssh, "lines");
        File.WriteAllText(Path.Combine(ssh, "lines"), File.ReadAllText(Path.Combine(ssh, "lines")).ReplaceLineEndings("\r\n"));
        Lay(ssh, "mixed", "blue kettle");
        string other = File.ReadAllText(Path.Combine(ssh, "lines.pub"));
        File.WriteAllText(Path.Combine(ssh, "mixed.pub"), other);
        var desk = Start();
        var there = await desk.LookAt(place);
        Assert.Equal([FileTrouble.OpenToOthers, FileTrouble.NoHalf], One(there, "open").Trouble);
        Assert.Equal([FileTrouble.BadLines], One(there, "lines").Trouble);
        Assert.Equal([FileTrouble.OtherHalf], One(there, "mixed").Trouble);
        there = await desk.Repair(One(there, "open"));
        there = await desk.Repair(One(there, "lines"));
        there = await desk.Repair(One(there, "mixed"));
        Assert.Equal(3, there.Files.Length);
        Assert.All(there.Files, file => Assert.Empty(file.Trouble));
        Assert.Equal(other, File.ReadAllText(Path.Combine(ssh, "mixed.pub.before")));
    }

    [Fact]
    public async Task A_drive_that_protects_nothing_gets_a_key_only_after_a_yes()
    {
        string stick = Directory.CreateDirectory(Path.Combine(Folder, "stick")).FullName;
        var place = new FilePlace(Folder: stick);
        var desk = await Opened("Home");
        KeyFolder.WithoutRights.Value = stick;
        try
        {
            var why = await Assert.ThrowsAsync<NoRightsProblem>(() => desk.MakeThere(place, "id", KeyKind.Usual, "", null, null));
            Assert.Contains("Nothing was written", why.Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<NoRightsProblem>(() => desk.PutThere(desk.Now.Keys[0], place, "home", null, Typed()));
            await Assert.ThrowsAsync<NoRightsProblem>(() => desk.WriteFiles(desk.Now.Keys[0], new(stick), null, Typed()));
            Assert.Empty(Directory.EnumerateFileSystemEntries(stick));
            Assert.Equal(["id"], (await desk.MakeThere(place, "id", KeyKind.Usual, "", null, null, evenOpen: true)).Files.Select(file => file.Name));
            Assert.Equal(["home", "id"], (await desk.PutThere(desk.Now.Keys[0], place, "home", null, Typed(), evenOpen: true))!.Files.Select(file => file.Name));
            Assert.NotEmpty((await desk.WriteFiles(desk.Now.Keys[0], new(stick), null, Typed(), evenOpen: true))!.Value);
        }
        finally { KeyFolder.WithoutRights.Value = null; }
        // Another refusal is never one that a yes can lift.
        var other = await Assert.ThrowsAsync<DeskProblem>(() => desk.MakeThere(place, "id", KeyKind.Usual, "", null, null));
        Assert.IsNotType<NoRightsProblem>(other);
    }

    [Theory, MemberData(nameof(Places))]
    public async Task A_locked_vault_says_nothing_about_a_file_also_when_ssh_still_knows_its_servers(string name)
    {
        var place = Place(name);
        string ssh = Ssh(place);
        var desk = await Opened("Home");
        await desk.PutThere(desk.Now.Keys[0], place, "home", Typed("green kettle"), Typed());
        string half = Path.Combine(Directory.CreateDirectory(Path.Combine(Folder, "halves")).FullName, "home.pub");
        File.Copy(Path.Combine(ssh, "home.pub"), half);
        // With a switch on, the names of the servers and the public halves stay known while the vault is locked.
        desk.Use(new GitSite("GitHub", "github.com"), "Home", "mira");
        await desk.Change(desk.Now.Pc with { Windows = true });
        await desk.Settled;
        desk.Lock();
        await desk.Settled;
        Assert.Contains("github.com", File.ReadAllText(Path.Combine(Pc.SshFolder, "jsy-ssh-manager", "config")), StringComparison.Ordinal);
        // "Not in your vault" would be wrong, and "in your vault" would tell it to whoever sits there now.
        var file = One(await desk.LookAt(place), "home");
        Assert.Null(file.InVault);
        Assert.Null((await desk.Try(file, Typed("green kettle")))!.InVault);
        Assert.Null((await desk.WhoUses(file)).InVault);
        Assert.Null(One(await desk.LookAt([half]), "home.pub").InVault);
    }

    // ---- Deleting

    [Theory, MemberData(nameof(Places))]
    public async Task Before_a_file_goes_it_is_said_who_uses_it(string name)
    {
        var place = Place(name);
        string ssh = Ssh(place);
        using var key = PrivateKey.NewEd25519();
        Lay(ssh, "id_ed25519", own: key);
        Lay(ssh, "copy", own: key);
        Lay(ssh, "alone");
        File.WriteAllText(Path.Combine(ssh, "config"), "Host shop\n  HostName shop.example\n  IdentityFile ~/.ssh/id_ed25519\n");
        var desk = await Opened();
        var there = await desk.LookAt(place);
        var use = await desk.WhoUses(One(there, "id_ed25519"));
        Assert.Equal(("", true, false), (use.InVault, use.IsUsual, use.IsLast));
        Assert.Equal(["shop"], use.Hosts);
        Assert.Equal(["copy"], use.Others);
        use = await desk.WhoUses(One(there, "alone"));
        Assert.Equal((false, true), (use.IsUsual, use.IsLast));
        Assert.Empty(use.Hosts);
        // In the vault it is safe, and what opens with it there is named too.
        await desk.TakeIn(One(there, "alone"), null);
        use = await desk.WhoUses(One(there, "alone"));
        Assert.Equal((desk.Now.Keys.Single().Name, false), (use.InVault, use.IsLast));
        desk.Lock();
        // A locked vault says nothing, so nobody may think that the key is safe.
        use = await desk.WhoUses(One(there, "alone"));
        Assert.Equal((null, true), (use.InVault, use.IsLast));
    }

    [Fact]
    public async Task A_usual_name_counts_only_where_ssh_looks_by_itself()
    {
        string stick = Path.Combine(Folder, "stick");
        Lay(stick, "id_ed25519");
        Lay(Pc.SshFolder, "id_ed25519");
        var desk = Start();
        Assert.True((await desk.WhoUses(One(await desk.LookAt(FilePlace.ThisPc), "id_ed25519"))).IsUsual);
        // The usual folder stays the usual one when somebody opens it as a folder.
        Assert.True((await desk.WhoUses(One(await desk.LookAt([Pc.SshFolder]), "id_ed25519"))).IsUsual);
        // Nobody would dare to delete the copy on the stick if the window said here too that more may depend on it.
        Assert.False((await desk.WhoUses(One(await desk.LookAt(new FilePlace(Folder: stick)), "id_ed25519"))).IsUsual);
    }

    [Theory, MemberData(nameof(Places))]
    public async Task A_vault_with_only_the_public_half_keeps_no_key_safe(string name)
    {
        var place = Place(name);
        using var key = PrivateKey.NewEd25519();
        Lay(Ssh(place), "id_ed25519", own: key);
        string half = Path.Combine(Directory.CreateDirectory(Path.Combine(Folder, "halves")).FullName, "studio.pub");
        File.WriteAllText(half, key.Public.Line("mira@studio") + "\n");
        var desk = await Opened();
        await desk.TakeIn([Assert.Single(await desk.Look([half])).Id], new Dictionary<string, Secret>());
        var inVault = Assert.Single(desk.Now.Keys);
        Assert.Equal((true, key.Public.Fingerprint), (inVault.IsPublicOnly, inVault.Fingerprint));
        // Whoever reads "in your vault" deletes the file, and this one is the last with the private half.
        var file = One(await desk.LookAt(place), "id_ed25519");
        Assert.Equal("", file.InVault);
        var use = await desk.WhoUses(file);
        Assert.Equal(("", true), (use.InVault, use.IsLast));
        // The public half itself is there.
        Assert.Equal(inVault.Name, One(await desk.LookAt([half]), "studio.pub").InVault);
    }

    [Theory, MemberData(nameof(Places))]
    public async Task Only_the_file_that_was_seen_is_deleted(string name)
    {
        var place = Place(name);
        string ssh = Ssh(place), path = Path.Combine(ssh, "id_ed25519");
        Lay(ssh, "id_ed25519");
        Lay(ssh, "stays");
        var desk = Start();
        var seen = One(await desk.LookAt(place), "id_ed25519");
        // Another key took its place meanwhile.
        Lay(ssh, "id_ed25519");
        byte[] now = File.ReadAllBytes(path);
        Assert.Contains("another file now", await Refused(() => desk.Delete(seen)), StringComparison.Ordinal);
        await Refused(() => desk.Repair(seen));
        await Refused(() => desk.Try(seen, null));
        Assert.Equal(now, File.ReadAllBytes(path));
        var there = await desk.Delete(One(await desk.LookAt(place), "id_ed25519"));
        Assert.Equal(["stays"], there.Files.Select(file => file.Name));
        Assert.False(File.Exists(path) || File.Exists(path + ".pub"));
        Assert.Equal("", there.Word);
        // A second time there is nothing.
        await Refused(() => desk.Delete(seen));
    }

    [Theory, MemberData(nameof(Places))]
    public async Task A_public_half_that_could_not_be_deleted_is_named(string name)
    {
        var place = Place(name);
        string path = Path.Combine(Ssh(place), "id_ed25519");
        Lay(Ssh(place), "id_ed25519");
        var desk = Start();
        var seen = One(await desk.LookAt(place), "id_ed25519");
        // Something that can't be deleted as a file lies there now.
        File.Delete(path + ".pub");
        Directory.CreateDirectory(path + ".pub");
        var there = await desk.Delete(seen);
        Assert.StartsWith("The private half is gone. The public one could not be deleted.", there.Word, StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(0, "nothing")]
    [InlineData(300, "nothing")]
    [InlineData(-1, "all")]
    public async Task A_Linux_that_stops_in_between_deletes_everything_or_nothing(int cut, string gone)
    {
        var place = Place("Ubuntu");
        string path = Path.Combine(Ssh(place), "id_ed25519");
        Lay(Ssh(place), "id_ed25519");
        var desk = Start();
        var file = One(await desk.LookAt(place), "id_ed25519");
        var works = Pc.Linux;
        // Half of the script arrives, or half of the answer.
        Pc.Linux = (who, script) => cut >= 0 ? works(who, script[..Math.Min(cut, script.Length)]) : (works(who, script).Item1, []);
        await Refused(() => desk.Delete(file));
        Assert.Equal(gone == "nothing", File.Exists(path));
        Assert.Equal(gone == "nothing", File.Exists(path + ".pub"));
        Pc.Linux = works;
        Assert.Equal(gone == "nothing" ? 1 : 0, (await desk.LookAt(place)).Files.Length);
    }

    [Fact]
    public async Task What_is_done_stays_done_when_the_stick_is_gone_afterwards()
    {
        string stick = Path.Combine(Folder, "stick");
        Lay(stick, "old");
        var desk = Start();
        var file = One(await desk.LookAt([stick]), "old");
        // Somebody pulls it out right after the file is gone, before the list is read again.
        bool wasPulled = false;
        Hears = text =>
        {
            if (wasPulled || !text.StartsWith("{0} is deleted", StringComparison.Ordinal)) return;
            Assert.False(File.Exists(Path.Combine(stick, "old")));
            Directory.Delete(stick);
            wasPulled = true;
        };
        FilesNow there;
        try { there = await desk.Delete(file); }
        finally { Hears = null; }
        Assert.True(wasPulled);
        Assert.Empty(there.Files);
        // It says that the file is deleted, and why there is no list.
        Assert.StartsWith("old is deleted. ", there.Word, StringComparison.Ordinal);
        Assert.True(there.Word.Length > "old is deleted. ".Length);
    }

    [Fact]
    public async Task What_is_done_stays_done_when_the_Linux_doesn_t_answer_afterwards()
    {
        var place = Place("Ubuntu");
        Lay(Ssh(place), "id_ed25519");
        var desk = Start();
        var file = One(await desk.LookAt(place), "id_ed25519");
        var works = Pc.Linux;
        int runs = 0;
        Pc.Linux = (who, script) => Interlocked.Increment(ref runs) == 1 ? works(who, script) : (1, []);
        var there = await desk.Delete(file);
        Assert.StartsWith("id_ed25519 is deleted.", there.Word, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Ssh(place), "id_ed25519")));
    }

    // ---- A login that has keys of its own

    [Fact]
    public async Task The_logins_of_a_Linux_are_named_and_each_has_its_own_files()
    {
        HaveLinux("Ubuntu");
        var desk = Start();
        Assert.Equal([("mira", true), ("root", false)], (await desk.Logins("Ubuntu")).Where(login => login.Name is "mira" or "root").Select(login => (login.Name, login.IsUsual)));
        await desk.MakeThere(FilePlace.In("root@Ubuntu"), "id_ed25519", KeyKind.Usual, "", null, null);
        Assert.Empty((await desk.LookAt(FilePlace.In("Ubuntu"))).Files);
        Assert.Single((await desk.LookAt(FilePlace.In("root@Ubuntu"))).Files);
        Assert.Equal(["Ubuntu", "root@Ubuntu"], Pc.Ran.Select(run => run.Linux).Distinct());
    }

    [Theory]
    [InlineData("Ubuntu", LinuxWay.EachTime)]
    [InlineData("root@Ubuntu", LinuxWay.EachTime)]
    [InlineData("root@Ubuntu", LinuxWay.UntilItStops)]
    [InlineData("root@Ubuntu", LinuxWay.App)]
    public async Task A_login_opens_its_keys_in_the_way_that_was_chosen(string name, LinuxWay way)
    {
        var place = Place(name);
        var desk = await Opened("Home");
        var home = desk.Now.Keys[0];
        await desk.PutThere(home, place, "home", null, Typed());
        string config = Path.Combine(Ssh(place), "jsy-ssh-manager", "config");
        LinuxNow[] With(LinuxNow one) => [.. desk.Now.Pc.Linux.Where(other => other.Name != name), one];
        // A site that opens with this key, so that there is something to write.
        desk.Use(new GitSite("GitHub", "github.com"), "Home", "mira");
        await desk.Change(desk.Now.Pc with { Linux = [.. With(new(name, true) { Way = way })] });
        await desk.Settled;
        Assert.Equal("", desk.Now.Trouble);
        var there = desk.Now.Pc.Linux.Single(one => one.Name == name);
        Assert.Equal((true, way, 1), (there.IsOn, there.Way, there.Files));
        Assert.Equal(way == LinuxWay.App ? [there.Shown] : [], desk.Now.WorksIn);
        // The last part leads to a key that the person opened, in every way.
        string Servers() => File.ReadAllText(config).Split("\nMatch exec")[0];
        string written = Servers();
        Assert.Contains("IdentityFile", written, StringComparison.Ordinal);
        Assert.Contains("~/.ssh/home", written, StringComparison.Ordinal);
        Assert.Equal(way != LinuxWay.EachTime, written.Contains("IdentityAgent", StringComparison.Ordinal));
        // The same after the next start, also while nothing looks at the Linux.
        await desk.DisposeAsync();
        desk = Start();
        await desk.Settled;
        Assert.Equal((true, way, 1), desk.Now.Pc.Linux.Where(one => one.Name == name).Select(one => (one.IsOn, one.Way, one.Files)).Single());

        Assert.True(await desk.Open(Typed()));
        // The time of this way is kept, and a key that opens says so. What the script does stands in the checks of the engine.
        if (way == LinuxWay.UntilItStops)
        {
            await desk.Change(desk.Now.Pc with { Linux = [.. With(new(name, true) { Way = way, Minutes = 60 })] });
            await desk.Settled;
            Assert.Equal(60, desk.Now.Pc.Linux.Single(one => one.Name == name).Minutes);
            Assert.Contains("ssh-agent -D -t 3600 -a", File.ReadAllText(Path.Combine(Ssh(place), "..", ".config", "systemd", "user", "jsy-ssh-manager-keys.service")), StringComparison.Ordinal);
            var file = One(await desk.LookAt(place), "home");
            // This file has no passphrase, so nothing opens or closes it.
            Assert.Null(file.Ready);
            var before = Pc.Linux;
            Pc.Linux = (linux, script) => Encoding.UTF8.GetString(script).Contains("put \"$open/ask\"", StringComparison.Ordinal) ? (0, "no WrongPassphrase\nend\n"u8.ToArray()) : before(linux, script);
            Assert.Null(await desk.OpenThere(file, Typed(), 60, false));
            Pc.Linux = (linux, script) => Encoding.UTF8.GetString(script).Contains("put \"$open/ask\"", StringComparison.Ordinal) ? (0, "end\n"u8.ToArray()) : before(linux, script);
            Assert.NotNull(await desk.OpenThere(file, Typed(), 60, false));
            Pc.Linux = before;
            await desk.CloseThere([file]);
        }

        // Another way takes the place of the first.
        var next = way == LinuxWay.App ? LinuxWay.EachTime : LinuxWay.App;
        await desk.Change(desk.Now.Pc with { Linux = [.. With(new(name, true) { Way = next })] });
        await desk.Settled;
        Assert.Equal(next, desk.Now.Pc.Linux.Single(one => one.Name == name).Way);
        Assert.Equal(next != LinuxWay.EachTime, Servers().Contains("IdentityAgent", StringComparison.Ordinal));

        // A file that goes also leaves the configuration.
        await desk.Delete(One(await desk.LookAt(place), "home"));
        await desk.Settled;
        Assert.DoesNotContain("~/.ssh/home", File.ReadAllText(config), StringComparison.Ordinal);

        // Off again, and nothing of ours is left there.
        await desk.Change(desk.Now.Pc with { Linux = [.. With(new(name, false))] });
        await desk.Settled;
        Assert.False(File.Exists(config));
        Assert.DoesNotContain(desk.Now.Pc.Linux, one => one.IsOn);
    }

    [Theory]
    [InlineData("open to others")]
    [InlineData("lines of Windows")]
    [InlineData("another login")]
    [InlineData("nobody proved it")]
    public async Task A_file_that_ssh_refuses_is_no_key_of_the_login(string what)
    {
        var place = Place("Ubuntu");
        string path = Path.Combine(Ssh(place), "home"), config = Path.Combine(Ssh(place), "jsy-ssh-manager", "config");
        var desk = await Opened("Home");
        // With a passphrase only the public half says which key it is.
        await desk.PutThere(desk.Now.Keys[0], place, "home", Typed("green kettle"), Typed());
        desk.Use(new GitSite("GitHub", "github.com"), "Home", "mira");
        await desk.Change(desk.Now.Pc with { Linux = [new("Ubuntu", true) { Way = LinuxWay.EachTime }] });
        async Task<int> Files()
        {
            await desk.LookAt(place);
            await desk.Settled;
            Assert.Equal("", desk.Now.Trouble);
            int files = desk.Now.Pc.Linux.Single(one => one.Name == "Ubuntu").Files;
            // What the window counts is what ssh there is told to use.
            Assert.Equal(files == 1, File.ReadAllText(config).Contains("~/.ssh/home", StringComparison.Ordinal));
            return files;
        }
        Assert.Equal(1, await Files());
        byte[] file = File.ReadAllBytes(path);
        string stat = Path.Combine(Folder, "linux", "bin", "stat");
        switch (what)
        {
            case "open to others": File.SetUnixFileMode(path, Mine | UnixFileMode.GroupRead | UnixFileMode.OtherRead); break;
            case "lines of Windows": File.WriteAllText(path, File.ReadAllText(path).Replace("\n", "\r\n", StringComparison.Ordinal)); break;
            case "nobody proved it":
                // The old form hides which key it is, and this one is another than its public half says.
                string other = Path.Combine(Folder, "other");
                using (var made = Process.Start("/usr/bin/ssh-keygen", ["-q", "-m", "PEM", "-t", "rsa", "-b", "2048", "-N", "blue kettle", "-f", other])) await made.WaitForExitAsync(TestContext.Current.CancellationToken);
                File.WriteAllBytes(path, File.ReadAllBytes(other));
                break;
            default:
                File.Delete(stat);
                File.WriteAllText(stat, "#!/bin/sh\ncase \"$*\" in \"-c %u \"*) echo 4711 ;; \"-L -c %a %u %U \"*) echo 600 4711 ben ;; *) exec /usr/bin/stat \"$@\" ;; esac\n");
                File.SetUnixFileMode(stat, Mine | UnixFileMode.UserExecute);
                break;
        }
        Assert.Equal(0, await Files());
        // As it was before, it counts again.
        File.WriteAllBytes(path, file);
        File.SetUnixFileMode(path, Mine);
        if (what == "another login")
        {
            File.Delete(stat);
            File.CreateSymbolicLink(stat, "/usr/bin/stat");
        }
        Assert.Equal(1, await Files());
    }

    // ---- Trying a login

    [Fact]
    public async Task A_login_is_tried_without_asking_anybody()
    {
        var server = Serve("mira");
        var desk = await Opened("Home");
        await desk.Change(desk.Now.Pc with { Windows = true });
        File.SetUnixFileMode(Path.Combine(Pc.SshFolder, "jsy-ssh-manager", "ssh-link.exe"), UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
        string address = $"ssh -p {server.Port} mira@127.0.0.1";
        // Nobody compared its key yet, and trying doesn't do it in passing.
        var result = await desk.TryAccess(FilePlace.ThisPc, address);
        Assert.Equal((Access.UnknownServer, false), (result.Kind, result.IsIn));
        server.Let(desk.PublicLine("Home"));
        using (var visit = desk.Visit(address)) Assert.IsType<Arrived>(await visit.Trust(Assert.IsType<FirstTime>(await visit.Go(default)).Key, default));
        desk.Change(desk.Now.Places[0] with { Name = "shop" });
        await desk.Settled;
        server.Let();
        Assert.Equal(Access.Refused, (await desk.TryAccess(FilePlace.ThisPc, "shop")).Kind);
        server.Let(desk.PublicLine("Home"));
        result = await desk.TryAccess(FilePlace.ThisPc, "shop");
        Assert.Equal((Access.Opens, "shop let you in with Home."), (result.Kind, result.Words.Replace(" (127.0.0.1)", "", StringComparison.Ordinal)));
        Assert.Contains("127.0.0.1", result.Said, StringComparison.Ordinal);
        server.Dispose();
        Assert.Equal(Access.NoAnswer, (await desk.TryAccess(FilePlace.ThisPc, "shop")).Kind);
        await Refused(() => desk.TryAccess(FilePlace.ThisPc, "-oProxyCommand=touch /tmp/x"));
    }

    [Fact]
    public async Task A_login_of_a_Linux_tries_a_server_itself()
    {
        var place = Place("root@Ubuntu");
        var desk = Start();
        string tools = Path.Combine(Folder, "linux", "bin");
        File.WriteAllText(Path.Combine(tools, "ssh"), "#!/bin/sh\necho 'debug1: Server accepts key: " + Mira + "/.ssh/id_ed25519 ED25519 SHA256:abc' >&2\necho 'Authenticated to shop.example ([192.0.2.7]:22) using \"publickey\".' >&2\n");
        var result = await desk.TryAccess(place, "mira@shop.example");
        Assert.Equal(Access.Opens, result.Kind);
        Assert.Contains("id_ed25519", result.Words, StringComparison.Ordinal);
        Assert.Equal("root@Ubuntu", Pc.Ran.Last().Linux);
        File.Delete(Path.Combine(tools, "ssh"));
        Assert.Equal(Access.NoSsh, (await desk.TryAccess(place, "mira@shop.example")).Kind);
    }
}
