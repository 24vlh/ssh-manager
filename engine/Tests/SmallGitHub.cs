using System.Collections.Concurrent;
using System.Net;

namespace SshManager.Tests;

/// <summary>GitHub as its documentation describes it, without the network.</summary>
internal sealed class SmallGitHub : HttpMessageHandler
{
    public ConcurrentQueue<string> Heard { get; } = [];
    /// <summary>What it says while the person is at its page, one after the other.</summary>
    public Queue<string> Says { get; } = [];
    public List<string> Login { get; } = [];
    public List<string> Signing { get; } = [];
    public (HttpStatusCode Code, string Words)? Refuses { get; set; }
    /// <summary>So many seconds it wants between two questions.</summary>
    public int Every { get; set; } = 5;
    public bool IsAway { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Heard.Enqueue($"{request.Method} {request.RequestUri} {body}".Trim());
        if (IsAway) throw new HttpRequestException("No route");
        Assert.NotEmpty(request.Headers.UserAgent);
        HttpResponseMessage Answer(string words, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(words) };
        string path = request.RequestUri!.AbsolutePath;
        if (path == "/login/device/code") return Answer("""{"device_code":"d-1","user_code":"7F3K-92QD","verification_uri":"https://elsewhere.example","expires_in":900,"interval":#}""".Replace("#", Every.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        if (path == "/login/oauth/access_token") return Answer(Says.TryDequeue(out string? said) ? said : """{"access_token":"t-1","token_type":"bearer"}""");
        Assert.Equal("Bearer t-1", request.Headers.Authorization?.ToString());
        if (path == "/user") return Answer("""{"login":"mira-north"}""");
        var list = path == "/user/keys" ? Login : Signing;
        if (request.Method == HttpMethod.Get) return Answer("[" + string.Join(",", list.Select(key => $$"""{"id":1,"key":"{{key}}"}""")) + "]");
        if (Refuses is { } no) return Answer(no.Words, no.Code);
        list.Add(System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("key").GetString()!);
        return Answer("{}", HttpStatusCode.Created);
    }
}
