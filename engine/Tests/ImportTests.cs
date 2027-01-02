using System.Text;
using IO = System.IO.File;

namespace SshManager.Tests;

public class ImportTests : Samples
{
    private const string Pass = "copper lantern";

    private byte[] Put(string name, PrivateKey key, string passphrase = "", string? pub = null)
    {
        using var phrase = Password(passphrase);
        using var file = KeyFile.Write(key, "comment of " + name, phrase, 4);
        IO.WriteAllBytes(File(name), file.Bytes.ToArray());
        if (pub is not null) IO.WriteAllText(File(name + ".pub"), pub);
        return file.Bytes.ToArray();
    }

    [Fact]
    public void Keys_of_a_folder_go_in_and_come_out_the_same()
    {
        using PrivateKey one = PrivateKey.NewEd25519(), two = PrivateKey.NewEcdsa();
        byte[] first = Put("id_one", one, Pass, one.Public.Line("me") + "\r\n"), second = Put("two.key", two, "", one.Public.Line());
        IO.WriteAllText(File("notes.txt"), "nothing");
        IO.WriteAllText(File("broken"), Encoding.ASCII.GetString(second)[..150]);
        IO.WriteAllText(File("known_hosts"), "x");
        using var vault = Create(VaultPath);
        using var found = KeyImport.Look([Folder], vault);
        Assert.Equal(["id_one", "two.key"], found.Keys.Select(key => Path.GetFileName(key.Path)));
        Assert.Equal([new LeftOut(File("broken"), Reason.Damaged)], found.LeftOut);
        Assert.Null(found.Keys[1].PublicPath);
        Assert.True(found.Keys[0].NeedsPassphrase);
        using (var wrong = Password("wrong")) Assert.False(found.Keys[0].Unlock(wrong));
        using (var right = Password(Pass)) Assert.True(found.Keys[0].Unlock(right));
        vault.Change(draft => { foreach (var key in found.Keys) key.AddTo(draft, Path.GetFileName(key.Path)); });
        using var again = KeyImport.Look([Folder], vault);
        Assert.All(again.Keys, key => Assert.True(key.IsInVault));

        string to = Directory.CreateDirectory(File("out")).FullName;
        foreach (var entry in vault.Entries) KeyExport.Write(vault, entry.Current.Key!, to);
        Assert.Equal(first, IO.ReadAllBytes(Path.Combine(to, "id_one")));
        Assert.Equal(second, IO.ReadAllBytes(Path.Combine(to, "two.key")));
        Assert.Equal(IO.ReadAllBytes(File("id_one.pub")), IO.ReadAllBytes(Path.Combine(to, "id_one.pub")));
        Assert.Equal(two.Public.Line("comment of two.key") + "\n", IO.ReadAllText(Path.Combine(to, "two.key.pub")));
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, IO.GetUnixFileMode(Path.Combine(to, "id_one")));
        // Again is fine. Other content is never replaced, and then nothing is written at all.
        var key = vault.Entries.First(entry => entry.Current.Key!.Name == "id_one").Current.Key!;
        KeyExport.Write(vault, key, to);
        IO.WriteAllText(Path.Combine(to, "id_one.pub"), "of the person");
        IO.Delete(Path.Combine(to, "id_one"));
        Assert.Equal(Reason.AlreadyThere, Fails(() => KeyExport.Write(vault, key, to)));
        Assert.False(IO.Exists(Path.Combine(to, "id_one")));
        Assert.Equal("of the person", IO.ReadAllText(Path.Combine(to, "id_one.pub")));
    }

    [Fact]
    public void A_public_half_alone_is_found_and_never_offered_for_a_login()
    {
        using PrivateKey one = PrivateKey.NewEd25519(), two = PrivateKey.NewEd25519();
        IO.WriteAllText(File("away.pub"), one.Public.Line("on another PC") + "\n");
        IO.WriteAllText(File("cert.pub"), "ssh-ed25519-cert-v01@openssh.com " + Convert.ToBase64String("not a key"u8) + " x\n");
        IO.WriteAllText(File("notes.pub"), "only words");
        Put("two", two);
        using var vault = Create(VaultPath);
        using var found = KeyImport.Look([Folder], vault);
        var half = Assert.Single(found.Halves);
        Assert.Equal((File("away.pub"), "on another PC"), (half.Path, half.Comment));
        vault.Change(draft => half.AddTo(draft, "Away"));
        var entry = vault.Entries.Half(one.Public)!;
        Assert.Null(vault.Entries.Whole(one.Public));
        Assert.Equal((0, 0), (KeyOffer.For(vault.Entries, [], "web.example").Keys.Length, KeyOffer.For(vault.Entries, [], "web.example").Others.Length));
        Assert.Equal(Reason.Missing, Fails(() => KeyExport.Write(vault, entry.Current.Key!, Folder)));
        // A server that names it by mistake is written as one without a key.
        var server = new ServerEntry { Name = "web", Address = "web.example", Login = "mira", Key = entry.Id };
        vault.Change(draft => draft.Add(server));
        Assert.DoesNotContain("IdentityFile", SshConfigWriter.Build(vault.Entries, "//./pipe/x", "~/.ssh/jsy-ssh-manager")["config"], StringComparison.Ordinal);
    }

    [Fact]
    public void A_key_goes_back_as_a_file_for_PuTTY_with_its_own_passphrase()
    {
        using PrivateKey one = PrivateKey.NewEd25519(), two = PrivateKey.NewEcdsa();
        Put("id_one", one, Pass);
        Put("two.key", two);
        using var vault = Create(VaultPath);
        using var found = KeyImport.Look([Folder], vault);
        vault.Change(draft => { foreach (var key in found.Keys) key.AddTo(draft, Path.GetFileName(key.Path)); });
        KeyEntry first = vault.Entries.First(entry => entry.Current.Key!.Name == "id_one").Current.Key!, second = vault.Entries.First(entry => entry.Current.Key!.Name == "two.key").Current.Key!;
        string to = Directory.CreateDirectory(File("out")).FullName;
        // The vault doesn't keep the passphrase, so nobody can write a file without knowing it. And no open file is made in its place.
        Assert.Equal(Reason.KeyNeedsPassphrase, Fails(() => KeyExport.WritePutty(vault, first, to)));
        using (var wrong = Password("wrong")) Assert.Equal(Reason.WrongPassphrase, Fails(() => KeyExport.WritePutty(vault, first, to, wrong)));
        Assert.Empty(Directory.GetFiles(to));
        using var phrase = Password(Pass);
        string path = KeyExport.WritePutty(vault, first, to, phrase);
        Assert.Equal(Path.Combine(to, "id_one.ppk"), path);
        var read = KeyFile.Read(IO.ReadAllBytes(path))!;
        Assert.True(read.IsEncrypted);
        using (var open = read.Open(phrase)) Assert.Equal(one.Public, open.Public);
        byte[] before = IO.ReadAllBytes(path);
        Assert.Equal(Reason.AlreadyThere, Fails(() => KeyExport.WritePutty(vault, first, to, phrase)));
        Assert.Equal(before, IO.ReadAllBytes(path));
        // Without a passphrase it is as open as the original. The person can give this file one.
        Assert.False(KeyFile.Read(IO.ReadAllBytes(KeyExport.WritePutty(vault, second, to)))!.IsEncrypted);
        var closed = KeyFile.Read(IO.ReadAllBytes(KeyExport.WritePutty(vault, second, Directory.CreateDirectory(File("closed")).FullName, phrase)))!;
        Assert.True(closed.IsEncrypted);
        using (var open = closed.Open(phrase)) Assert.Equal(two.Public, open.Public);
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, IO.GetUnixFileMode(path));
    }

    [Fact]
    public void A_file_for_an_account_is_the_one_of_the_vault_or_gets_its_first_passphrase()
    {
        using PrivateKey one = PrivateKey.NewEd25519(), two = PrivateKey.NewEcdsa();
        byte[] first = Put("id_one", one, Pass), second = Put("two.key", two);
        using var vault = Create(VaultPath);
        using (var found = KeyImport.Look([File("id_one"), File("two.key")], vault))
        {
            using (var right = Password(Pass)) Assert.True(found.Keys[0].Unlock(right));
            vault.Change(draft => { foreach (var key in found.Keys) key.AddTo(draft, Path.GetFileName(key.Path)); });
        }
        KeyEntry Of(string name) => vault.Entries.First(entry => entry.Current.Key!.Name == name).Current.Key!;
        using var fresh = Password("green kettle");
        // A key with a passphrase keeps its own, whatever is typed. A key without one goes out as it is when nothing is typed.
        foreach (var (name, typed, bytes, line) in new[] { ("id_one", null, first, one.Public.Line("comment of id_one")), ("id_one", fresh, first, one.Public.Line("comment of id_one")), ("two.key", null, second, two.Public.Line("comment of two.key")) })
        {
            var (file, shown) = KeyExport.ForAccount(vault, Of(name), typed);
            using (file) Assert.Equal(bytes, file.Bytes.ToArray());
            Assert.Equal(line, shown);
        }
        var (closed, half) = KeyExport.ForAccount(vault, Of("two.key"), fresh);
        using (closed)
        {
            var read = KeyFile.Read(closed.Bytes)!;
            Assert.Equal((KeyFormat.OpenSsh, true), (read.Format, read.IsEncrypted));
            using (var wrong = Password(Pass)) Assert.Equal(Reason.WrongPassphrase, Fails(() => read.Open(wrong).Dispose()));
            using var open = read.Open(fresh);
            Assert.Equal(two.Public, open.Public);
        }
        Assert.Equal(two.Public.Line("comment of two.key"), half);

        // A key of PuTTY becomes a file that ssh reads. Without its passphrase nothing comes out, and no open file takes its place.
        string to = Directory.CreateDirectory(File("out")).FullName;
        using var phrase = Password(Pass);
        byte[] putty = IO.ReadAllBytes(KeyExport.WritePutty(vault, Of("id_one"), to, phrase));
        vault.Change(draft => draft.Add(new KeyEntry { Name = "putty", Public = one.Public.Base64, Comment = "from PuTTY", Added = DateTimeOffset.UtcNow, PrivateFile = Stored(draft, "id_one.ppk", putty) }));
        Assert.Equal(Reason.KeyNeedsPassphrase, Fails(() => KeyExport.ForAccount(vault, Of("putty")).File.Dispose()));
        Assert.Equal(Reason.WrongPassphrase, Fails(() => KeyExport.ForAccount(vault, Of("putty"), fresh).File.Dispose()));
        var (made, its) = KeyExport.ForAccount(vault, Of("putty"), phrase);
        using (made)
        {
            var read = KeyFile.Read(made.Bytes)!;
            Assert.Equal((KeyFormat.OpenSsh, true), (read.Format, read.IsEncrypted));
            using var open = read.Open(phrase);
            Assert.Equal(one.Public, open.Public);
        }
        Assert.Equal(one.Public.Line("from PuTTY"), its);
    }

    [Theory]
    [InlineData(@"..\..\evil", ".._.._evil")]
    [InlineData("/etc/passwd", "_etc_passwd")]
    [InlineData("con.key", "_con.key")]
    [InlineData("a:b", "a_b")]
    [InlineData("name. . ", "name")]
    [InlineData("..", "key")]
    [InlineData("id_rsa", "id_rsa")]
    public void A_name_from_a_vault_is_only_a_name(string from, string to) => Assert.Equal(to, KeyExport.Safe(from));
}

