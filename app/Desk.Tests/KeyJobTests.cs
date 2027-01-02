namespace SshManager.Window.Tests;

/// <summary>Keys come into the vault, change, and leave it.</summary>
public sealed class KeyJobTests : DeskTest
{
    private string File(string name) => Path.Combine(Pc.SshFolder, name);

    /// <summary>A key file as ssh-keygen makes it, with its public half beside it.</summary>
    private PrivateKey KeyFileAt(string path, string comment, string? passphrase = null)
    {
        var key = PrivateKey.NewEd25519();
        using var typed = passphrase is null ? null : Typed(passphrase);
        using var file = KeyFile.Write(key, comment, typed);
        System.IO.File.WriteAllBytes(path, file.Bytes.ToArray());
        System.IO.File.WriteAllText(path + ".pub", key.Public.Line(comment) + "\n");
        return key;
    }

    private async Task<RealDesk> Opened()
    {
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        return desk;
    }

    [Fact]
    public async Task What_lies_on_the_PC_comes_in_with_its_servers_and_the_files_stay()
    {
        using PrivateKey home = KeyFileAt(File("id_ed25519"), "Home"), work = KeyFileAt(File("work_key"), "mira@studio", "blue kettle");
        System.IO.File.WriteAllText(File("notes.txt"), "no key");
        System.IO.File.WriteAllText(File("config"), "Host nas\n  HostName 192.168.1.20\n  User mira\n  IdentityFile ~/.ssh/id_ed25519\nHost build\n  HostName build.example\n  Port 2222\n  User deploy\n  IdentityFile ~/.ssh/work_key\n  ProxyJump nas\n  ProxyCommand evil.exe\nHost *\n  Compression yes\n");
        var before = Directory.GetFiles(Pc.SshFolder).ToDictionary(path => path, System.IO.File.ReadAllBytes);
        var desk = await Opened();
        var found = (await desk.Look(null)).ToDictionary(thing => thing.Name);
        Assert.Equal(["Home", "build", "nas", "work_key"], found.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((FoundState.New, true, "id_ed25519, Ed25519"), (found["Home"].State, found["Home"].IsOpen, found["Home"].Detail));
        Assert.Equal((FoundState.NeedsPassphrase, false), (found["work_key"].State, found["work_key"].IsOpen));
        Assert.Equal("mira@192.168.1.20, with the key Home", found["nas"].Detail);
        Assert.Contains("start programs", found["build"].Detail, StringComparison.Ordinal);
        string[] all = [.. found.Values.Select(thing => thing.Id)];

        // A wrong passphrase names its key, and nothing came in.
        Assert.Equal(found["work_key"].Id, await desk.TakeIn(all, new Dictionary<string, Secret> { [found["work_key"].Id] = Typed("red kettle") }));
        Assert.Empty(desk.Now.Keys);
        Assert.Null(await desk.TakeIn(all, new Dictionary<string, Secret> { [found["work_key"].Id] = Typed("blue kettle") }));

        var keys = desk.Now.Keys.ToDictionary(key => key.Name);
        Assert.Equal((Protection.None, File("id_ed25519")), (keys["Home"].Protection, keys["Home"].LiesAt));
        Assert.Equal((Protection.Kept, home.Public.Fingerprint != work.Public.Fingerprint), (keys["work_key"].Protection, true));
        Assert.Equal((home.Public.Fingerprint, work.Public.Fingerprint), (keys["Home"].Fingerprint, keys["work_key"].Fingerprint));
        var build = desk.Now.Places.First(place => place.Name == "build");
        Assert.Equal(("deploy@build.example", 2222, "work_key", "nas", PlaceState.NotTried), (build.Who, build.Port, build.Key, build.Through, build.State));
        Assert.All(before, file => Assert.Equal(file.Value, System.IO.File.ReadAllBytes(file.Key)));

        // The second time everything is known.
        Assert.All(await desk.Look(null), thing => Assert.Equal(FoundState.Known, thing.State));
        // Somebody chose a file that is no key, and the public half of one that is here. Each gets its word.
        var chosen = await desk.Look([File("notes.txt"), File("work_key.pub")]);
        Assert.Equal([("Not a key", FoundState.NotAKey), ("In your vault already, as work_key", FoundState.Known)], chosen.Select(thing => (thing.Detail, thing.State)).OrderByDescending(thing => thing.Detail));
    }

    /// <summary>Keys collect in the folders of old PCs, some of them twice, between other files.</summary>
    [Fact]
    public async Task Every_key_in_a_folder_and_inside_it_is_found_and_nothing_enters_before_a_yes()
    {
        string root = Directory.CreateDirectory(File("Old PC")).FullName, deep = Directory.CreateDirectory(Path.Combine(root, "2019", "laptop")).FullName;
        using PrivateKey first = KeyFileAt(Path.Combine(root, "id_ed25519"), "Home"), second = KeyFileAt(Path.Combine(deep, "id_ed25519"), "Studio", "blue kettle"), outside = KeyFileAt(File("outside"), "Outside");
        System.IO.File.Copy(Path.Combine(root, "id_ed25519"), Path.Combine(deep, "copy"));
        System.IO.File.WriteAllText(Path.Combine(deep, "notes.txt"), "no key");
        // A configuration in such a folder is no reason to take its servers along.
        System.IO.File.WriteAllText(Path.Combine(root, "config"), "Host nas\n  HostName 192.168.1.20\n");
        // A link leads back to the start, and another one out of the folder.
        Directory.CreateSymbolicLink(Path.Combine(deep, "again"), root);
        Directory.CreateSymbolicLink(Path.Combine(deep, "away"), Pc.SshFolder);
        var desk = await Opened();
        var found = await desk.LookInside(root);
        Assert.Equal(["Home", "Studio"], found.Where(thing => thing.State is FoundState.New or FoundState.NeedsPassphrase).Select(thing => thing.Name).Order());
        Assert.Equal([(Path.Combine("2019", "laptop", "copy"), "The same file as id_ed25519")], found.Where(thing => thing.State == FoundState.Known).Select(thing => (thing.Name, thing.Detail)));
        Assert.Equal([Path.Combine("2019", "laptop", "notes.txt"), "config"], found.Where(thing => thing.State == FoundState.NotAKey).Select(thing => thing.Name).Order(StringComparer.Ordinal));
        Assert.StartsWith(Path.Combine("2019", "laptop", "id_ed25519"), found.First(thing => thing.Name == "Studio").Detail, StringComparison.Ordinal);
        Assert.Empty(desk.Now.Keys);
        Assert.Null(await desk.TakeIn([.. found.Where(thing => thing.State == FoundState.New).Select(thing => thing.Id)], new Dictionary<string, Secret>()));
        Assert.Equal("Home", Assert.Single(desk.Now.Keys).Name);
        // The second time the one that is in the vault says so.
        Assert.Contains(await desk.LookInside(root), thing => thing.Name == "id_ed25519" && thing.State == FoundState.Known);
        await Refused(() => desk.LookInside(File("nowhere")));
        // Many other files don't fill the list.
        for (int number = 0; number < 250; number++) System.IO.File.WriteAllText(Path.Combine(root, FormattableString.Invariant($"{number}.txt")), "x");
        Assert.Equal(252, (await desk.LookInside(root)).Where(thing => thing.State == FoundState.NotAKey).Sum(thing => thing.Files));
    }

    /// <summary>After a new Windows the old settings lie in a copy, in a folder with any name.</summary>
    [Fact]
    public async Task An_old_configuration_brings_its_servers_and_the_keys_beside_it()
    {
        string old = Path.Combine(Folder, "from the old PC"), whole = Path.Combine(Folder, "backup", ".ssh");
        foreach (string folder in new[] { old, whole }) Directory.CreateDirectory(folder);
        using PrivateKey home = KeyFileAt(Path.Combine(old, "id_ed25519"), "Home"), work = KeyFileAt(Path.Combine(old, "work_key"), "Work"), host = PrivateKey.NewEd25519();
        // A key with the same name lies on this PC, and it is another one.
        using PrivateKey here = KeyFileAt(File("work_key"), "Here"), alone = KeyFileAt(Path.Combine(old, "alone"), "Alone"), second = KeyFileAt(Path.Combine(whole, "shop_key"), "Shop");
        System.IO.File.Delete(Path.Combine(old, "alone"));
        System.IO.File.WriteAllText(File("config"), "Host here\n  HostName here.example\n  User mira\n");
        System.IO.File.WriteAllText(Path.Combine(old, "config"), $"Host nas\n  HostName 192.168.1.20\n  User mira\n  IdentityFile ~/.ssh/id_ed25519\nHost build\n  HostName build.example\n  User deploy\n  IdentityFile {File("work_key")}\n");
        System.IO.File.WriteAllText(Path.Combine(old, "known_hosts"), $"192.168.1.20 {host.Public.Line()}\n");
        System.IO.File.WriteAllText(Path.Combine(whole, "config"), "Host shop\n  HostName shop.example\n  User mira\n  IdentityFile ~/.ssh/shop_key\n");
        var desk = await Opened();
        var found = (await desk.Look([old])).ToDictionary(thing => thing.Name);
        Assert.Equal(["Home", "Work", "build", "nas"], found.Keys.Select(name => name == "work_key" ? "Work" : name).Order(StringComparer.Ordinal));
        Assert.All(found.Values, thing => Assert.Equal(FoundState.New, thing.State));
        Assert.Null(await desk.TakeIn([.. found.Values.Select(thing => thing.Id)], new Dictionary<string, Secret>()));
        var places = desk.Now.Places.ToDictionary(place => place.Name);
        string Fingerprint(string place) => desk.Now.Keys.First(key => key.Name == places[place].Key).Fingerprint;
        Assert.Equal((home.Public.Fingerprint, work.Public.Fingerprint), (Fingerprint("nas"), Fingerprint("build")));
        Assert.Equal(host.Public.Fingerprint, places["nas"].Trusted?.Key.Value);
        Assert.Null(places["build"].Trusted);

        // The configuration itself, and the folder above it, mean the same.
        foreach (string chosen in new[] { Path.Combine(whole, "config"), Path.GetDirectoryName(whole)! })
            Assert.Equal([("shop", true), ("shop_key", false)], (await desk.Look([chosen])).Select(thing => (thing.Name, thing.IsServer)).Order());
        System.IO.File.WriteAllText(Path.Combine(whole, "config"), "# nothing\n");
        System.IO.File.Delete(Path.Combine(whole, "shop_key"));
        var nothing = Assert.Single(await desk.Look([whole]));
        Assert.Equal((FoundState.NotAKey, "There is no key and no server in this folder"), (nothing.State, nothing.Detail));
    }

    [Fact]
    public async Task A_public_half_alone_is_kept_and_never_counts_as_the_key()
    {
        using var key = KeyFileAt(File("studio"), "mira@studio");
        string away = Directory.CreateDirectory(Path.Combine(Folder, "away")).FullName;
        System.IO.File.Move(File("studio"), Path.Combine(away, "studio"));
        var desk = await Opened();
        // In the usual folder it lies there for a reason that nobody told us. Only somebody who chooses it means it.
        Assert.Empty(await desk.Look(null));
        var found = Assert.Single(await desk.Look([File("studio.pub")]));
        Assert.Equal((FoundState.New, true, false), (found.State, found.IsHalf, found.IsOpen));
        Assert.Contains("opens nothing", found.Detail, StringComparison.Ordinal);
        Assert.Null(await desk.TakeIn([found.Id], new Dictionary<string, Secret>()));
        var half = Assert.Single(desk.Now.Keys);
        Assert.Equal((true, key.Public.Fingerprint, "mira@studio", Protection.None), (half.IsPublicOnly, half.Fingerprint, half.Comment, half.Protection));
        Assert.Empty(desk.Now.Usable);
        Assert.Equal([("studio.pub", (KeyFormat?)null)], half.Files.Select(file => (file.Name, file.Format)));
        Assert.Equal(key.Public.Line("mira@studio"), desk.PublicLine("studio"));
        Assert.Equal(FoundState.Known, Assert.Single(await desk.Look([File("studio.pub")])).State);

        // The private file is still the only one. Nothing may say that the vault has it, or somebody deletes it.
        var place = new FilePlace(Folder: away);
        var there = Assert.Single((await desk.LookAt(place)).Files);
        Assert.Equal("", there.InVault);
        Assert.Equal("", (await desk.WhoUses(there)).InVault);
        // It can't become a file with a private key, and it proves nothing.
        await Refused(() => desk.WriteFiles(half, new(away), null, Typed()));
        await Refused(() => desk.Try(half, null));

        // The private half comes later. The entry and its name stay, and now it is a key.
        desk.Change(half with { Name = "Studio PC" });
        var whole = Assert.Single(await desk.Look([Path.Combine(away, "studio")]));
        Assert.Equal(("Studio PC", FoundState.New), (whole.Name, whole.State));
        Assert.Contains("public half already", whole.Detail, StringComparison.Ordinal);
        Assert.Null(await desk.TakeIn([whole.Id], new Dictionary<string, Secret>()));
        var now = Assert.Single(desk.Now.Usable);
        Assert.Equal((half.Id, "Studio PC", false), (now.Id, now.Name, now.IsPublicOnly));
        Assert.Equal("Studio PC", Assert.Single((await desk.LookAt(place)).Files).InVault);
        Assert.True(await desk.Try(now, null));
    }

    [Fact]
    public async Task Both_halves_chosen_together_are_one_key()
    {
        using PrivateKey one = KeyFileAt(File("one"), "one"), two = KeyFileAt(File("two"), "two");
        System.IO.File.Delete(File("two"));
        var desk = await Opened();
        var found = await desk.Look([File("one"), File("one.pub"), File("two.pub")]);
        Assert.Equal([("one", false), ("two", true)], found.Select(thing => (thing.Name, thing.IsHalf)));
        Assert.Null(await desk.TakeIn([.. found.Select(thing => thing.Id)], new Dictionary<string, Secret>()));
        Assert.Equal([("one", false), ("two", true)], desk.Now.Keys.Select(key => (key.Name, key.IsPublicOnly)));
        // A folder with halves is no folder without keys.
        Assert.All(await desk.Look([Pc.SshFolder]), thing => Assert.Equal(FoundState.Known, thing.State));
    }

    /// <summary>Three files of one key, from three folders, with two passphrases. None makes a second key, and none is lost.</summary>
    [Fact]
    public async Task Several_files_of_one_key_are_all_kept_and_each_comes_back_as_it_was()
    {
        using var key = KeyFileAt(File("work_key"), "work");
        string old = Directory.CreateDirectory(Path.Combine(Folder, "old")).FullName, to = Directory.CreateDirectory(Path.Combine(Folder, "out")).FullName;
        string closed = Path.Combine(old, "work_key"), putty = Path.Combine(old, "work.ppk"), twin = Path.Combine(old, "twin");
        using (Secret blue = Typed("blue kettle"), red = Typed("red kettle"))
        {
            using (var file = KeyFile.Write(key, "work", blue)) System.IO.File.WriteAllBytes(closed, file.Bytes.ToArray());
            using (var file = KeyFile.WritePutty(key, "work", red)) System.IO.File.WriteAllBytes(putty, file.Bytes.ToArray());
        }
        System.IO.File.Copy(File("work_key"), twin);
        var desk = await Opened();
        // Two in one look, the third one later. The same content twice is one file.
        var found = await desk.Look([File("work_key"), closed, twin]);
        Assert.Equal([FoundState.New, FoundState.NeedsPassphrase, FoundState.Known], found.Select(thing => thing.State));
        Assert.EndsWith("Another file of the key work_key", found[1].Detail, StringComparison.Ordinal);
        Assert.Null(await desk.TakeIn([found[0].Id, found[1].Id], new Dictionary<string, Secret> { [found[1].Id] = Typed("blue kettle") }));
        found = await desk.Look([old]);
        Assert.Equal(["twin", "work_key"], found.Where(thing => thing.State == FoundState.Known).Select(thing => thing.Name).Order());
        var more = found.Single(thing => thing.State == FoundState.NeedsPassphrase);
        Assert.Equal(more.Id, await desk.TakeIn([more.Id], new Dictionary<string, Secret> { [more.Id] = Typed("blue kettle") }));
        Assert.Null(await desk.TakeIn([more.Id], new Dictionary<string, Secret> { [more.Id] = Typed("red kettle") }));
        var now = Assert.Single(desk.Now.Keys);
        var files = now.Files.Where(file => file.Format is not null).ToArray();
        Assert.Equal([("work_key", Pc.SshFolder, Protection.None), ("work_key", old, Protection.Kept), ("work.ppk", old, Protection.Kept)], files.Select(file => (file.Name, file.Folder, file.Protection)));
        Assert.Equal(Protection.None, now.Protection);

        // After a new start as well, each gives the same bytes and its own passphrase.
        await desk.DisposeAsync();
        desk = Start();
        Assert.True(await desk.Open(Typed()));
        Assert.True(await desk.Try(desk.Now.Keys[0], null));
        Assert.Equal(["a", "a.pub"], (await desk.WriteFiles(now, new(to, Name: "a") { File = files[1].Id }, null, Typed()))!.Value.Order());
        Assert.Equal(["work.ppk"], (await desk.WriteFiles(now, new(to, WithHalf: false) { File = files[2].Id }, null, Typed()))!.Value);
        Assert.Equal(System.IO.File.ReadAllBytes(closed), System.IO.File.ReadAllBytes(Path.Combine(to, "a")));
        Assert.Equal(System.IO.File.ReadAllBytes(putty), System.IO.File.ReadAllBytes(Path.Combine(to, "work.ppk")));
        Assert.Null(await desk.WriteFiles(now, new(to) { File = files[2].Id }, null, Typed("wrong password here")));
        using (var kept = await desk.ReadPassphrase(now.Id, Typed(), files[2].Id)) Assert.True(kept!.Bytes.SequenceEqual("red kettle"u8));
        var back = desk.ForgetPassphrase(now.Id, files[2].Id);
        Assert.Equal([Protection.None, Protection.Kept, Protection.Asked], desk.Now.Keys[0].Files.Where(file => file.Format is not null).Select(file => file.Protection));
        back();
        using (var kept = await desk.ReadPassphrase(now.Id, Typed(), files[2].Id)) Assert.NotNull(kept);
        desk.Remove(now.Id)();
        Assert.Equal(4, desk.Now.Keys[0].Files.Length);
        await Refused(() => desk.WriteFiles(now, new(to) { File = "gone" }, null, Typed()));
    }

    [Fact]
    public async Task The_comment_changes_only_the_public_half()
    {
        using var key = KeyFileAt(File("work_key"), "old words");
        byte[] original = System.IO.File.ReadAllBytes(File("work_key"));
        var desk = await Opened();
        var found = await desk.Look([File("work_key")]);
        Assert.Null(await desk.TakeIn([found[0].Id], new Dictionary<string, Secret>()));
        var shown = desk.Now.Keys[0];
        Assert.Equal([("work_key", (KeyFormat?)KeyFormat.OpenSsh, (long)original.Length), ("work_key.pub", null, key.Public.Line("old words").Length + 1)], shown.Files.Select(file => (file.Name, file.Format, file.Size)));
        desk.Change(shown with { Comment = "mira at the studio" });
        Assert.Equal(key.Public.Line("mira at the studio"), desk.PublicLine("work_key"));
        string to = Directory.CreateDirectory(Path.Combine(Folder, "out")).FullName;
        Assert.NotNull(await desk.WriteFiles(desk.Now.Keys[0], new(to), null, Typed()));
        Assert.Equal(key.Public.Line("mira at the studio") + "\n", System.IO.File.ReadAllText(Path.Combine(to, "work_key.pub")));
        Assert.Equal(original, System.IO.File.ReadAllBytes(Path.Combine(to, "work_key")));
        // A second line would be a second key for whoever reads the file.
        Refused(() => desk.Change(desk.Now.Keys[0] with { Comment = "one\nssh-ed25519 AAAA two" }));
        Refused(() => desk.Change(desk.Now.Keys[0] with { Comment = new string('a', 201) }));
        Assert.Equal("mira at the studio", desk.Now.Keys[0].Comment);
        // A new key gets its comment at once, also inside its private file.
        var made = await desk.MakeKey("Client", KeyKind.Usual, null, "for the client");
        Assert.EndsWith(" for the client", desk.PublicLine("Client"), StringComparison.Ordinal);
        Assert.Equal("for the client", made.Comment);
    }

    [Fact]
    public async Task A_file_gets_the_name_and_the_half_that_somebody_wants()
    {
        var desk = await Opened();
        var key = await desk.MakeKey("Home", KeyKind.Usual, null);
        string to = Directory.CreateDirectory(Path.Combine(Folder, "out")).FullName;
        Assert.Equal(["mine"], (await desk.WriteFiles(key, new(to, Name: "mine", WithHalf: false), null, Typed()))!.Value);
        Assert.Equal(["other", "other.pub"], (await desk.WriteFiles(key, new(to, Name: "other"), null, Typed()))!.Value.Order());
        Assert.Equal(["for-putty.ppk"], (await desk.WriteFiles(key, new(to, KeyForm.Putty, "for-putty"), null, Typed()))!.Value);
        // The public half is no secret, so nobody asks for the password. Everything else needs it.
        Assert.Equal(["half.pub"], (await desk.WriteFiles(key, new(to, KeyForm.Half, "half"), null, null))!.Value);
        Assert.Equal(desk.PublicLine("Home") + "\n", System.IO.File.ReadAllText(Path.Combine(to, "half.pub")));
        Assert.Null(await desk.WriteFiles(key, new(to, Name: "never"), null, null));
        Assert.Null(await desk.WriteFiles(key, new(to, KeyForm.Putty, "never"), null, null));
        // A name is a name and never a way out of the folder.
        foreach (string bad in new[] { "../away", "config", "a/b", "half.pub", "authorized_keys" }) await Refused(() => desk.WriteFiles(key, new(to, Name: bad), null, Typed()));
        await Refused(() => desk.WriteFiles(key, new(to, KeyForm.Half, "../away"), null, null));
        Assert.Equal(["for-putty.ppk", "half.pub", "mine", "other", "other.pub"], Directory.GetFiles(to).Select(Path.GetFileName).Order());
        Assert.False(System.IO.File.Exists(Path.Combine(Folder, "away")));
    }

    [Fact]
    public async Task A_key_is_proved_and_one_whose_halves_differ_is_not()
    {
        using PrivateKey work = KeyFileAt(File("work"), "work", "blue kettle"), one = KeyFileAt(File("one"), "one", "blue kettle"), other = KeyFileAt(File("other"), "other");
        // One file says that it has the public half of another key. Without its passphrase nobody can know.
        var desk = await Opened();
        var found = (await desk.Look([File("work")]))[0];
        Assert.Null(await desk.TakeIn([found.Id], new Dictionary<string, Secret>()));
        var asked = desk.Now.Keys[0];
        Assert.Equal(Protection.Asked, asked.Protection);
        Assert.False(await desk.Try(asked, null));
        Assert.False(await desk.Try(asked, Typed("red kettle")));
        Assert.True(await desk.Try(asked, Typed("blue kettle")));
        // The proof keeps nothing.
        Assert.Equal(Protection.Asked, desk.Now.Keys[0].Protection);
        System.IO.File.WriteAllBytes(File("false"), Swapped(System.IO.File.ReadAllBytes(File("one")), one.Public, other.Public));
        found = (await desk.Look([File("false")]))[0];
        Assert.Null(await desk.TakeIn([found.Id], new Dictionary<string, Secret>()));
        var wrong = desk.Now.Keys.First(key => key.Name == "false");
        Assert.Equal(other.Public.Fingerprint, wrong.Fingerprint);
        await Refused(() => desk.Try(wrong, Typed("blue kettle")));
    }

    /// <summary>The file of one key with the public half of another one, as somebody would make it who wants to be believed.</summary>
    private static byte[] Swapped(byte[] file, PublicKey its, PublicKey another)
    {
        string[] lines = System.Text.Encoding.ASCII.GetString(file).Trim().Split('\n');
        byte[] inside = Convert.FromBase64String(string.Concat(lines[1..^1])), from = Convert.FromBase64String(its.Base64), to = Convert.FromBase64String(another.Base64);
        int at = inside.AsSpan().IndexOf(from);
        Assert.True(at > 0 && from.Length == to.Length);
        to.CopyTo(inside, at);
        return System.Text.Encoding.ASCII.GetBytes($"{lines[0]}\n{string.Join('\n', Convert.ToBase64String(inside).Chunk(70).Select(part => new string(part)))}\n{lines[^1]}\n");
    }

    [Fact]
    public async Task A_key_leaves_the_vault_only_with_the_password_and_comes_out_as_it_came_in()
    {
        using var key = KeyFileAt(File("work_key"), "Work", "blue kettle");
        byte[] original = System.IO.File.ReadAllBytes(File("work_key"));
        var desk = await Opened();
        var found = await desk.Look([File("work_key")]);
        Assert.Null(await desk.TakeIn([found[0].Id], new Dictionary<string, Secret> { [found[0].Id] = Typed("blue kettle") }));
        var shown = desk.Now.Keys[0];
        string to = Directory.CreateDirectory(Path.Combine(Folder, "out")).FullName;
        Assert.Null(await desk.WriteFiles(shown, new(to), null, Typed("wrong password here")));
        Assert.Empty(Directory.GetFiles(to));
        Assert.Equal(["work_key", "work_key.pub"], (await desk.WriteFiles(shown, new(to), null, Typed()))!.Value.Order());
        Assert.Equal(original, System.IO.File.ReadAllBytes(Path.Combine(to, "work_key")));
        // The same file again is no harm. Another one with this name stays.
        Assert.NotNull(await desk.WriteFiles(shown, new(to), null, Typed()));
        System.IO.File.WriteAllText(Path.Combine(to, "work_key"), "another file");
        Assert.Contains("never replace a file", await Refused(() => desk.WriteFiles(shown, new(to), null, Typed())), StringComparison.Ordinal);
        Assert.Equal("another file", System.IO.File.ReadAllText(Path.Combine(to, "work_key")));
        Assert.Equal(["work_key.ppk"], (await desk.WriteFiles(shown, new(to, KeyForm.Putty), null, Typed()))!.Value);

        Assert.Null(await desk.ReadPassphrase(shown.Id, Typed("wrong password here")));
        using (var kept = await desk.ReadPassphrase(shown.Id, Typed())) Assert.True(kept!.Bytes.SequenceEqual("blue kettle"u8));
        // Forgotten, taken back, and forgotten for good once the vault was locked.
        desk.ForgetPassphrase(shown.Id)();
        Assert.Equal(Protection.Kept, desk.Now.Keys[0].Protection);
        var back = desk.ForgetPassphrase(shown.Id);
        Assert.Equal(Protection.Asked, desk.Now.Keys[0].Protection);
        Assert.Empty(desk.Now.Vault!.KeptPassphrases);
        desk.Lock();
        Assert.True(await desk.Open(Typed()));
        Assert.Contains("locked since then", Refused(back), StringComparison.Ordinal);
        Assert.Equal(Protection.Asked, desk.Now.Keys[0].Protection);
        await Refused(() => desk.ReadPassphrase(shown.Id, Typed()));
    }

    [Fact]
    public async Task A_key_is_made_named_and_removed_and_comes_back()
    {
        var desk = await Opened();
        var made = await desk.MakeKey("Home", KeyKind.Usual, null);
        Assert.Contains("Another key has the name Home", await Refused(() => desk.MakeKey("home", KeyKind.Usual, null)), StringComparison.Ordinal);
        var old = await desk.MakeKey("Router", KeyKind.Rsa, Typed("blue kettle"));
        Assert.Equal(("RSA 4096", Protection.Kept), (old.Kind, old.Protection));
        Assert.Contains("Another key", Refused(() => desk.Change(old with { Name = "Home" })), StringComparison.Ordinal);
        desk.Change(made with { Name = "House", AsksEachTime = true });
        Assert.Equal(("House", true), (desk.Now.Keys[0].Name, desk.Now.Keys[0].AsksEachTime));
        Assert.StartsWith("ssh-ed25519 AAAA", desk.PublicLine("House"), StringComparison.Ordinal);

        var back = desk.Remove(made.Id);
        Assert.Equal(["Router"], desk.Now.Keys.Select(key => key.Name));
        back();
        Assert.Equal(["House", "Router"], desk.Now.Keys.Select(key => key.Name));
        var late = desk.Remove(made.Id);
        desk.Lock();
        Assert.True(await desk.Open(Typed()));
        Assert.Contains("Bring something back", Refused(late), StringComparison.Ordinal);
        Assert.Equal(["Router"], desk.Now.Keys.Select(key => key.Name));
    }

    [Fact]
    public async Task The_file_of_a_key_goes_only_when_a_backup_has_the_key()
    {
        using var key = KeyFileAt(File("id_ed25519"), "Home");
        var desk = await Opened();
        var found = await desk.Look([File("id_ed25519")]);
        Assert.Null(await desk.TakeIn([found[0].Id], new Dictionary<string, Secret>()));
        var shown = desk.Now.Keys[0];
        Assert.False(shown.IsInBackup);
        Assert.Contains("Nothing was deleted", await Refused(() => desk.PutAway(shown)), StringComparison.Ordinal);
        string stick = Directory.CreateDirectory(Pc.Stick).FullName;
        await desk.BackUp(stick, false);
        Assert.True(desk.Now.Keys[0].IsInBackup);
        // Somebody put another file in its place meanwhile.
        byte[] ours = System.IO.File.ReadAllBytes(File("id_ed25519"));
        System.IO.File.WriteAllText(File("id_ed25519"), "something else");
        await desk.PutAway(desk.Now.Keys[0]);
        Assert.Equal("something else", System.IO.File.ReadAllText(File("id_ed25519")));
        System.IO.File.WriteAllBytes(File("id_ed25519"), ours);
        Assert.Equal(FoundState.Known, (await desk.Look([File("id_ed25519")]))[0].State);
        await desk.PutAway(desk.Now.Keys[0]);
        Assert.False(System.IO.File.Exists(File("id_ed25519")));
        Assert.True(System.IO.File.Exists(File("id_ed25519.pub")));
        Assert.Equal("", desk.Now.Keys[0].LiesAt);
    }
}
