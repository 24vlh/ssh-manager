namespace SshManager.Tests;

public sealed class GitAddressTests
{
    [Theory]
    [InlineData("https://github.com/mira/notes.git", false, "git@github.com:mira/notes.git", "https://github.com/mira/notes.git")]
    [InlineData("https://GitHub.com/mira/notes/", false, "git@github.com:mira/notes", "https://github.com/mira/notes")]
    [InlineData("git@github.com:mira/notes.git", true, "git@github.com:mira/notes.git", "https://github.com/mira/notes.git")]
    [InlineData("ssh://git@gitlab.com/group/part/notes.git", true, "git@gitlab.com:group/part/notes.git", "https://gitlab.com/group/part/notes.git")]
    [InlineData("ssh://git@codeberg.org:22/mira/%C8%99.git", true, "git@codeberg.org:mira/%C8%99.git", "https://codeberg.org/mira/%C8%99.git")]
    public void Both_ways_lead_to_the_same_repository(string address, bool isSsh, string ssh, string https)
    {
        Assert.True(GitAddress.TryRead(address, out var read));
        Assert.Equal((isSsh, ssh, https, false), (read.IsSsh, read.Ssh, read.Https, read.HoldsLogin));
        // There and back.
        Assert.True(GitAddress.TryRead(ssh, out var one) && GitAddress.TryRead(https, out var other) && one.Https == https && other.Ssh == ssh);
    }

    [Theory]
    [InlineData("mira:s3cret")]
    [InlineData("s3cret")]
    public void A_password_in_the_address_is_never_shown_or_carried_on(string login)
    {
        Assert.True(GitAddress.TryRead($"https://{login}@github.com/mira/notes.git", out var read));
        Assert.True(read.HoldsLogin);
        Assert.DoesNotContain("s3cret", read.Shown + read.Ssh + read.Https, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("/srv/git/mira/notes.git")]
    [InlineData(@"C:\Code\notes")]
    [InlineData("http://github.com/mira/notes.git")]
    [InlineData("https://github.com:8443/mira/notes.git")]
    [InlineData("ssh://git@ssh.github.com:443/mira/notes.git")]
    [InlineData("ssh://git@github.com:2222/mira/notes.git")]
    [InlineData("git@github-work:mira/notes.git")]
    [InlineData("me@github.com:mira/notes.git")]
    [InlineData("https://github.com.evil.example/mira/notes.git")]
    [InlineData("https://github.com/")]
    [InlineData("git@github.com:--upload-pack=x/y")]
    [InlineData("git@github.com:mira/no\ntes.git")]
    [InlineData("https://git.example/mira/notes.git")]
    public void Whatever_has_no_known_other_way_is_left_alone(string? address) => Assert.False(GitAddress.TryRead(address, out _));
}