public class SshConfigTests : Samples
{
    [Fact]
    public void Servers_of_a_configuration_are_found()
    {
        string home = Directory.CreateDirectory(File("me")).FullName, ssh = Directory.CreateDirectory(Path.Combine(home, ".ssh")).FullName;
        Directory.CreateDirectory(Path.Combine(ssh, "conf.d"));
        Directory.CreateDirectory(Path.Combine(ssh, "jsy-ssh-manager"));
        using PrivateKey host = PrivateKey.NewEd25519(), other = PrivateKey.NewEcdsa();
        IO.WriteAllText(Path.Combine(ssh, "config"), """
            Include jsy-ssh-manager/config
            Include conf.d/*.conf
            ServerAliveInterval 30
            Host nas backup-box
              HostName=nas.example.net
              User "backup"
              Port 2222
              IdentityFile ~/.ssh/nas_rsa
              IdentityFile ~/.ssh/second # both
            Host inner !outer
              ProxyJump nas
              ProxyCommand evil %h
            Host evil-user
              User "a b"
            Match exec "touch /tmp/evil"
              User hacked
            Host * !github.com
              User everybody
              IdentityFile ~/.ssh/all
            Host bad$name
            """.Replace("\n", "\r\n"));
        IO.WriteAllText(Path.Combine(ssh, "conf.d", "a.conf"), "Host github.com\n  User git\n");
        IO.WriteAllText(Path.Combine(ssh, "jsy-ssh-manager", "config"), "Host ours\n  User x\n");
        IO.WriteAllText(Path.Combine(ssh, "known_hosts"), $"[nas.example.net]:2222 {host.Public.Line()}\nnas.example.net {other.Public.Line()}\n@cert-authority *.example.net {other.Public.Line()}\ngithub.com,140.82.121.4 {other.Public.Line()}\n@revoked github.com {other.Public.Line()}\n");
        var found = SshConfigReader.Read(ssh, "me").ToDictionary(server => server.Name);
        Assert.Equal(["backup-box", "github.com", "inner", "nas"], found.Keys.Order());
        var nas = found["nas"];
        Assert.Equal(("nas.example.net", 2222, "backup"), (nas.Address, nas.Port, nas.Login));
        Assert.Equal(["nas_rsa", "second", "all"], nas.KeyFiles.Select(file => Path.GetFileName(file)));
        Assert.StartsWith(ssh, nas.KeyFiles[0]);
        Assert.Equal(nas.KeyFiles, SshConfigReader.Read(Path.GetRelativePath(Environment.CurrentDirectory, ssh), "me").Single(server => server.Name == "nas").KeyFiles);
        Assert.Equal([host.Public], nas.HostKeys);
        Assert.Equal(("everybody", "nas"), (found["inner"].Login, found["inner"].Through));
        Assert.Equal(["proxycommand"], found["inner"].LeftOut);
        Assert.Equal("git", found["github.com"].Login);
        Assert.Empty(found["github.com"].HostKeys);
    }

