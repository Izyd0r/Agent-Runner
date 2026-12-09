using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Roles;

/// <summary>
/// Testy integracyjne niestandardowych ról RBAC (/api/projects/{projectId}/roles/* i /permissions).
/// Cel: weryfikacja listy dostępnych flag uprawnień (bez meta-flag None/All/DefaultMember), CRUD ról,
/// przełączania domyślnej roli (isDefault), walidacji kolorów/długości nazwy, egzekwowania unikalności (409)
/// i kontroli dostępu ManageRoles (403).
/// </summary>
public class RoleTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // ---------- GET /permissions ----------

    // Co testuje: zwracanie listy przypisywalnych uprawnień bez meta-flag (None, All, DefaultMember).
    // Po co: zasila formularz tworzenia ról na frontendzie wyłącznie legalnymi uprawnieniami.
    [Fact]
    public async Task Get_permissions_returns_assignable_flags_excluding_meta_values()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res = await client.GetAsync($"/api/projects/{projectId}/permissions");

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var perms = (await res.Content.ReadFromJsonAsync<List<string>>())!;
        perms.ShouldNotBeEmpty();
        perms.ShouldNotContain("None");
        perms.ShouldNotContain("All");
        perms.ShouldNotContain("DefaultMember");
        perms.ShouldContain("ManageRoles");
        perms.ShouldContain("CreateTasks");
    }

    // ---------- GET /roles ----------

    [Fact]
    public async Task Get_roles_returns_default_Member_role_sorted_alphabetically()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        await client.CreateRoleAsync(projectId, "Admin", "ManageRoles");
        await client.CreateRoleAsync(projectId, "Viewer");

        var res = await client.GetAsync($"/api/projects/{projectId}/roles");

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var roles = (await res.Content.ReadFromJsonAsync<List<RoleDto>>())!;
        roles.Select(r => r.Name).ShouldBe(["Admin", "Member", "Viewer"]);
        roles.Single(r => r.Name == "Member").IsDefault.ShouldBeTrue();
    }

    // ---------- POST /roles ----------

    // Co testuje: tworzenie roli, przycinanie nazwy, domyślny kolor "gray" i ignorowanie nieznanych lub eskalujących uprawnień ("All").
    // Po co: chroni przed wstrzyknięciem nadmiarowych uprawnień podczas tworzenia roli przez API.
    [Fact]
    public async Task Create_role_returns_201_trims_name_defaults_color_and_ignores_unknown_permissions()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/roles", new
        {
            name = "  QA Lead  ",
            color = (string?)null,
            permissions = new[] { "createtasks", "EditTasks", "All", "NotARealPermission" },
            isDefault = false
        });

        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await res.Content.ReadFromJsonAsync<RoleDto>())!;
        res.Headers.Location!.ToString().ShouldBe($"/api/projects/{projectId}/roles/{created.Id}");
        created.Name.ShouldBe("QA Lead");
        created.Color.ShouldBe("gray");
        created.IsDefault.ShouldBeFalse();
        created.Permissions.ShouldBe(["CreateTasks", "EditTasks"], ignoreOrder: true);
    }

    // Co testuje: przełączanie flagi isDefault — ustawienie jej na nowej roli czyści ją na roli Member.
    // Po co: w projekcie zawsze powinna istnieć co najwyżej jedna rola domyślna dla nowo zapraszanych osób.
    [Fact]
    public async Task Create_role_with_isDefault_true_clears_previous_default_role()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/roles", new
        {
            name = "Contributor",
            color = "teal",
            permissions = new[] { "CreateTasks" },
            isDefault = true
        });

        res.StatusCode.ShouldBe(HttpStatusCode.Created);

        var roles = (await client.GetFromJsonAsync<List<RoleDto>>(
            $"/api/projects/{projectId}/roles"))!;
        roles.Single(r => r.Name == "Member").IsDefault.ShouldBeFalse();
        roles.Single(r => r.Name == "Contributor").IsDefault.ShouldBeTrue();
    }

    [Theory]
    [InlineData("", "blue")]
    [InlineData("   ", "blue")]
    [InlineData("123456789012345678901234567890123", "blue")] // 33 chars (max 32)
    [InlineData("Valid Role", "chartreuse")]
    public async Task Create_role_with_invalid_input_returns_400(string name, string color)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/roles", new
        {
            name,
            color,
            permissions = Array.Empty<string>(),
            isDefault = false
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // Co testuje: wymuszenie unikalności nazwy roli w ramach projektu (HTTP 409 Conflict).
    // Po co: weryfikuje obsługę unikalnego indeksu AppDb (ProjectId, Name) i spójność z UI.
    [Fact]
    public async Task Create_duplicate_role_name_returns_409()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        await client.CreateRoleAsync(projectId, "Reviewer");

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/roles", new
        {
            name = "  Reviewer  ",
            color = "blue",
            permissions = Array.Empty<string>(),
            isDefault = false
        });

        res.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    // ---------- PUT /roles/{roleId} ----------

    [Fact]
    public async Task Update_role_updates_fields_and_switches_default_flag()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var created = await client.CreateRoleAsync(projectId, "Junior", "CreateTasks");

        var res = await client.PutAsJsonAsync($"/api/projects/{projectId}/roles/{created.Id}", new
        {
            name = "  Senior  ",
            color = "violet",
            permissions = new[] { "CreateTasks", "EditTasks", "DeleteTasks" },
            isDefault = true
        });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await res.Content.ReadFromJsonAsync<RoleDto>())!;
        updated.Name.ShouldBe("Senior");
        updated.Color.ShouldBe("violet");
        updated.IsDefault.ShouldBeTrue();
        updated.Permissions.ShouldBe(["CreateTasks", "EditTasks", "DeleteTasks"], ignoreOrder: true);

        var all = (await client.GetFromJsonAsync<List<RoleDto>>(
            $"/api/projects/{projectId}/roles"))!;
        all.Single(r => r.Name == "Member").IsDefault.ShouldBeFalse();
    }

    [Fact]
    public async Task Update_role_validation_conflict_and_cross_project_cases()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var roleA = await client.CreateRoleAsync(projectId, "RoleA");
        await client.CreateRoleAsync(projectId, "RoleB");
        var foreignRole = await client.CreateRoleAsync(otherProjectId, "ForeignRole");

        // Foreign role ID -> 404
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/roles/{foreignRole.Id}", new
        {
            name = "Updated",
            color = "blue",
            permissions = Array.Empty<string>()
        })).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Duplicate name within project -> 409
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/roles/{roleA.Id}", new
        {
            name = "RoleB",
            color = "blue",
            permissions = Array.Empty<string>()
        })).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Blank name -> 400
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/roles/{roleA.Id}", new
        {
            name = "   ",
            color = "blue",
            permissions = Array.Empty<string>()
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Unknown color -> 400
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/roles/{roleA.Id}", new
        {
            name = "RoleA",
            color = "magenta",
            permissions = Array.Empty<string>()
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- DELETE /roles/{roleId} ----------

    [Fact]
    public async Task Delete_role_returns_204_and_404_for_missing_or_foreign_role()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var role = await client.CreateRoleAsync(projectId, "Temporary");
        var foreignRole = await client.CreateRoleAsync(otherProjectId, "Foreign");

        // Foreign role -> 404
        (await client.DeleteAsync($"/api/projects/{projectId}/roles/{foreignRole.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Own role -> 204, then 404 on repeat
        (await client.DeleteAsync($"/api/projects/{projectId}/roles/{role.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await client.DeleteAsync($"/api/projects/{projectId}/roles/{role.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- Authorization ----------

    // Co testuje: egzekwowanie uprawnienia ManageRoles (odczyt 200, tworzenie/edycja/usuwanie 403).
    // Po co: zapobiega modyfikacji ról i uprawnień przez nieuprawnionych członków zespołu.
    [Fact]
    public async Task Member_without_ManageRoles_can_read_roles_but_gets_403_on_mutations()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var (member, memberEmail, _) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var viewerRole = await owner.CreateRoleAsync(projectId, "Viewer"); // no ManageRoles
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = memberEmail, roleId = viewerRole.Id })).EnsureSuccessStatusCode();

        // GET /permissions and GET /roles are allowed
        (await member.GetAsync($"/api/projects/{projectId}/permissions"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await member.GetAsync($"/api/projects/{projectId}/roles"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // POST, PUT, DELETE -> 403
        (await member.PostAsJsonAsync($"/api/projects/{projectId}/roles", new
        {
            name = "Blocked",
            color = "blue",
            permissions = Array.Empty<string>()
        })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await member.PutAsJsonAsync($"/api/projects/{projectId}/roles/{viewerRole.Id}", new
        {
            name = "Blocked",
            color = "blue",
            permissions = Array.Empty<string>()
        })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await member.DeleteAsync($"/api/projects/{projectId}/roles/{viewerRole.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}