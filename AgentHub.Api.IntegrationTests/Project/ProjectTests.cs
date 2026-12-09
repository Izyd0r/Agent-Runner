using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Projects;

/// <summary>
/// Testy integracyjne cyklu życia projektów (/api/projects/*).
/// Cel: weryfikacja tworzenia projektu (właściciel + domyślna rola), izolacji listy projektów między użytkownikami,
/// cyklu życia szyfrowanego tokena GitHub PAT (zachowanie lub wyczyszczenie), blokady usuwania przez nie-właściciela (403)
/// oraz synchronizacji repozytorium GitHub (/sync) z lokalnym bare-repo przez GIT_CONFIG_*.
/// </summary>
public class ProjectTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // ---------- Create & List ----------

    // Co testuje: utworzenie projektu (201), przypisanie twórcy jako Owner oraz ustawienie flagi HasGitHubToken bez wycieku samego PAT.
    // Po co: weryfikuje bezpieczne przechowywanie sekretu GitHub PAT po stronie serwera.
    [Fact]
    public async Task Create_project_returns_201_and_sets_owner_and_default_role()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "  AgentHub Core  ",
            description = "Main repo",
            gitHubUrl = "https://github.com/acme/agenthub",
            gitHubToken = "ghp_secret_token",
            clearGitHubToken = false
        });

        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await res.Content.ReadFromJsonAsync<CreatedIdResponse>())!;
        res.Headers.Location!.ToString().ShouldBe($"/api/projects/{created.Id}");

        var detailRes = await client.GetAsync($"/api/projects/{created.Id}");
        detailRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var detail = (await detailRes.Content.ReadFromJsonAsync<ProjectDetailDto>())!;
        detail.Name.ShouldBe("AgentHub Core");
        detail.Description.ShouldBe("Main repo");
        detail.GitHubUrl.ShouldBe("https://github.com/acme/agenthub");
        detail.HasGitHubToken.ShouldBeTrue();
        detail.IsOwner.ShouldBeTrue();
        detail.Permissions.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Create_project_with_blank_name_returns_400()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "   ",
            description = (string?)null,
            gitHubUrl = (string?)null,
            gitHubToken = (string?)null
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task List_projects_returns_only_caller_projects_ordered_newest_first()
    {
        var userA = await factory.CreateAuthenticatedClientAsync();
        var userB = await factory.CreateAuthenticatedClientAsync();

        var firstId = await userA.CreateProjectAsync("First Project");
        var secondId = await userA.CreateProjectAsync("Second Project");
        var otherUserProjectId = await userB.CreateProjectAsync("User B Project");

        var list = (await userA.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects"))!;

        list.Select(p => p.Id).ShouldBe([secondId, firstId]);
        list.ShouldNotContain(p => p.Id == otherUserProjectId);
    }

    // Co testuje: brak dostępu do szczegółów projektu dla użytkownika spoza listy członków (403/404).
    // Po co: weryfikuje działanie filtru MemberFilter chroniącego prywatne projekty i repozytoria.
    [Fact]
    public async Task Non_member_cannot_access_project()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var outsider = await factory.CreateAuthenticatedClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var res = await outsider.GetAsync($"/api/projects/{projectId}");

        res.StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    // ---------- Update & Token Lifecycle ----------

    // Co testuje: zachowanie zaszyfrowanego tokena PAT przy edycji innych pól oraz jego usunięcie przy clearGitHubToken=true.
    // Po co: użytkownik nie musi wpisywać tokena przy każdej edycji opisu, ale może go jawnie odwołać.
    [Fact]
    public async Task Update_project_preserves_existing_token_unless_replaced_or_cleared()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync(
            name: "Initial",
            gitHubUrl: "https://github.com/acme/repo",
            gitHubToken: "ghp_initial");

        // 1. Update name without passing a new token -> token stays intact
        var keepTokenRes = await client.PutAsJsonAsync($"/api/projects/{projectId}", new
        {
            name = "Renamed",
            description = "Updated desc",
            gitHubUrl = "https://github.com/acme/repo",
            gitHubToken = (string?)null,
            clearGitHubToken = false
        });
        keepTokenRes.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var afterRename = (await client.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{projectId}"))!;
        afterRename.Name.ShouldBe("Renamed");
        afterRename.HasGitHubToken.ShouldBeTrue();

        // 2. Clear token explicitly
        var clearTokenRes = await client.PutAsJsonAsync($"/api/projects/{projectId}", new
        {
            name = "Renamed",
            description = "Updated desc",
            gitHubUrl = "https://github.com/acme/repo",
            gitHubToken = (string?)null,
            clearGitHubToken = true
        });
        clearTokenRes.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var afterClear = (await client.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{projectId}"))!;
        afterClear.HasGitHubToken.ShouldBeFalse();
    }

    [Fact]
    public async Task Member_without_EditProject_permission_gets_403_on_update()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var (member, memberEmail, _) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var readOnlyRole = await owner.CreateRoleAsync(projectId, "Viewer"); // zero permissions
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = memberEmail, roleId = readOnlyRole.Id })).EnsureSuccessStatusCode();

        var res = await member.PutAsJsonAsync($"/api/projects/{projectId}", new
        {
            name = "Hacked Name",
            description = (string?)null,
            gitHubUrl = (string?)null,
            gitHubToken = (string?)null
        });

        res.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    // ---------- Delete ----------

    // Co testuje: wyłączność właściciela (IsOwner) na usuwanie projektu — nawet rola z pełnymi uprawnieniami dostaje 403.
    // Po co: chroni projekt przed przypadkowym lub złośliwym usunięciem przez innego członka zespołu.
    [Fact]
    public async Task Non_owner_member_cannot_delete_project_even_with_all_permissions()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var (member, memberEmail, _) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var allPerms = (await owner.GetFromJsonAsync<List<string>>($"/api/projects/{projectId}/permissions"))!;
        var adminRole = await owner.CreateRoleAsync(projectId, "Admin", [.. allPerms]);
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = memberEmail, roleId = adminRole.Id })).EnsureSuccessStatusCode();

        var memberDelete = await member.DeleteAsync($"/api/projects/{projectId}");
        memberDelete.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var ownerDelete = await owner.DeleteAsync($"/api/projects/{projectId}");
        ownerDelete.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var list = (await owner.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects"))!;
        list.ShouldNotContain(p => p.Id == projectId);
    }

    // ---------- Sync ----------

    [Fact]
    public async Task Sync_without_github_url_returns_400()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync(gitHubUrl: null);

        var res = await client.PostAsync($"/api/projects/{projectId}/sync", null);

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Sync_with_invalid_github_url_returns_400()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync(gitHubUrl: "https://gitlab.com/acme/repo");

        var res = await client.PostAsync($"/api/projects/{projectId}/sync", null);

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // Co testuje: klonowanie repozytorium przez POST /sync i odczyt domyślnej gałęzi oraz SHA commita (z przekierowaniem na lokalny bare-repo).
    // Po co: potwierdza pełną integrację endpointu /sync z WorkspaceService i narzędziem git w odizolowanym środowisku.
    [Fact]
    public async Task Sync_clones_and_returns_default_branch_and_commit_sha()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "agenthub-git-remote-" + Guid.NewGuid());
        var bareRemote = Path.Combine(tempRoot, "remote.git");
        var seedWork = Path.Combine(tempRoot, "seed");
        Directory.CreateDirectory(bareRemote);
        Directory.CreateDirectory(seedWork);

        var fakeGitHubUrl = $"https://github.com/test-org/repo-{Guid.NewGuid():N}.git";

        // Redirect fakeGitHubUrl to our local bare repo via process-level Git config
        var prevCount = Environment.GetEnvironmentVariable("GIT_CONFIG_COUNT");
        var idx = int.TryParse(prevCount, out var c) ? c : 0;
        Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", (idx + 1).ToString());
        Environment.SetEnvironmentVariable($"GIT_CONFIG_KEY_{idx}", $"url.{bareRemote.Replace('\\', '/')}.insteadOf");
        Environment.SetEnvironmentVariable($"GIT_CONFIG_VALUE_{idx}", fakeGitHubUrl);

        try
        {
            await RunGitAsync(bareRemote, "init", "--bare", "--initial-branch=main");
            await RunGitAsync(seedWork, "init", "--initial-branch=main");
            await RunGitAsync(seedWork, "config", "user.email", "test@local");
            await RunGitAsync(seedWork, "config", "user.name", "Test");
            await File.WriteAllTextAsync(Path.Combine(seedWork, "README.md"), "# Hello");
            await RunGitAsync(seedWork, "add", ".");
            await RunGitAsync(seedWork, "commit", "-m", "initial");
            await RunGitAsync(seedWork, "remote", "add", "origin", bareRemote);
            await RunGitAsync(seedWork, "push", "-u", "origin", "main");
            var expectedSha = await RunGitAsync(seedWork, "rev-parse", "HEAD");

            var client = await factory.CreateAuthenticatedClientAsync();
            var projectId = await client.CreateProjectAsync(gitHubUrl: fakeGitHubUrl, gitHubToken: null);

            var res = await client.PostAsync($"/api/projects/{projectId}/sync", null);

            res.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = (await res.Content.ReadFromJsonAsync<SyncResult>())!;
            body.DefaultBranch.ShouldBe("main");
            body.Commit.ShouldBe(expectedSha);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", prevCount);
            Environment.SetEnvironmentVariable($"GIT_CONFIG_KEY_{idx}", null);
            Environment.SetEnvironmentVariable($"GIT_CONFIG_VALUE_{idx}", null);
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    private record SyncResult(string DefaultBranch, string Commit);

    private static async Task<string> RunGitAsync(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = await p.StandardOutput.ReadToEndAsync();
        var stderr = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new Exception($"git failed: {stderr}");
        return stdout.Trim();
    }
}