    [Fact]
    public void Hidden_names_of_known_hosts_are_found()
    {
        using var host = PrivateKey.NewEd25519();
        // Made with "ssh-keygen -H" for example.net, without the key.
        byte[] salt = Some(20);
#pragma warning disable CA5350
        string hidden = $"|1|{Convert.ToBase64String(salt)}|{Convert.ToBase64String(System.Security.Cryptography.HMACSHA1.HashData(salt, "example.net"u8))} {host.Public.Line()}";
#pragma warning restore CA5350
        var known = new KnownHosts(hidden + "\r\n");
        Assert.Equal([host.Public], known.Find("Example.net"));
        Assert.Empty(known.Find("example.net", 2222));
        Assert.Empty(known.Find("example.org"));
    }

    [Fact]
    public void What_is_written_is_read_the_same_and_carries_no_command()
    {
        using PrivateKey key = PrivateKey.NewEd25519(), host = PrivateKey.NewEcdsa();
        using var vault = Create(VaultPath);
        vault.Change(draft =>
        {
            string id = draft.Add(new KeyEntry { Name = "K", Public = key.Public.Base64, PrivateFile = new("id", draft.Store("x"u8), 1) }), half = draft.Add(new KeyEntry { Name = "H", Public = host.Public.Base64 });
            string first = draft.Add(new ServerEntry { Name = "home", Address = "192.0.2.20", Login = "alex", Key = id, HostKeys = [new(host.Public.Base64, default)] });
            draft.Add(new ServerEntry { Name = "inner", Address = "2001:db8::7", Port = 2222, Login = @"DOMAIN\alex", Key = id, Through = first, HostKeys = [new(host.Public.Base64, default)] });
            draft.Add(new ServerEntry { Name = "lent", Address = "192.0.2.30", Login = "alex", Key = half });
            draft.Add(new ServerEntry { Name = "x\n  ProxyCommand evil", Address = "a", Login = "b" });
            draft.Add(new ServerEntry { Name = "x", Address = "-oProxyCommand=evil", Login = "b" });
            draft.Add(new ServerEntry { Name = "y", Address = "a.example", Login = "$(evil)" });
        });
        var files = SshConfigWriter.Build(vault.Entries, "//./pipe/abc", "~/.ssh/jsy-ssh-manager");
        Assert.DoesNotContain("evil", files["config"]);
        Assert.DoesNotContain("evil", files["known_hosts"]);
        string home = Directory.CreateDirectory(File("me")).FullName, ssh = Directory.CreateDirectory(Path.Combine(home, ".ssh")).FullName;
        foreach (var (name, text) in files) IO.WriteAllText(Path.Combine(ssh, name), text);
        var found = SshConfigReader.Read(ssh, "me").ToDictionary(server => server.Name);
        Assert.Equal((@"DOMAIN\alex", "2001:db8::7", 2222, "home"), (found["inner"].Login, found["inner"].Address, found["inner"].Port, found["inner"].Through));
        Assert.Equal([host.Public], found["inner"].HostKeys);
        Assert.Equal([host.Public], found["home"].HostKeys);
        Assert.Contains("Host home\n", files["config"]);
        Assert.Contains("Match originalhost 192.0.2.20\n", files["config"]);
        // A key of which the vault has only the public part can't log in. ssh would wait for an answer that never comes, so its server is written without a key.
        string lent = files["config"][files["config"].IndexOf("Host lent", StringComparison.Ordinal)..];
        Assert.DoesNotContain("Identity", lent.Split("\nHost ")[0]);
        Assert.Single(files, file => file.Key.EndsWith(".pub", StringComparison.Ordinal));
        // ssh itself reads it the same way.
        IO.WriteAllText(File("test-config"), files["config"].Replace("~/.ssh/jsy-ssh-manager", ssh));
        var start = new System.Diagnostics.ProcessStartInfo("ssh", ["-F", File("test-config"), "-G", "inner"]) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var run = System.Diagnostics.Process.Start(start)!;
        string said = run.StandardOutput.ReadToEnd().ToLowerInvariant();
        foreach (string line in new[] { "hostname 2001:db8::7", "port 2222", @"user domain\alex", "identityagent //./pipe/abc", "identitiesonly yes", "stricthostkeychecking true", "forwardagent no", "proxyjump home", "addkeystoagent false" }) Assert.Contains(line, said);
    }

