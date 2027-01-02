using System.Diagnostics;
using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

/// <summary>Key files outside the vault, in a folder that this account reaches itself and in a login of a Linux. Both have to say the same about the same files, so most tests ask both.</summary>
public sealed class FileKeyTests : Samples
{
    private const string Pass = "copper lantern", Ana = "/home/ana";
    private readonly PrivateKey own = PrivateKey.NewEd25519(), other = PrivateKey.NewEd25519();
    private string Home => File("home of Ana's");
    private string Ssh => Path.Combine(Home, ".ssh");
    private string Tools => File("tools");
    private string At(string name) => Path.Combine(Ssh, name);

    public FileKeyTests()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The scripts run in Linux.");
        Directory.CreateDirectory(Tools);
        Directory.CreateDirectory(Ssh);
        if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(Ssh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    protected override void End() { own.Dispose(); other.Dispose(); }

    private static void Rights(string path, int mode) { if (!OperatingSystem.IsWindows()) IO.SetUnixFileMode(path, (UnixFileMode)mode); }
    private static int Rights(string path) => OperatingSystem.IsWindows() ? 0 : (int)IO.GetUnixFileMode(path);
    private const int Mine = 0b110_000_000, Everyone = 0b110_100_100;

    private byte[] Save(string name, PrivateKey? key = null, string passphrase = "", string comment = "ana@pc", bool half = true)
    {
        key ??= own;
        using var phrase = Password(passphrase);
        using var file = KeyFile.Write(key, comment, phrase, 4);
        IO.WriteAllBytes(At(name), file.Bytes.ToArray());
        Rights(At(name), Mine);
        if (half) IO.WriteAllText(At(name) + ".pub", key.Public.Line(comment) + "\n");
        return file.Bytes.ToArray();
    }

    private void Tool(string name, string does)
    {
        IO.WriteAllText(Path.Combine(Tools, name), "#!/bin/sh\n" + does + "\n");
        Rights(Path.Combine(Tools, name), 0b111_000_000);
    }

    /// <summary>What a program says, and whether it was content.</summary>
    private (int Code, byte[] Said) Run(string program, ReadOnlySpan<byte> input, params string[] words)
    {
        var start = new ProcessStartInfo(program, words) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Folder };
        (start.Environment["HOME"], start.Environment["PATH"]) = (Home, Tools + ":/usr/bin:/bin");
        using var run = Process.Start(start)!;
        var wrong = run.StandardError.ReadToEndAsync();
        run.StandardInput.BaseStream.Write(input);
        run.StandardInput.Close();
        using var said = new MemoryStream();
        run.StandardOutput.BaseStream.CopyTo(said);
        run.WaitForExit();
        if (program == "/bin/sh") Assert.Equal("", wrong.GetAwaiter().GetResult());
        return (run.ExitCode, said.ToArray());
    }

    private string There(string script)
    {
        var (code, said) = Run("/bin/sh", Encoding.UTF8.GetBytes(script));
        Assert.Equal(0, code);
        return Encoding.UTF8.GetString(said);
    }

    private KeysThere LookThere() => LinuxKeys.Read(There(LinuxKeys.Look()));
    private KeyThere One(string name) => LookThere().Keys.Single(key => key.Name == name);
    private bool Do(string script) => LinuxKeys.Confirm(There(script), "a key");
    private bool SshReads(string name, string passphrase = "") => Run("ssh-keygen", default, "-y", "-P", passphrase, "-f", At(name)).Code == 0;

    // ---- Looking

