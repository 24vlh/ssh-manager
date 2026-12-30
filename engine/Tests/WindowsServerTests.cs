namespace SshManager.Tests;

/// <summary>
/// A real OpenSSH server on Windows with two throwaway accounts and the usual settings. It turns this PC away after a few failed logins, so the tests wait then as a person would. SSHM_WINDOWS_SERVER names it: "2224|name|password|name of an administrator|password".
/// </summary>
public sealed class WindowsServerTests : Samples
{
    private static readonly string[] Given = (Environment.GetEnvironmentVariable("SSHM_WINDOWS_SERVER") ?? "").Split('|');
    private readonly PrivateKey own = PrivateKey.NewEd25519();

    protected override void End() => own.Dispose();

    private static ServerLogin To(string login)
    {
        Assert.SkipUnless(Given.Length == 5, "SSHM_WINDOWS_SERVER names no server.");
        return new("127.0.0.1", int.Parse(Given[0], System.Globalization.CultureInfo.InvariantCulture), login);
    }

    private async Task<LoginAnswer> Try(ServerLogin to, PublicKey trusted)
    {
        using var vault = Create(File(Guid.NewGuid().ToString("N") + ".sshvault"));
        vault.Change(draft => draft.Add(new KeyEntry { Name = "own", Public = own.Public.Base64, PrivateFile = new("id", draft.Store("x"u8), 1) }));
        return await Patiently(() => to.Try(trusted, [.. vault.Entries], _ => PrivateKeyOf(), TestContext.Current.CancellationToken));
    }

    private static async Task<T> Patiently<T>(Func<Task<T>> work)
    {
        for (int time = 0; ; time++)
        {
            try { return await work(); }
            catch (Problem problem) when (problem.Reason == Reason.ClosedAtOnce && time < 12)
            {
                Console.WriteLine("The server turns this PC away. Waiting.");
                await Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
        }
    }

    private PrivateKey PrivateKeyOf()
    {
        using var file = KeyFile.Write(own, "", null);
        return KeyFile.Read(file.Bytes)!.Open(null);
    }

    [Fact]
    public async Task A_password_is_used_once_and_then_the_key_opens_the_account()
    {
        var to = To(Given.ElementAtOrDefault(1) ?? "");
        var seen = await Patiently(() => to.Look(TestContext.Current.CancellationToken));
        Assert.True(seen.IsWindows);
        var first = await Try(to, seen.Key);
        Assert.Equal((LoginFound.NoKeyFits, true), (first.Found, first.TakesPassword));
        using (var wrong = Password("not this one")) await Refused(Reason.LoginRefused, () => Patiently(() => to.PutKey(seen.Key, wrong, own.Public, "trial")));
        using var password = Password(Given[2]);
        Assert.True(await Patiently(() => to.PutKey(seen.Key, password, own.Public, "trial", false, TestContext.Current.CancellationToken)));
        Assert.False(await Patiently(() => to.PutKey(seen.Key, password, own.Public, "trial", false, TestContext.Current.CancellationToken)));
        Assert.Equal(LoginFound.Works, (await Try(to, seen.Key)).Found);
    }

    [Fact]
    public async Task A_key_that_would_open_every_administrator_goes_there_only_after_a_yes()
    {
        var to = To(Given.ElementAtOrDefault(3) ?? "");
        var seen = await Patiently(() => to.Look(TestContext.Current.CancellationToken));
        using var password = Password(Given[4]);
        await Refused(Reason.OpensAllAdministrators, () => Patiently(() => to.PutKey(seen.Key, password, own.Public, "trial")));
        Assert.Equal(LoginFound.NoKeyFits, (await Try(to, seen.Key)).Found);
        Assert.True(await Patiently(() => to.PutKey(seen.Key, password, own.Public, "trial", true, TestContext.Current.CancellationToken)));
        Assert.Equal(LoginFound.Works, (await Try(to, seen.Key)).Found);
    }

    private static async Task Refused(Reason reason, Func<Task> work) => Assert.Equal(reason, (await Assert.ThrowsAsync<Problem>(work)).Reason);
}
