using SshManager.Starter;

namespace SshManager.Tests;

public class StarterTests
{
    private static readonly string[] Lines = [@"E:\Tools\ssh-manager\SSH Manager.exe", "1A2B3C4D", "waits", "stop", "remove"];

    private static string? Find(string[] lines, params (string Root, uint Number, string[] Files)[] drives) =>
        Waiting.Read(lines)!.Find(drives.Select(drive => drive.Root), root => drives.Where(drive => drive.Root == root).Select(drive => (uint?)drive.Number).FirstOrDefault(), path => drives.Any(drive => drive.Files.Contains(path)));

    [Fact]
    public void It_waits_while_the_drive_is_away_and_finds_the_app_when_it_comes()
    {
        Assert.Null(Find(Lines, (@"C:\", 7, [])));
        Assert.Equal(Lines[0], Find(Lines, (@"C:\", 7, []), (@"E:\", 0x1A2B3C4D, [Lines[0]])));
    }

    [Fact]
    public void Under_another_letter_it_finds_the_app_too() =>
        Assert.Equal(@"G:\Tools\ssh-manager\SSH Manager.exe", Find(Lines, (@"E:\", 9, []), (@"G:\", 0x1A2B3C4D, [@"G:\Tools\ssh-manager\SSH Manager.exe"])));

    [Fact]
    public void Nothing_on_another_stick_starts_also_under_the_same_path() =>
        Assert.Null(Find(Lines, (@"E:\", 9, [Lines[0]]), (@"F:\", 9, [@"F:\Tools\ssh-manager\SSH Manager.exe"])));

    [Theory]
    [InlineData(@"E:\SSH Manager.exe", @"E:\")]
    [InlineData(@"\\nas\tools\SSH Manager.exe", @"\\nas\tools\")]
    [InlineData(@"\\nas\SSH Manager.exe", null)]
    [InlineData(@"SSH Manager.exe", null)]
    [InlineData(@"E:SSH Manager.exe", null)]
    public void Only_a_full_path_has_a_drive(string path, string? root) => Assert.Equal(root, Waiting.RootOf(path));

    [Fact]
    public void A_file_that_says_less_starts_nothing()
    {
        Assert.Null(Waiting.Read([]));
        Assert.Null(Waiting.Read(Lines[..4]));
        Assert.Null(Waiting.Read([Lines[0], "no number", .. Lines[2..]]));
        Assert.Null(Waiting.Read(["SSH Manager.exe", .. Lines[1..]]));
        Assert.Null(Waiting.Read([.. Lines[..4], " "]));
    }
}