    [Fact]
    public void A_folder_and_a_Linux_say_the_same_about_the_same_files()
    {
        using PrivateKey rsa = Made.Rsa(3072), ecdsa = PrivateKey.NewEcdsa();
        Save("plain");
        Save("locked", passphrase: Pass);
        Save("id_rsa", rsa, Pass, "");
        Save("my key with 'signs' ö", ecdsa);
        Save("alone", half: false);
        Save("wrong half");
        IO.WriteAllText(At("wrong half.pub"), other.Public.Line("other") + "\n");
        Save("open");
        Rights(At("open"), Everyone);
        IO.WriteAllBytes(At("windows"), [.. Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Save("windows")).Replace("\n", "\r\n", StringComparison.Ordinal))]);
        IO.WriteAllBytes(At("cut"), Save("cut")[..^1]);
        IO.WriteAllBytes(At("notepad"), [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(Save("notepad")))]);
        using (var phrase = Password(Pass)) using (var putty = KeyFile.WritePutty(own, "from putty", phrase)) IO.WriteAllBytes(At("mine.ppk"), putty.Bytes.ToArray());
        Rights(At("mine.ppk"), Mine);
        IO.WriteAllText(At("config"), "Host a\n");
        IO.WriteAllText(At("known_hosts"), "a ssh-ed25519 AAAA\n");
        IO.CreateSymbolicLink(At("link"), At("plain"));
        // Files of the older kind, as ssh-keygen and openssl write them.
        Assert.Equal(0, Run("ssh-keygen", default, "-q", "-m", "PEM", "-t", "rsa", "-b", "2048", "-N", "", "-C", "old", "-f", At("old")).Code);
        Assert.Equal(0, Run("ssh-keygen", default, "-q", "-m", "PEM", "-t", "rsa", "-b", "2048", "-N", Pass, "-C", "old", "-f", At("old locked")).Code);
        Assert.Equal(0, Run("ssh-keygen", default, "-q", "-m", "PKCS8", "-t", "ecdsa", "-N", Pass, "-C", "", "-f", At("old eight")).Code);
        IO.Copy(At("old locked"), At("old alone"));

        KeysThere here = KeyFolder.Look(Ssh), there = LookThere();
        Assert.Empty(here.LeftOut);
        Assert.Empty(there.LeftOut);
        Assert.Equal(16, here.Keys.Count);
        // Only a Linux has an agent that keeps a key open.
        Assert.All(there.Keys, key => Assert.Equal(new KeyOpen(false), key.Open));
        // The comment of an unlocked file comes from ssh-keygen in a Linux, which leaves an empty one out.
        Assert.Equal(here.Keys.OrderBy(key => key.Name, StringComparer.Ordinal), there.Keys.Select(key => key with { Open = null }).OrderBy(key => key.Name, StringComparer.Ordinal));

        var by = here.Keys.ToDictionary(key => key.Name);
        Assert.Equal((KeyFormat.OpenSsh, false, own.Public, PublicHalf.Fits, "ana@pc"), (by["plain"].Format, by["plain"].IsEncrypted, by["plain"].Public, by["plain"].Half, by["plain"].Comment));
        Assert.Equal((true, "ana@pc"), (by["locked"].IsEncrypted, by["locked"].Comment));
        Assert.Equal(PublicHalf.Missing, by["alone"].Half);
        Assert.Equal((PublicHalf.OfAnotherKey, own.Public), (by["wrong half"].Half, by["wrong half"].Public));
        Assert.Equal((PublicHalf.NotProven, true), (by["old locked"].Half, by["old locked"].Public is not null));
        Assert.Equal((PublicHalf.Missing, (PublicKey?)null), (by["old alone"].Half, by["old alone"].Public));
        Assert.Equal((KeyFormat.Putty, true, "from putty"), (by["mine.ppk"].Format, by["mine.ppk"].IsEncrypted, by["mine.ppk"].Comment));
        Assert.Equal(["cut", "notepad", "windows"], here.Keys.Where(key => key.HasBadLines).Select(key => key.Name).Order());
        Assert.Equal(["open"], here.Keys.Where(key => key.IsOpenToOthers).Select(key => key.Name));
        Assert.True(by["link"].IsALink && !by["link"].CanBeRepaired);
        // What we call bad is what ssh refuses.
        foreach (string name in new[] { "plain", "old", "alone" }) Assert.True(SshReads(name), name);
        foreach (string name in new[] { "cut", "notepad", "windows", "open" }) Assert.False(SshReads(name), name);
    }

    [Fact]
    public void Looking_into_a_Linux_brings_no_private_key_out()
    {
        using var rsa = Made.Rsa(3072);
        Save("plain");
        Save("locked", passphrase: Pass);
        Save("rsa", rsa);
        Assert.Equal(0, Run("ssh-keygen", default, "-q", "-m", "PEM", "-t", "rsa", "-b", "2048", "-N", "", "-f", At("old")).Code);
        using (var putty = KeyFile.WritePutty(own, "p", null)) IO.WriteAllBytes(At("mine.ppk"), putty.Bytes.ToArray());
        IO.WriteAllText(At("mine.ppk.pub"), own.Public.Line() + "\n");
        static byte[] Bytes(string word) { byte[] bytes = new byte[word.Length]; return Convert.TryFromBase64String(word, bytes, out int length) ? bytes[..length] : []; }
        byte[][] words = [.. There(LinuxKeys.Look()).Split('\n', ' ').Select(Bytes).Where(bytes => bytes.Length > 0)];
        // The words inside the words too: a public line and a file of PuTTY have base64 again.
        byte[] said = [.. words.SelectMany(word => word.Concat(Encoding.UTF8.GetString(word).Split('\n', ' ').SelectMany(Bytes)))];
        foreach (string name in new[] { "plain", "locked", "rsa", "old", "mine.ppk" })
        {
            byte[] all = Bytes(string.Concat(IO.ReadAllLines(At(name)).SkipWhile(line => name == "mine.ppk" && !line.StartsWith("Private-Lines", StringComparison.Ordinal)).Where(line => !line.Contains('-', StringComparison.Ordinal))));
            byte[] known = Bytes(IO.ReadAllText(At(name) + ".pub").Split(' ')[1]);
            Assert.True(all.Length > 30, name);
            // Everything that isn't the public half, piece by piece. The first pieces of an OpenSSH file name only how it is locked.
            int from = name is "old" or "mine.ppk" ? 0 : all.AsSpan().IndexOf(known) + known.Length, pieces = 0;
            for (int i = from; i + 24 <= all.Length; i++)
            {
                var piece = all.AsSpan(i, 24);
                if (known.AsSpan().IndexOf(piece) >= 0) continue;
                pieces++;
                Assert.True(said.AsSpan().IndexOf(piece) < 0, $"{name} {i}");
            }
            Assert.True(pieces > 8, name);
        }
    }

    [Fact]
    public void A_broken_file_is_named_and_the_others_are_shown()
    {
        byte[] file = Save("good");
        IO.WriteAllBytes(At("broken"), [.. file[..90], .. "\n-----END OPENSSH PRIVATE KEY-----\n"u8]);
        IO.WriteAllText(At("empty"), "");
        IO.WriteAllText(At("words"), "This is no key.\n");
        foreach (var seen in new[] { KeyFolder.Look(Ssh), LookThere() })
        {
            Assert.Equal(["good"], seen.Keys.Select(key => key.Name));
            Assert.Equal([At("broken")], seen.LeftOut.Select(left => left.Path));
        }
        // Half an answer is no answer.
        string said = There(LinuxKeys.Look());
        Assert.Equal(Reason.CannotRead, Fails(() => LinuxKeys.Read(said[..^4])));
        Assert.Equal(Reason.CannotRead, Fails(() => LinuxKeys.Read("")));
    }

    [Fact]
    public void A_login_without_the_folder_has_no_keys()
    {
        Directory.Delete(Ssh);
        Assert.Empty(LookThere().Keys);
    }

    // ---- Putting a key there

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_key_is_put_there_with_the_rights_that_ssh_wants_and_nothing_is_overwritten(bool linux)
    {
        Directory.Delete(Ssh);
        using var phrase = Password(Pass);
        using var file = KeyFile.Write(own, "ana@pc", phrase, 4);
        void Put(string name, Secret bytes, PrivateKey key)
        {
            if (linux) { using var script = LinuxKeys.Put(name, bytes, key.Public.Line("ana@pc")); var (code, said) = Run("/bin/sh", script.Bytes); Assert.Equal(0, code); LinuxKeys.Confirm(Encoding.UTF8.GetString(said), name); }
            else KeyFolder.Put(Ssh, name, bytes, key.Public.Line("ana@pc"));
        }
        Put("id of 'mine'", file, own);
        Assert.Equal(file.Bytes.ToArray(), IO.ReadAllBytes(At("id of 'mine'")));
        Assert.Equal(Mine, Rights(At("id of 'mine'")));
        Assert.Equal(own.Public.Line("ana@pc") + "\n", IO.ReadAllText(At("id of 'mine'.pub")));
        Assert.True(SshReads("id of 'mine'", Pass));
        // The same once more is no fault, and another key under this name is one.
        Put("id of 'mine'", file, own);
        using var second = KeyFile.Write(other, "", null, 4);
        Assert.Equal(Reason.AlreadyThere, Fails(() => Put("id of 'mine'", second, other)));
        Assert.Equal(file.Bytes.ToArray(), IO.ReadAllBytes(At("id of 'mine'")));
        // Also when only its public half is taken. Then no private file comes either.
        IO.WriteAllText(At("half.pub"), "something of the person\n");
        Assert.Equal(Reason.AlreadyThere, Fails(() => Put("half", second, other)));
        Assert.False(IO.Exists(At("half")));
        Assert.Equal("something of the person\n", IO.ReadAllText(At("half.pub")));
        // Names that mean something else to ssh, or are no names.
        foreach (string name in new[] { "config", "known_hosts", "authorized_keys", "a.pub", "../out", "a/b", "", "CON", "a\nb" }) Assert.Equal(Reason.NameNotAllowed, Fails(() => Put(name, file, own)));
        Assert.Equal(["half.pub", "id of 'mine'", "id of 'mine'.pub"], Directory.GetFiles(Ssh).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_for_PuTTY_comes_alone_because_it_has_both_halves(bool linux)
    {
        using var phrase = Password(Pass);
        using Secret file = KeyFile.WriteForPutty(own, "ana@pc", phrase), second = KeyFile.WriteForPutty(other, "", phrase);
        void Put(Secret bytes)
        {
            if (linux) { using var script = LinuxKeys.Put("mine.ppk", bytes, null); LinuxKeys.Confirm(Encoding.UTF8.GetString(Run("/bin/sh", script.Bytes).Said), "mine.ppk"); }
            else KeyFolder.Put(Ssh, "mine.ppk", bytes, null);
        }
        // A foreign public half beside it is not its business.
        IO.WriteAllText(At("mine.ppk.pub"), "something of the person\n");
        Put(file);
        Put(file);
        Assert.Equal(file.Bytes.ToArray(), IO.ReadAllBytes(At("mine.ppk")));
        Assert.Equal(Mine, Rights(At("mine.ppk")));
        Assert.Equal(Reason.AlreadyThere, Fails(() => Put(second)));
        Assert.Equal(file.Bytes.ToArray(), IO.ReadAllBytes(At("mine.ppk")));
        Assert.Equal("something of the person\n", IO.ReadAllText(At("mine.ppk.pub")));
        Assert.Equal(["mine.ppk", "mine.ppk.pub"], Directory.GetFiles(Ssh).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_place_that_protects_no_file_gets_a_key_only_when_the_person_says_so()
    {
        using var file = KeyFile.Write(own, "", null, 4);
        // A drive of Windows inside a Linux: chmod says yes and nothing changes.
        Tool("stat", "if [ \"$1\" = -c ] && [ \"$2\" = %a ]; then echo 777; else exec /usr/bin/stat \"$@\"; fi");
        void Put(bool even) { using var script = LinuxKeys.Put("id", file, own.Public.Line(), even); LinuxKeys.Confirm(Encoding.UTF8.GetString(Run("/bin/sh", script.Bytes).Said), "id"); }
        Assert.Equal(Reason.NoRightsThere, Fails(() => Put(false)));
        Assert.Empty(Directory.GetFiles(Ssh));
        Put(true);
        Assert.Equal(file.Bytes.ToArray(), IO.ReadAllBytes(At("id")));

        string stick = Directory.CreateDirectory(File("stick")).FullName;
        KeyFolder.WithoutRights.Value = stick;
        try
        {
            Assert.Equal(Reason.NoRightsThere, Fails(() => KeyFolder.Put(stick, "id", file, own.Public.Line())));
            Assert.Empty(Directory.GetFiles(stick));
            KeyFolder.Put(stick, "id", file, own.Public.Line(), evenOpen: true);
            Assert.Equal(file.Bytes.ToArray(), IO.ReadAllBytes(Path.Combine(stick, "id")));
            // A key out of the vault has the same rule.
            using var vault = Create(VaultPath);
            string id = AddKey(vault, "mine", file.Bytes.ToArray());
            Assert.Equal(Reason.NoRightsThere, Fails(() => KeyExport.Write(vault, vault.Find(id)!.Current.Key!, stick)));
            Assert.Equal(["id", "id.pub"], Directory.GetFiles(stick).Select(Path.GetFileName).Order());
            KeyExport.Write(vault, vault.Find(id)!.Current.Key!, stick, evenOpen: true);
            Assert.True(IO.Exists(Path.Combine(stick, "id_mine")));
        }
        finally { KeyFolder.WithoutRights.Value = null; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Where_no_file_can_be_protected_repairing_says_so_and_changes_nothing(bool linux)
    {
        byte[] bad = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Save("id", half: false)).Replace("\n", "\r\n", StringComparison.Ordinal));
        IO.WriteAllBytes(At("id"), bad);
        Rights(At("id"), Everyone);
        var key = linux ? One("id") : KeyFolder.Look(At("id")).Keys.Single();
        Assert.True(key is { IsOpenToOthers: true, HasBadLines: true, Half: PublicHalf.Missing });
        if (linux) Tool("stat", "if [ \"$1\" = -c ] && [ \"$2\" = %a ]; then echo 777; else exec /usr/bin/stat \"$@\"; fi");
        else KeyFolder.WithoutRights.Value = Ssh;
        try { Assert.Equal(Reason.NoRightsThere, Fails(() => { if (linux) Do(LinuxKeys.Repair(key)); else KeyFolder.Repair(key); })); }
        finally { KeyFolder.WithoutRights.Value = null; }
        Assert.Equal(bad, IO.ReadAllBytes(At("id")));
        Assert.Equal(["id"], Directory.GetFiles(Ssh).Select(Path.GetFileName));
    }

    [Fact]
    public void A_full_drive_in_a_Linux_leaves_nothing_behind()
    {
        using var file = KeyFile.Write(own, "", null, 4);
        // What arrives is shorter than what was sent.
        Tool("base64", "if [ \"$1\" = -d ]; then /usr/bin/base64 -d | head -c 100; else exec /usr/bin/base64 \"$@\"; fi");
        using var script = LinuxKeys.Put("id", file, own.Public.Line());
        Assert.Equal(Reason.NotTheSameAfterWriting, Fails(() => LinuxKeys.Confirm(Encoding.UTF8.GetString(Run("/bin/sh", script.Bytes).Said), "id")));
        Assert.Empty(Directory.GetFiles(Ssh));
    }

    [Fact]
    public void A_script_that_arrives_in_part_does_nothing()
    {
        using var file = KeyFile.Write(own, "", null, 4);
        using var script = LinuxKeys.Put("id", file, own.Public.Line());
        Save("old");
        var seen = One("old");
        byte[] delete = Encoding.UTF8.GetBytes(LinuxKeys.Delete(seen));
        foreach (byte[] whole in new[] { script.Bytes.ToArray(), delete })
            foreach (int part in new[] { 20, 60, 90, 97 })
                RunBroken(whole.AsSpan(0, whole.Length * part / 100));
        RunBroken(delete.AsSpan(0, delete.Length - 5));
        Assert.Equal(["old", "old.pub"], Directory.GetFiles(Ssh).Select(Path.GetFileName).Order());
    }

    private void RunBroken(ReadOnlySpan<byte> script)
    {
        var start = new ProcessStartInfo("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Folder };
        (start.Environment["HOME"], start.Environment["PATH"]) = (Home, "/usr/bin:/bin");
        using var run = Process.Start(start)!;
        run.StandardInput.BaseStream.Write(script);
        run.StandardInput.Close();
        string said = run.StandardOutput.ReadToEnd();
        run.StandardError.ReadToEnd();
        run.WaitForExit();
        Assert.Equal("", said);
    }

    // ---- Repairing

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Everything_that_ssh_refuses_is_put_right_and_the_key_stays_the_same(bool linux)
    {
        byte[] good = Save("id");
        void Repair(string name) { var key = linux ? One(name) : KeyFolder.Look(At(name)).Keys.Single(); Assert.True(key.CanBeRepaired); if (linux) Do(LinuxKeys.Repair(key)); else KeyFolder.Repair(key); Assert.False(One(name).CanBeRepaired); }

        Rights(At("id"), Everyone);
        Assert.False(SshReads("id"));
        Repair("id");
        Assert.Equal((Mine, true), (Rights(At("id")), SshReads("id")));

        foreach (byte[] bad in new byte[][] { [.. Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(good).Replace("\n", "\r\n", StringComparison.Ordinal))], good[..^1], [0xEF, 0xBB, 0xBF, .. good], [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(good))] })
        {
            IO.WriteAllBytes(At("id"), bad);
            Assert.False(SshReads("id"));
            Repair("id");
            Assert.Equal(good, IO.ReadAllBytes(At("id")));
            Assert.Equal((Mine, true), (Rights(At("id")), SshReads("id")));
        }

        IO.Delete(At("id.pub"));
        Repair("id");
        Assert.Equal(own.Public.Line("ana@pc") + "\n", IO.ReadAllText(At("id.pub")));

        // A public half of another key keeps its content, however often this happens.
        foreach (string kept in new[] { "id.pub.before", "id.pub.before-2" })
        {
            string wrong = other.Public.Line(kept) + "\n";
            IO.WriteAllText(At("id.pub"), wrong);
            Repair("id");
            Assert.Equal(wrong, IO.ReadAllText(At(kept)));
            Assert.Equal(own.Public.Line("ana@pc") + "\n", IO.ReadAllText(At("id.pub")));
        }
        Assert.Equal(["id", "id.pub", "id.pub.before", "id.pub.before-2"], Directory.GetFiles(Ssh).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_old_file_shows_its_public_half_only_to_who_opens_it(bool linux)
    {
        Assert.Equal(0, Run("ssh-keygen", default, "-q", "-m", "PEM", "-t", "rsa", "-b", "2048", "-N", Pass, "-C", "", "-f", At("old")).Code);
        string half = IO.ReadAllText(At("old.pub"));
        IO.Delete(At("old.pub"));
        var key = One("old");
        Assert.Equal(Reason.KeyNeedsPassphrase, Fails(() => { if (linux) LinuxKeys.Repair(key); else KeyFolder.Repair(key); }));
        // Taking a file out of the Linux gives exactly this file.
        using var bytes = linux ? Taken(key) : KeyFolder.Read(key);
        Assert.Equal(IO.ReadAllBytes(At("old")), bytes.Bytes.ToArray());
        using var phrase = Password(Pass);
        using var open = KeyFile.Read(bytes.Bytes)!.Open(phrase);
        if (linux) Do(LinuxKeys.Repair(key, open.Public)); else KeyFolder.Repair(key, open.Public);
        Assert.Equal(half.Trim(), IO.ReadAllText(At("old.pub")).Trim());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_a_link_leads_to_is_not_repaired(bool linux)
    {
        // The rights and the lines would change on a file that lies somewhere else and may serve somebody else.
        byte[] far = Save("far", half: false);
        Rights(At("far"), Everyone);
        IO.CreateSymbolicLink(At("link"), At("far"));
        var key = linux ? One("link") : KeyFolder.Look(At("link")).Keys.Single();
        Assert.Equal(Reason.IsALink, Fails(() => { if (linux) Do(LinuxKeys.Repair(key)); else KeyFolder.Repair(key); }));
        Assert.Equal(far, IO.ReadAllBytes(At("far")));
        Assert.Equal(Everyone, Rights(At("far")));
        Assert.Equal(["far", "link"], Directory.GetFiles(Ssh).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void A_key_file_of_another_login_is_neither_repaired_nor_deleted()
    {
        byte[] file = Save("id", half: false);
        Rights(At("id"), Everyone);
        var seen = One("id");
        Assert.True(seen is { Owner: "", CanBeRepaired: true });
        // Root reaches everything, so only the rule itself protects the file.
        Tool("stat", "case \"$*\" in \"-c %u \"*) echo 4711 ;; \"-L -c %a %u %U \"*) echo 644 4711 ben ;; *) exec /usr/bin/stat \"$@\" ;; esac");
        Assert.True(One("id") is { Owner: "ben", IsOpenToOthers: true, CanBeRepaired: false });
        Assert.Equal(Reason.BelongsToOther, Fails(() => Do(LinuxKeys.Repair(seen))));
        Assert.Equal(Reason.BelongsToOther, Fails(() => Do(LinuxKeys.Delete(seen))));
        Assert.Equal(file, IO.ReadAllBytes(At("id")));
        Assert.Equal(Everyone, Rights(At("id")));
        Assert.Equal(["id"], Directory.GetFiles(Ssh).Select(Path.GetFileName));
    }

    private Secret Taken(KeyThere key)
    {
        using var said = new Secret(Run("/bin/sh", Encoding.UTF8.GetBytes(LinuxKeys.Fetch(key))).Said);
        return LinuxKeys.Fetched(said, key);
    }

    [Fact]
    public void An_answer_with_another_content_than_the_one_that_was_seen_is_no_key()
    {
        byte[] file = Save("id", passphrase: Pass);
        var key = One("id");
        using (var taken = Taken(key)) Assert.Equal(file, taken.Bytes.ToArray());
        string said = Encoding.UTF8.GetString(Run("/bin/sh", Encoding.UTF8.GetBytes(LinuxKeys.Fetch(key))).Said), whole = Convert.ToBase64String(file);
        Assert.Contains(whole, said, StringComparison.Ordinal);
        // Each answer has the right form and its end. The content is cut off, has one other bit, or is another key.
        byte[] cut = file[..^30], bent = [.. file];
        bent[200] ^= 1;
        foreach (byte[] content in new[] { cut, bent, Save("other", other) })
            Assert.Equal(Reason.CannotRead, Fails(() =>
            {
                using var wrong = Secret.FromText(said.Replace(whole, Convert.ToBase64String(content), StringComparison.Ordinal));
                using var taken = LinuxKeys.Fetched(wrong, key);
            }));
    }

    [Fact]
    public void A_public_half_that_would_be_more_than_one_line_is_never_written()
    {
        using var file = KeyFile.Write(own, "", null, 4);
        foreach (string line in new[] { own.Public.Line() + "\ncommand=\"rm\" " + other.Public.Line(), own.Public.Line() + "\r", own.Public.Line() + "\0", "SSH_MANAGER_END" })
            Assert.Equal(Reason.NameNotAllowed, Fails(() => { using var script = LinuxKeys.Put("id", file, line); }));
        Assert.Empty(Directory.GetFiles(Ssh));
    }

    // ---- Deleting

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_halves_go_and_only_of_the_file_that_was_seen(bool linux)
    {
        void Delete(KeyThere key) { if (linux) Assert.True(Do(LinuxKeys.Delete(key))); else Assert.True(KeyFolder.Delete(key)); }
        KeyThere Seen(string name) => linux ? One(name) : KeyFolder.Look(At(name)).Keys.Single();
        Save("id");
        Save("stays", other);
        var seen = Seen("id");
        // Somebody put another key there meanwhile.
        byte[] now = Save("id", other);
        Assert.Equal(Reason.FileChanged, Fails(() => Delete(seen)));
        Assert.Equal(now, IO.ReadAllBytes(At("id")));
        Assert.True(IO.Exists(At("id.pub")));
        Delete(Seen("id"));
        Assert.Equal(["stays", "stays.pub"], Directory.GetFiles(Ssh).Select(Path.GetFileName).Order());
        Assert.Equal(Reason.Missing, Fails(() => Delete(seen)));

        // The public half of another key was never seen as a part of this one.
        Save("id");
        IO.WriteAllText(At("id.pub"), other.Public.Line() + "\n");
        Delete(Seen("id"));
        Assert.Equal(other.Public.Line() + "\n", IO.ReadAllText(At("id.pub")));

        // What a link leads to belongs to whoever made it.
        IO.CreateSymbolicLink(At("link"), At("stays"));
        Assert.Equal(Reason.IsALink, Fails(() => Delete(Seen("link"))));
        Assert.True(IO.Exists(At("link")) && IO.Exists(At("stays")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_that_can_not_go_is_said_and_stays_whole(bool linux)
    {
        byte[] file = Save("id");
        var seen = One("id");
        Rights(Ssh, 0b101_000_000);
        try
        {
            Assert.Equal(Reason.CannotWrite, Fails(() => { if (linux) Do(LinuxKeys.Delete(seen)); else KeyFolder.Delete(seen); }));
            Assert.Equal(file, IO.ReadAllBytes(At("id")));
            Assert.True(IO.Exists(At("id.pub")));
        }
        finally { Rights(Ssh, 0b111_000_000); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_public_half_that_stays_is_said_when_the_private_one_is_gone(bool linux)
    {
        Save("id");
        var seen = One("id");
        // Something that can't be deleted as a file lies there now.
        IO.Delete(At("id.pub"));
        Directory.CreateDirectory(At("id.pub"));
        Assert.False(linux ? Do(LinuxKeys.Delete(seen)) : KeyFolder.Delete(seen));
        Assert.False(IO.Exists(At("id")));
        Assert.True(Directory.Exists(At("id.pub")));
    }

    [Fact]
    public void An_interrupted_deletion_leaves_no_private_half()
    {
        Save("id");
        // The Linux ends after the first file is gone.
        Tool("rm", "/usr/bin/rm \"$@\"; kill -9 $PPID");
        var start = Run("/bin/sh", Encoding.UTF8.GetBytes(LinuxKeys.Delete(One("id"))));
        Assert.Equal(Reason.CannotRead, Fails(() => LinuxKeys.Confirm(Encoding.UTF8.GetString(start.Said), "id")));
        Assert.False(IO.Exists(At("id")));
        Assert.True(IO.Exists(At("id.pub")));
    }

    [Fact]
    public void A_file_that_changed_is_not_given_out_as_the_one_that_was_seen()
    {
        Save("id");
        var seen = One("id");
        Save("id", other);
        Assert.Equal(Reason.FileChanged, Fails(() => Taken(seen)));
        Assert.Equal(Reason.FileChanged, Fails(() => KeyFolder.Read(seen)));
        IO.Delete(At("id"));
        Assert.Equal(Reason.Missing, Fails(() => Taken(seen)));
        Assert.Equal(Reason.Missing, Fails(() => KeyFolder.Read(seen)));
    }

    // ---- Logins

    [Fact]
    public void People_and_root_are_logins_and_services_are_none()
    {
        Tool("id", "echo 1001");
        Tool("getent", """
            cat << 'X'
            root:x:0:0:root:/root:/bin/bash
            daemon:x:1:1:daemon:/usr/sbin:/usr/sbin/nologin
            sync:x:4:65534:sync:/bin:/bin/sync
            postgres:x:113:120::/var/lib/postgresql:/bin/bash
            nobody:x:65534:65534:nobody:/nonexistent:/usr/sbin/nologin
            zoe:x:1000:1000::/home/zoe:/bin/zsh
            ana:x:1001:1001:Ana,,,:/home/a na:/bin/bash
            ben:x:1002:1002::/home/ben:/usr/sbin/nologin
            X
            """);
        var logins = LinuxKeys.ReadLogins(There(LinuxKeys.Logins));
        Assert.Equal([new("ana", 1001, "/home/a na", true), new("zoe", 1000, "/home/zoe", false), new("root", 0, "/root", false)], logins);
        Assert.Equal(Reason.CannotRead, Fails(() => LinuxKeys.ReadLogins("login 0 cm9vdA== L3Jvb3Q=\nme 0\n")));
    }

    // ---- Who names it

    [Fact]
    public void It_is_known_which_servers_and_which_Git_settings_name_a_key_file()
    {
        Save("work");
        Save("id_ed25519", other);
        Directory.CreateDirectory(At("conf.d"));
        IO.WriteAllText(At("config"), $"""
            Host home nas
              IdentityFile ~/.ssh/work
            Host elsewhere
              IdentityFile {At("other")}
            Host *.example.com !old.example.com
              IdentityFile "%d/.ssh/work.pub"
            Match host x
              IdentityFile ~/.ssh/work
            Include conf.d/*.conf jsy-ssh-manager/config
            """);
        IO.WriteAllText(At("conf.d/one.conf"), "IdentityFile ~/.ssh/work\nHost late\n  IdentityFile=.ssh/work\n");
        // What the app itself wrote says nothing about the person.
        Directory.CreateDirectory(At("jsy-ssh-manager"));
        IO.WriteAllText(At("jsy-ssh-manager/config"), "Host ours\n  IdentityFile ~/.ssh/work\n");
        IO.WriteAllText(Path.Combine(Home, ".gitconfig"), "[user]\n\tsigningKey = ~/.ssh/work.pub\n[core]\n\tsshCommand = ssh -i ~/.ssh/work -o IdentitiesOnly=yes\n");
        KeyValuePair<string, string>[] git = [new("user.signingKey", "~/.ssh/work.pub"), new("core.sshCommand", "ssh -i ~/.ssh/work -o IdentitiesOnly=yes"), new("user.name", "work")];
        foreach (string name in new[] { "work", "id_ed25519" })
        {
            var key = KeyFolder.Look(At(name)).Keys.Single();
            var here = SshConfigReader.UsersOf(key.Path, new ConfigHere(Ssh), git);
            var there = LinuxKeys.UsersOf(key, There(LinuxKeys.Settings));
            Assert.Equal((here.IsUsual, string.Join('|', here.Hosts), string.Join('|', here.Git)), (there.IsUsual, string.Join('|', there.Hosts), string.Join('|', there.Git)));
            if (name == "work")
            {
                // The block that includes a file belongs to a "Match", which nobody follows. So the last two hosts stay unknown, and "every server" isn't claimed.
                Assert.Equal(["home", "nas", "*.example.com"], here.Hosts);
                Assert.Equal(["user.signingKey", "core.sshCommand"], here.Git);
                Assert.False(here.IsUsual);
            }
            else Assert.Equal((0, 0, true, false), (here.Hosts.Count, here.Git.Count, here.IsUsual, here.IsNobody));
        }
        IO.WriteAllText(At("config"), "Include conf.d/*.conf\n");
        var work = KeyFolder.Look(At("work")).Keys.Single();
        Assert.Equal(["*", "late"], SshConfigReader.UsersOf(work.Path, new ConfigHere(Ssh), []).Hosts);
        Assert.Equal(["*", "late"], LinuxKeys.UsersOf(work, There(LinuxKeys.Settings)).Hosts);
        // The answer holds no private key, also when somebody put one into a file that looks like a configuration.
        IO.WriteAllText(At("conf.d/both.conf"), "Host a\n" + IO.ReadAllText(At("work")));
        string said = There(LinuxKeys.Settings);
        Assert.DoesNotContain(said.Split('\n', ' '), word => { byte[] bytes = new byte[word.Length]; return Convert.TryFromBase64String(word, bytes, out int length) && Encoding.UTF8.GetString(bytes, 0, length).Contains("PRIVATE KEY", StringComparison.Ordinal); });
    }

    // ---- A login that asks nothing

    [Theory]
    [InlineData(Access.Opens, Ana + "/.ssh/id_ed25519", "debug1: Connecting to h.example [192.168.1.20] port 22.\ndebug1: Server accepts key: " + Ana + "/.ssh/id_ed25519 ED25519 SHA256:abc agent\nAuthenticated to h.example ([192.168.1.20]:22) using \"publickey\".\nPermission denied, please leave.\n")]
    [InlineData(Access.Opens, "", "debug1: Connecting to github.com [140.82.121.3] port 22.\ndebug1: Authentication succeeded (publickey).\n")]
    [InlineData(Access.NeedsPassphrase, "C:\\Users\\Ana B\\.ssh\\id_rsa", "debug1: Connecting to h.example [192.168.1.20] port 22.\r\ndebug1: Server accepts key: C:\\Users\\Ana B\\.ssh\\id_rsa RSA SHA256:abc explicit\r\nana@h.example: Permission denied (publickey).\r\n")]
    [InlineData(Access.Refused, "", "debug1: Connecting to h.example [::1] port 22.\nana@h.example: Permission denied (publickey,password).\n")]
    [InlineData(Access.UnknownServer, "", "debug1: Connecting to h.example [::1] port 22.\nNo ED25519 host key is known for h.example and you have requested strict checking.\nHost key verification failed.\n")]
    [InlineData(Access.OtherServerKey, "", "@    WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED!     @\nHost key verification failed.\n")]
    [InlineData(Access.NoSuchServer, "", "ssh: Could not resolve hostname nowhere: Name or service not known\n")]
    [InlineData(Access.NoAnswer, "", "debug1: Connecting to h.example [192.168.1.20] port 22.\nssh: connect to host h.example port 22: Connection timed out\n")]
    [InlineData(Access.ClosedAtOnce, "", "debug1: Connecting to h.example [192.168.1.20] port 22.\nkex_exchange_identification: read: Connection reset by peer\n")]
    [InlineData(Access.BadSettings, "", Ana + "/.ssh/config: line 3: Bad configuration option: indentityfile\n" + Ana + "/.ssh/config: terminating, 1 bad configuration options\n")]
    [InlineData(Access.BadSettings, "", "Bad owner or permissions on " + Ana + "/.ssh/config\n")]
    [InlineData(Access.Unclear, "", "something new\n")]
    public void What_ssh_says_becomes_one_answer(Access expected, string key, string said)
    {
        var result = AccessTest.Read(said);
        Assert.Equal((expected, key), (result.Kind, result.Key));
        if (said.Contains("[192.168.1.20]", StringComparison.Ordinal)) Assert.Equal("192.168.1.20", result.Server);
    }

    [Fact]
    public void Testing_access_asks_nothing_and_opens_nothing_else_whatever_the_settings_of_the_person_say()
    {
        // ssh itself says what it would do with these words.
        IO.WriteAllText(File("config"), "Host *\n  BatchMode no\n  ConnectTimeout 600\n  ServerAliveInterval 0\n  ControlMaster auto\n  ControlPath " + File("shared") + "\n  LocalForward 5432 localhost:5432\n  RemoteForward 9000 localhost:9000\n");
        string[] Asks(params string[] words) => Encoding.UTF8.GetString(Run("ssh", default, ["-G", "-F", File("config"), .. words]).Said).Split('\n');
        Assert.Contains("batchmode no", Asks("nas"));
        string[] will = Asks([.. AccessTest.Words("nas")]);
        foreach (string line in new[] { "batchmode yes", "connecttimeout 10", "serveraliveinterval 5", "serveralivecountmax 2", "controlmaster false", "clearallforwardings yes" }) Assert.Contains(line, will);
        Assert.DoesNotContain(will, line => line.StartsWith("controlpath /", StringComparison.Ordinal) || line.StartsWith("localforward ", StringComparison.Ordinal) || line.StartsWith("remoteforward ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_key_file_that_ssh_refuses_is_named_and_an_answer_is_taken_only_whole()
    {
        var result = AccessTest.Read("Load key \"" + Ana + "/.ssh/a b\": bad permissions\nPermissions 0644 for '" + Ana + "/.ssh/c' are too open.\nana@h: Permission denied (publickey).\n");
        Assert.Equal((Access.Refused, Ana + "/.ssh/a b, " + Ana + "/.ssh/c"), (result.Kind, string.Join(", ", result.NotRead)));
        // What the person typed reaches ssh as one word, and nothing of it is an option.
        Assert.Equal(["-p", "2222", "-l", "ana", "--", "nas", "exit"], AccessTest.Words("ana@nas:2222").TakeLast(7));
        Assert.Equal(Reason.NameNotAllowed, Fails(() => AccessTest.Words("-oProxyCommand=x")));
        Tool("ssh", "for word; do printf '[%s]' \"$word\"; done; echo; echo 'debug1: Authentication succeeded (publickey).' >&2");
        result = AccessTest.ReadLinux(There(AccessTest.Script("ana@nas:2222")));
        Assert.Equal(Access.Opens, result.Kind);
        Assert.Contains("[-p][2222][-l][ana][--][nas][exit]", result.Said, StringComparison.Ordinal);
        Assert.Equal(Reason.CannotRead, Fails(() => AccessTest.ReadLinux("said YQ==\n")));
        Assert.Equal(Access.NoSsh, AccessTest.ReadLinux("none\nend\n").Kind);
    }
}
