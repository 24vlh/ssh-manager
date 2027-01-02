using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SshManager;

/// <summary>
/// Puts a public key into the GitHub account of a person who signs in on the page of GitHub with a short code. This program never sees the password there.
/// What GitHub gives it in return may add keys and nothing else. It stays in the memory and goes with this object.
/// </summary>
public sealed class GitHubSignIn : IDisposable
{
    /// <summary>
    /// The public number of SSH Manager at GitHub. Empty while it isn't registered there, and then nobody is offered this way.
    /// With it, the first page and the README have to say that the app talks to GitHub when somebody signs in.
    /// </summary>
    public const string Registered = "";

    /// <summary>Where the person types the code. It is never taken from an answer.</summary>
    public const string Page = "https://github.com/login/device";
    public const string KeysPage = "https://github.com/settings/keys";

    private const string Login = "user/keys", Signing = "user/ssh_signing_keys";
    private readonly HttpClient web;
    private readonly string client;
    private readonly TimeProvider clock;
    private string device = "", token = "";
    private TimeSpan every;
    private DateTimeOffset until;

    /// <param name="client">The number of the program at GitHub.</param>
    public GitHubSignIn(string client, HttpMessageHandler? handler = null, TimeProvider? clock = null)
    {
        (this.client, this.clock) = (client, clock ?? TimeProvider.System);
        // A redirect would carry the sign-in to another address.
        web = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }, handler is null) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1 << 20 };
        web.DefaultRequestHeaders.UserAgent.Add(new("SSH-Manager", null));
    }

    public void Dispose() { token = device = ""; web.Dispose(); }

    /// <summary>Ask for a code that the person types at <see cref="Page"/>.</summary>
    /// <param name="login">The key is to log in, for pull and push.</param>
    /// <param name="sign">The key is to prove signed commits.</param>
    public async Task<string> Ask(bool login, bool sign, CancellationToken stop)
    {
        string scope = string.Join(' ', new[] { login ? "write:public_key" : "", sign ? "write:ssh_signing_key" : "" }.Where(one => one.Length > 0));
        using var said = await Post("login/device/code", new() { ["client_id"] = client, ["scope"] = scope }, stop).ConfigureAwait(false);
        (device, string code) = (Text(said, "device_code"), Text(said, "user_code"));
        if (device.Length == 0 || code.Length is < 4 or > 20 || !code.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '-')) throw new Problem(Reason.NotReady, Text(said, "error"));
        every = TimeSpan.FromSeconds(Math.Clamp(Whole(said, "interval", 5), 1, 60));
        until = clock.GetUtcNow() + TimeSpan.FromSeconds(Math.Clamp(Whole(said, "expires_in", 900), 30, 3600));
        return code;
    }

    /// <summary>Wait until the person allowed it. <see cref="Reason.Refused"/> when they didn't, <see cref="Reason.CodeOutdated"/> when the code ended before.</summary>
    public async Task Wait(CancellationToken stop)
    {
        while (true)
        {
            await Task.Delay(every, clock, stop).ConfigureAwait(false);
            if (clock.GetUtcNow() > until) throw new Problem(Reason.CodeOutdated);
            JsonDocument said;
            // The PC can be without a network for a moment while the person types.
            try { said = await Post("login/oauth/access_token", new() { ["client_id"] = client, ["device_code"] = device, ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code" }, stop).ConfigureAwait(false); }
            catch (Problem problem) when (problem.Reason == Reason.NoAnswer) { continue; }
            using (said)
            {
                if ((token = Text(said, "access_token")).Length > 0) return;
                switch (Text(said, "error"))
                {
                    case "authorization_pending": break;
                    case "slow_down": every = TimeSpan.FromSeconds(Math.Clamp(Whole(said, "interval", (int)every.TotalSeconds + 5), 1, 120)); break;
                    case "access_denied": throw new Problem(Reason.Refused);
                    case "expired_token": throw new Problem(Reason.CodeOutdated);
                    case var other: throw new Problem(Reason.NotReady, other);
                }
            }
        }
    }

    /// <summary>Put the key there. One that the account has already stays as it is.</summary>
    /// <param name="title">What the person reads beside it on the page of their keys.</param>
    /// <returns>The name of the account.</returns>
    public async Task<string> Put(PublicKey key, string title, bool login, bool sign, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(key);
        string account;
        using (var who = await Api(HttpMethod.Get, "user", null, stop).ConfigureAwait(false)) account = Text(who, "login");
        foreach (string list in new[] { login ? Login : "", sign ? Signing : "" }.Where(one => one.Length > 0))
        {
            using (var there = await Api(HttpMethod.Get, list + "?per_page=100", null, stop).ConfigureAwait(false))
                if (there.RootElement.ValueKind == JsonValueKind.Array && there.RootElement.EnumerateArray().Any(one => Text(one, "key").Split(' ') is [_, var blob, ..] && blob == key.Base64)) continue;
            using var made = await Api(HttpMethod.Post, list, new() { ["title"] = title, ["key"] = key.Line() }, stop).ConfigureAwait(false);
        }
        return account;
    }

    private Task<JsonDocument> Post(string path, Dictionary<string, string> words, CancellationToken stop) =>
        Send(new(HttpMethod.Post, "https://github.com/" + path) { Content = new FormUrlEncodedContent(words) }, "application/json", stop);

    private Task<JsonDocument> Api(HttpMethod how, string path, Dictionary<string, string>? words, CancellationToken stop)
    {
        var ask = new HttpRequestMessage(how, "https://api.github.com/" + path);
        ask.Headers.Authorization = new("Bearer", token);
        ask.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (words is not null) ask.Content = new ByteArrayContent(Write(words)) { Headers = { ContentType = new("application/json") } };
        return Send(ask, "application/vnd.github+json", stop);
    }

    private static byte[] Write(Dictionary<string, string> words)
    {
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes))
        {
            writer.WriteStartObject();
            foreach (var (name, value) in words) writer.WriteString(name, value);
            writer.WriteEndObject();
        }
        return bytes.ToArray();
    }

    private async Task<JsonDocument> Send(HttpRequestMessage ask, string wants, CancellationToken stop)
    {
        try
        {
            using (ask)
            {
                ask.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(wants));
                using var answer = await web.SendAsync(ask, stop).ConfigureAwait(false);
                byte[] bytes = await answer.Content.ReadAsByteArrayAsync(stop).ConfigureAwait(false);
                // The reason is in the words of GitHub, and a proxy in between answers with a page.
                string words = System.Text.Encoding.UTF8.GetString(bytes);
                if (answer.IsSuccessStatusCode) return JsonDocument.Parse(bytes);
                throw answer.StatusCode switch
                {
                    HttpStatusCode.UnprocessableEntity when words.Contains("already in use", StringComparison.OrdinalIgnoreCase) => new Problem(Reason.AlreadyThere),
                    HttpStatusCode.UnprocessableEntity => new Problem(Reason.KeyNotSupported),
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound => new Problem(Reason.Refused),
                    _ => new Problem(Reason.NoAnswer, "GitHub")
                };
            }
        }
        catch (Exception error) when (error is HttpRequestException or JsonException || (error is OperationCanceledException && !stop.IsCancellationRequested)) { throw new Problem(Reason.NoAnswer, "GitHub", error); }
    }

    private static string Text(JsonDocument said, string name) => Text(said.RootElement, name);
    private static string Text(JsonElement said, string name) => said.ValueKind == JsonValueKind.Object && said.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    private static int Whole(JsonDocument said, string name, int other) => said.RootElement.ValueKind == JsonValueKind.Object && said.RootElement.TryGetProperty(name, out var value) && value.TryGetInt32(out int number) ? number : other;
}
