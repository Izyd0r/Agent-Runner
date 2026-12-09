using System.Net.Http.Json;

public record CreatedIdResponse(Guid Id);

public record ProjectSummaryDto(
    Guid Id,
    string Name,
    string? Description,
    string? GitHubUrl,
    bool HasGitHubToken);

public record ProjectDetailDto(
    Guid Id,
    string Name,
    string? Description,
    string? GitHubUrl,
    bool HasGitHubToken,
    bool IsOwner,
    List<string> Permissions);

public record ProjectMemberDto(
    string UserId,
    string Email,
    string DisplayName,
    bool IsOwner,
    Guid? RoleId,
    string RoleName,
    string RoleColor);

public record RoleDto(
    Guid Id,
    string Name,
    string Color,
    bool IsDefault,
    List<string> Permissions);

/// <summary>
/// Metody pomocnicze dla testów integracyjnych projektów, ról oraz członków zespołu.
/// Ułatwiają szybkie tworzenie projektów, niezależnych klientów użytkowników z własnymi tokenami oraz niestandardowych ról RBAC.
/// </summary>
public static class ProjectHelper
{
    public static async Task<Guid> CreateProjectAsync(
        this HttpClient client,
        string name = "Test Project",
        string? description = "Description",
        string? gitHubUrl = null,
        string? gitHubToken = null)
    {
        var res = await client.PostAsJsonAsync("/api/projects", new
        {
            name,
            description,
            gitHubUrl,
            gitHubToken,
            clearGitHubToken = false
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<CreatedIdResponse>())!.Id;
    }

    public static async Task<(HttpClient Client, string Email, string UserId)> CreateUserClientAsync(
        this ApiFactory factory)
    {
        var email = AuthHelper.NewEmail();
        var client = factory.CreateClient();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();
        var tokens = await client.LoginForTokensAsync(email);
        client.UseBearer(tokens.AccessToken);

        var meRes = await client.GetAsync("/api/me");
        meRes.EnsureSuccessStatusCode();
        var me = await meRes.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        var userId = me!["id"].ToString()!;

        return (client, email, userId);
    }

    public static async Task<RoleDto> CreateRoleAsync(
        this HttpClient client,
        Guid projectId,
        string name,
        params string[] permissions)
    {
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/roles", new
        {
            name,
            color = "blue",
            permissions,
            isDefault = false
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<RoleDto>())!;
    }
}