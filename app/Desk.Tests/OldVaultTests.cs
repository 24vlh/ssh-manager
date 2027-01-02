namespace SshManager.Window.Tests;

/// <summary>A vault that the program of version 4 wrote becomes a new one.</summary>
public sealed class OldVaultTests : DeskTest
{
    private const string ItsPassword = "gentle river on paper";

    private string Put(bool withServers = true)
    {
        string folder = Directory.CreateDirectory(Path.Combine(Folder, "old")).FullName;
        foreach (var (sample, name) in new[] { ("second.bin", "second.sshvault"), ("servers.bin", "second.sshvault.connections") }.Take(withServers ? 2 : 1))
        {
            using var from = typeof(OldVaultTests).Assembly.GetManifestResourceStream(sample)!;
            using var to = File.Create(Path.Combine(folder, name));
            from.CopyTo(to);
        }
        return Path.Combine(folder, "second.sshvault");
    }

    [Fact]
    public async Task It_becomes_a_new_vault_with_the_same_password()
    {
        string from = Put();
        byte[] before = File.ReadAllBytes(from);
        var desk = Start();
        Assert.True(desk.IsOldVault(from));
        Assert.Null(await desk.ReadOldVault(from, Typed("another password here")));
        var found = (await desk.ReadOldVault(from, Typed(ItsPassword)))!;
        Assert.Equal((4, 4, true, 2, true, 0), (found.Keys, found.Servers, found.AsksPassphrases, found.Fingerprints, found.KeepsPassword, found.LeftOut.Length));
        Assert.Null(desk.Now.Vault);
        string path = desk.FreePath("second");
        Assert.False(File.Exists(path));

        var code = await desk.MakeFromOld(path, null);
        Assert.NotNull(code);
        Assert.True(desk.Now.IsOpen);
        Assert.Equal(path, desk.Now.Vault!.Path);
        // A usual file name says nothing, so its comment gives the name.
        Assert.Equal(["mira@studio", "old-router", "tablet", "work"], desk.Now.Keys.Select(key => key.Name));
        Assert.Equal([Protection.None, Protection.Asked, Protection.None, Protection.Asked], desk.Now.Keys.Select(key => key.Protection));
        Assert.Equal(["github.com mira@studio", "router old-router", "studio mira@studio", "work-1 work"], desk.Now.Places.Select(place => place.Name + " " + place.Key).Order(StringComparer.Ordinal));
        Assert.True(desk.Now.Places.Single(place => place.Name == "github.com").IsGit);
        Assert.True(await desk.Try(desk.Now.Keys[3], Typed("blue kettle")));
        Assert.Equal(before, File.ReadAllBytes(from));

        // It opens again with the old password, and what was read is gone.
        desk.Lock();
        Assert.True(await desk.Open(Typed(ItsPassword)));
        Assert.Contains("isn't open any more", await Refused(() => desk.MakeFromOld(desk.FreePath("second"), null)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_password_and_a_place_that_is_taken()
    {
        string from = Put(withServers: false);
        var desk = Start();
        var found = (await desk.ReadOldVault(from, Typed(ItsPassword)))!;
        Assert.Equal((0, "second.sshvault.connections"), (found.Servers, found.NoServerFile));

        // Nothing is written over, and the old one can be tried again.
        byte[] before = File.ReadAllBytes(from);
        await Refused(() => desk.MakeFromOld(from, null));
        Assert.Equal(before, File.ReadAllBytes(from));
        string path = desk.FreePath("second");
        Assert.Contains("at least 12", await Refused(() => desk.MakeFromOld(path, Typed("short"))), StringComparison.Ordinal);
        Assert.False(File.Exists(path));
        Assert.NotNull(await desk.MakeFromOld(path, Typed("seven green umbrellas")));
        desk.Lock();
        Assert.False(await desk.Open(Typed(ItsPassword)));
        Assert.True(await desk.Open(Typed("seven green umbrellas")));
        Assert.Equal(4, desk.Now.Keys.Length);

        await desk.ReadOldVault(from, Typed(ItsPassword));
        desk.DropOldVault();
        await Refused(() => desk.MakeFromOld(desk.FreePath("second"), null));
    }
}
