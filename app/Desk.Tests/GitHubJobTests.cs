using SshManager.Tests;

namespace SshManager.Window.Tests;

/// <summary>A key of the vault goes into an account at GitHub.</summary>
public sealed class GitHubJobTests : DeskTest
{
    [Fact]
    public async Task The_key_goes_there_after_the_person_signed_in()
    {
        var desk = Start();
        await desk.Create(desk.FreePath("My keys"), Typed());
        await desk.MakeKey("My site", KeyKind.Usual, null);
        var (hub, other) = (desk.Sites.First(site => site.Name == "GitHub"), desk.Sites.First(site => site.Name == "Codeberg"));
        // SSH Manager isn't registered there, so nobody is offered this.
        Assert.False(desk.CanSignInTo(hub));
        Pc.GitHubNumber = "number";
        Assert.True(desk.CanSignInTo(hub));
        Assert.False(desk.CanSignInTo(other));

        using var web = new SmallGitHub { Every = 1 };
        Pc.Web = web;
        using (var way = desk.SignInToGitHub())
        {
            Assert.Equal("7F3K-92QD", await way.Ask(true, true, default));
            desk.OpenSignIn();
            Assert.Equal("https://github.com/login/device", Pc.Browsed.Last());
            Assert.Equal("mira-north", await way.Put("My site", true, true, default));
        }
        string line = string.Join(' ', desk.PublicLine("My site").Split(' ')[..2]);
        Assert.Equal((line, line), (Assert.Single(web.Login), Assert.Single(web.Signing)));

        // A no in the browser is told in words, and a lock ends the wait.
        using (var way = desk.SignInToGitHub())
        {
            await way.Ask(true, false, default);
            web.Says.Enqueue("""{"error":"access_denied"}""");
            Assert.Contains("didn't get your permission", await Refused(() => way.Put("My site", true, false, default)), StringComparison.Ordinal);
        }
        desk.Lock();
        using (var way = desk.SignInToGitHub()) await Refused(() => way.Put("My site", true, false, default));
    }
}