    /// <summary>A server and a Git site can share an address. The real ssh says which port and key each login gets, and it may never offer the key of the other one.</summary>
    [Theory]
    [InlineData("192.0.2.40", "192.0.2.40-2", false)]
    [InlineData("nas", "gitea", true)]
    [InlineData("nas", "gitea", false)]
    [InlineData("nas", "192.0.2.40", false)]
    public void A_server_and_a_git_site_at_one_address_keep_their_own_settings(string serverName, string siteName, bool serverHasTheAddress)
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("The file with the settings names folders of Linux.");
        using var vault = Create(VaultPath);
        string one = "", two = "";
        vault.Change(draft =>
        {
            string Key(string name)
            {
                using var made = PrivateKey.NewEd25519();
                return draft.Add(new KeyEntry { Name = name, Public = made.Public.Base64, PrivateFile = new(name, draft.Store("x"u8), 1) });
            }
            (one, two) = (Key("K1"), Key("K2"));
            draft.Add(new ServerEntry { Name = serverName, Address = "192.0.2.40", Login = "alex", Key = one, IsForAddress = serverHasTheAddress });
            draft.Add(new ServerEntry { Name = siteName, Address = "192.0.2.40", Port = 2222, Login = "git", Key = two, Git = new() });
        });
        IO.WriteAllText(File("one-address"), SshConfigWriter.Build(vault.Entries, "//./pipe/abc", "/x")["config"]);
        string[] Of(string place)
        {
            var start = new System.Diagnostics.ProcessStartInfo("ssh", ["-F", File("one-address"), "-G", place]) { RedirectStandardOutput = true };
            using var run = System.Diagnostics.Process.Start(start)!;
            return [.. run.StandardOutput.ReadToEnd().Split('\n').Where(line => line.StartsWith("port ", StringComparison.Ordinal) || line.StartsWith("user ", StringComparison.Ordinal) || line.StartsWith("identityfile ", StringComparison.Ordinal)).Order()];
        }
        string[] server = [$"identityfile /x/{one}.pub", "port 22", "user alex"], site = [$"identityfile /x/{two}.pub", "port 2222", "user git"];
        Assert.Equal(site, Of("git@192.0.2.40"));
        Assert.Equal(site, Of(siteName));
        Assert.Equal(server, Of(serverName));
        if (serverHasTheAddress) Assert.Equal(server, Of("192.0.2.40"));
    }

    [Fact]
    public void The_own_configuration_only_gets_and_loses_one_line()
    {
        foreach (string config in new[] { "", "Host a\n  User b\n", "\uFEFFHost a\r\n  User b\r\n", "# text\n\nHost a", "Host a\n  Include jsy-ssh-manager/config\n" })
        {
            string with = SshConfigWriter.WithInclude(config);
            Assert.True(SshConfigWriter.HasInclude(with));
            Assert.Equal(with, SshConfigWriter.WithInclude(with));
            Assert.Equal(config, SshConfigWriter.WithoutInclude(with));
        }
    }
}
