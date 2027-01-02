namespace SshManager.Tests;

/// <summary>Vaults that the program of version 4 wrote itself. Four files of three keys, a public half alone, and four servers in the second file.</summary>
public sealed class OldVaultTests : Samples
{
    private const string ItsPassword = "gentle river on paper";

    private string Put(string sample, bool withServers)
    {
        string path = Path.Combine(Folder, "old.sshvault");
        Write(sample, path);
        if (withServers) Write("servers.bin", OldVault.ServerFile(path));
        return path;
    }

    private static void Write(string sample, string path)
    {
        using var from = typeof(OldVaultTests).Assembly.GetManifestResourceStream(sample)!;
        using var to = System.IO.File.Create(path);
        from.CopyTo(to);
    }

    private static OldVault Read(string path, string words = ItsPassword)
    {
        using var password = Password(words);
        return OldVault.Open(path, password);
    }

    [Fact]
    public void The_second_form_gives_every_file_and_every_server_with_its_key()
    {
        string path = Put("second.bin", true);
        byte[] before = System.IO.File.ReadAllBytes(path);
        Assert.True(OldVault.IsOne(path));
        using var old = Read(path);
        Assert.Equal(["id_ed25519", "old-router.pem", "work"], old.Keys.Keys.Select(key => key.Path));
        Assert.Equal([false, true, true], old.Keys.Keys.Select(key => key.NeedsPassphrase));
        Assert.Equal("tablet.pub", Assert.Single(old.Keys.Halves).Path);
        Assert.Empty(old.Keys.LeftOut);
        // The old PEM file shows only with its passphrase which key it is. Its server finds it all the same.
        Assert.Null(old.Keys.Keys[1].Public);
        Assert.Equal([("studio", "192.0.2.10", 22, "mira", "id_ed25519"), ("work-1", "work.example", 2222, "deploy", "work"), ("router", "192.0.2.1", 22, "admin", "old-router.pem"), ("github.com", "github.com", 22, "git", "id_ed25519")],
            old.Servers.Select(server => (server.Name, server.Address, server.Port, server.Login, server.KeyFiles.Single())));
        Assert.Equal((2, false, false), (old.Fingerprints, old.HasNoServerFile, old.ServersAreUnreadable));
        foreach (var key in old.Keys.Keys.Where(key => key.NeedsPassphrase))
        {
            using var typed = Password("blue kettle");
            Assert.True(key.Unlock(typed));
        }
        Assert.Equal(before, System.IO.File.ReadAllBytes(path));
        Assert.Equal(2, Directory.GetFiles(Folder).Length);
    }

    [Fact]
    public void The_first_form_has_the_same_keys_and_no_servers()
    {
        using var old = Read(Put("first.bin", false));
        Assert.Equal(["id_ed25519", "old-router.pem", "work"], old.Keys.Keys.Select(key => key.Path));
        Assert.Single(old.Keys.Halves);
        Assert.Empty(old.Servers);
        Assert.True(old.HasNoServerFile);
    }

    [Fact]
    public void A_wrong_password_another_file_and_a_damaged_one_are_told_apart()
    {
        string path = Put("second.bin", true);
        Assert.Equal(Reason.WrongPassword, Assert.Throws<Problem>(() => Read(path, "another password here")).Reason);

        // The servers of another vault, or half a file. The keys still come.
        string servers = OldVault.ServerFile(path);
        byte[] good = System.IO.File.ReadAllBytes(servers);
        foreach (byte[] bad in new[] { good[..20], [.. good[..^1], (byte)(good[^1] ^ 1)] })
        {
            System.IO.File.WriteAllBytes(servers, bad);
            using var old = Read(path);
            Assert.True(old.ServersAreUnreadable);
            Assert.Empty(old.Servers);
            Assert.Equal(3, old.Keys.Keys.Count);
        }

        byte[] whole = System.IO.File.ReadAllBytes(path);
        foreach (int size in new[] { 0, 7, 8, 52, whole.Length - 1 })
        {
            System.IO.File.WriteAllBytes(path, whole[..size]);
            Assert.Equal(size >= 8, OldVault.IsOne(path));
            Assert.Contains(Assert.Throws<Problem>(() => Read(path)).Reason, new[] { Reason.NotAVault, Reason.WrongPassword });
        }
        Assert.False(OldVault.IsOne(Path.Combine(Folder, "nothing.sshvault")));
        Assert.Equal(Reason.Missing, Assert.Throws<Problem>(() => Read(Path.Combine(Folder, "nothing.sshvault"))).Reason);
        string now = Path.Combine(Folder, "now.sshvault");
        using (Create(now, ItsPassword)) Assert.False(OldVault.IsOne(now));
        Assert.Equal(Reason.NotAVault, Assert.Throws<Problem>(() => Read(now)).Reason);
    }
}
