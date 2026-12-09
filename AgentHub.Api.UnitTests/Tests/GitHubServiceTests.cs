using System.Net;
using System.Text;
using System.Text.Json;
using AgentHub.Api.Services;
using Shouldly;

namespace AgentHub.Api.UnitTests;

/// <summary>
/// Testy jednostkowe serwisu <see cref="GitHubService"/> odpowiedzialnego za otwieranie Pull Requestów
/// przez GitHub REST API.
/// Cel: weryfikacja walidacji adresów repozytoriów (brak zbędnych żądań HTTP dla błędnych URL),
/// poprawności nagłówków autoryzacji/User-Agent oraz obsługi błędów HTTP 401/422.
/// </summary>
public sealed class GitHubServiceTests
{
    private sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            RequestBodies.Add(request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken));

            return await responder(request, cancellationToken);
        }
    }

    // ---------- Invalid URLs (no HTTP call) ----------

    // Co testuje: zwracanie null bez wykonania żądania HTTP dla niepoprawnych lub obcych adresów URL.
    // Po co: zapobiega wysyłaniu tokena GitHub PAT pod niezweryfikowane lub błędne domeny (np. GitLab, HTTP).
    [Theory]
    [InlineData("")]
    [InlineData("http://github.com/owner/repo")]
    [InlineData("git@github.com:owner/repo.git")]
    [InlineData("https://gitlab.com/owner/repo")]
    [InlineData("https://github.com/owner")]
    [InlineData("https://github.com/owner/repo/tree/main")]
    public async Task CreatePullRequestAsync_returns_null_without_http_call_when_url_does_not_match(string badUrl)
    {
        var handler = new RecordingHandler((_, _) =>
            throw new InvalidOperationException("HTTP call should not have been made."));
        var service = new GitHubService(new HttpClient(handler));

        var result = await service.CreatePullRequestAsync(
            badUrl,
            token: "ghp_test123",
            headBranch: "agent/fix",
            baseBranch: "main",
            title: "Fix bug",
            body: "Details");

        result.ShouldBeNull();
        handler.Requests.ShouldBeEmpty();
    }

    // ---------- Valid PR Creation & Request Verification ----------

    // Co testuje: poprawne wysłanie żądania POST /repos/{owner}/{repo}/pulls wraz z nagłówkami i odczytanie html_url.
    // Po co: gwarantuje zgodność integracji z kontraktem GitHub REST API niezależnie od końcowego .git lub /.
    [Theory]
    [InlineData("https://github.com/acme/agent-hub")]
    [InlineData("https://github.com/acme/agent-hub.git")]
    [InlineData("https://github.com/acme/agent-hub/")]
    [InlineData("https://github.com/acme/agent-hub.git/")]
    public async Task CreatePullRequestAsync_posts_expected_headers_and_payload_and_extracts_html_url(string repoUrl)
    {
        const string expectedPrUrl = "https://github.com/acme/agent-hub/pull/42";

        var handler = new RecordingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { html_url = expectedPrUrl, number = 42 }),
                    Encoding.UTF8,
                    "application/json")
            }));

        var service = new GitHubService(new HttpClient(handler));

        var prUrl = await service.CreatePullRequestAsync(
            repoUrl,
            token: "ghp_secret_token",
            headBranch: "agent/task-1/coder-try-1",
            baseBranch: "main",
            title: "Implement feature X",
            body: "Automated changes by AgentHub.");

        prUrl.ShouldBe(expectedPrUrl);

        handler.Requests.Count.ShouldBe(1);
        var req = handler.Requests[0];
        req.Method.ShouldBe(HttpMethod.Post);
        req.RequestUri!.ToString().ShouldBe("https://api.github.com/repos/acme/agent-hub/pulls");
        req.Headers.Authorization!.Scheme.ShouldBe("Bearer");
        req.Headers.Authorization.Parameter.ShouldBe("ghp_secret_token");
        req.Headers.UserAgent.ToString().ShouldContain("AgentHub");
        req.Headers.Accept.Select(a => a.MediaType).ShouldContain("application/vnd.github+json");

        using var payload = JsonDocument.Parse(handler.RequestBodies[0]!);
        var root = payload.RootElement;
        root.GetProperty("title").GetString().ShouldBe("Implement feature X");
        root.GetProperty("head").GetString().ShouldBe("agent/task-1/coder-try-1");
        root.GetProperty("base").GetString().ShouldBe("main");
        root.GetProperty("body").GetString().ShouldBe("Automated changes by AgentHub.");
    }

    // ---------- Error Status Codes ----------

    // Co testuje: rzucenie InvalidOperationException z kodem HTTP i treścią błędu przy odpowiedziach 401/422.
    // Po co: pozwala AgentRunner zapisać dokładną przyczynę niepowodzenia utworzenia PR w logach uruchomienia.
    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, 422, """{"message":"Validation Failed","errors":[{"message":"A pull request already exists"}]}""")]
    [InlineData(HttpStatusCode.Unauthorized, 401, """{"message":"Bad credentials"}""")]
    public async Task CreatePullRequestAsync_throws_InvalidOperationException_with_status_and_body_on_error(
        HttpStatusCode status, int expectedCode, string errorBody)
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(status)
            {
                Content = new StringContent(errorBody, Encoding.UTF8, "application/json")
            }));

        var service = new GitHubService(new HttpClient(handler));

        var ex = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.CreatePullRequestAsync(
                "https://github.com/acme/agent-hub",
                token: "ghp_bad",
                headBranch: "agent/fix",
                baseBranch: "main",
                title: "Fix bug",
                body: "Body"));

        ex.Message.ShouldContain($"({expectedCode})");
        ex.Message.ShouldContain(errorBody);
    }
}