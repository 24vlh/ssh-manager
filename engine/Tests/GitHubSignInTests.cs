using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace SshManager.Tests;

/// <summary>The sign-in to GitHub with a code.</summary>
public sealed class GitHubSignInTests
{
    private const string Pending = """{"error":"authorization_pending"}""";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    /// <summary>The clock goes on until the work is done.</summary>
    private static async Task Pass(FakeTimeProvider clock, Task work)
    {
        for (int i = 0; i < 2000 && !work.IsCompleted; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1, Stop);
        }
        await work;
    }

    [Fact]
    public async Task A_key_goes_there_for_both_uses_and_only_once()
    {
        using var hub = new SmallGitHub();
        var clock = new FakeTimeProvider();
        using var own = PrivateKey.NewEd25519();
        foreach (string say in new[] { Pending, """{"error":"slow_down","interval":10}""", Pending }) hub.Says.Enqueue(say);
        for (int round = 0; round < 2; round++)
        {
            using var door = new GitHubSignIn("number", hub, clock);
            Assert.Equal("7F3K-92QD", await door.Ask(true, true, Stop));
            await Pass(clock, door.Wait(Stop));
            Assert.Equal("mira-north", await door.Put(own.Public, "My site", true, true, Stop));
        }
        Assert.Equal(own.Public.Line(), Assert.Single(hub.Login));
        Assert.Equal(own.Public.Line(), Assert.Single(hub.Signing));
        Assert.Contains("POST https://github.com/login/device/code client_id=number&scope=write%3Apublic_key+write%3Assh_signing_key", hub.Heard);
        Assert.All(hub.Heard, one => Assert.Matches("^(GET|POST) https://(api\\.)?github\\.com/", one));
        Assert.Equal(5, hub.Heard.Count(one => one.Contains("access_token", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(true, false, "scope=write%3Apublic_key", 1, 0)]
    [InlineData(false, true, "scope=write%3Assh_signing_key", 0, 1)]
    public async Task It_asks_only_for_what_was_chosen(bool login, bool sign, string scope, int logins, int signs)
    {
        using var hub = new SmallGitHub();
        var clock = new FakeTimeProvider();
        using var own = PrivateKey.NewEd25519();
        using var door = new GitHubSignIn("number", hub, clock);
        await door.Ask(login, sign, Stop);
        await Pass(clock, door.Wait(Stop));
        await door.Put(own.Public, "My site", login, sign, Stop);
        Assert.EndsWith(scope, hub.Heard.First(), StringComparison.Ordinal);
        Assert.Equal((logins, signs), (hub.Login.Count, hub.Signing.Count));
    }

    [Fact]
    public async Task A_no_an_old_code_and_a_key_of_somebody_else_are_told()
    {
        using var hub = new SmallGitHub();
        var clock = new FakeTimeProvider();
        using var own = PrivateKey.NewEd25519();
        using var door = new GitHubSignIn("number", hub, clock);
        async Task<Reason> Why(Func<Task> work) => (await Assert.ThrowsAsync<Problem>(work)).Reason;

        foreach (var (say, why) in new[] { ("access_denied", Reason.Refused), ("expired_token", Reason.CodeOutdated), ("device_flow_disabled", Reason.NotReady) })
        {
            await door.Ask(true, false, Stop);
            hub.Says.Enqueue($$"""{"error":"{{say}}"}""");
            Assert.Equal(why, await Why(() => Pass(clock, door.Wait(Stop))));
        }

        // Nobody came for a quarter of an hour, and the network was away for that time.
        await door.Ask(true, false, Stop);
        hub.IsAway = true;
        Assert.Equal(Reason.CodeOutdated, await Why(() => Pass(clock, door.Wait(Stop))));
        Assert.Equal(Reason.NoAnswer, await Why(() => door.Ask(true, false, Stop)));
        hub.IsAway = false;

        await door.Ask(true, false, Stop);
        await Pass(clock, door.Wait(Stop));
        foreach (var (code, words, why) in new[]
        {
            (HttpStatusCode.UnprocessableEntity, """{"errors":[{"message":"key is already in use"}]}""", Reason.AlreadyThere), (HttpStatusCode.UnprocessableEntity, "{}", Reason.KeyNotSupported),
            (HttpStatusCode.Forbidden, "{}", Reason.Refused), (HttpStatusCode.BadGateway, "<html>", Reason.NoAnswer), (HttpStatusCode.Redirect, "", Reason.NoAnswer)
        })
        {
            hub.Refuses = (code, words);
            Assert.Equal(why, await Why(() => door.Put(own.Public, "My site", true, false, Stop)));
        }
        Assert.Empty(hub.Login);
    }
}
