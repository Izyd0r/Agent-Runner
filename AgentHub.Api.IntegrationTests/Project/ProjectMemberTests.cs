using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Projects;

/// <summary>
/// Testy integracyjne zarządzania członkami projektu (/api/projects/{projectId}/members/*).
/// Cel: weryfikacja zapraszania zarejestrowanych użytkowników (domyślne przypisanie roli Member, błędy 400/404/409),
/// zmiany lub usunięcia roli członka (fallback na "No Role"), usuwania członka z utratą dostępu do projektu
/// oraz ochrony właściciela projektu przed usunięciem lub zmianą roli.
/// </summary>
public class ProjectMemberTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // Co testuje: zaproszenie zarejestrowanego użytkownika bez podania roleId — automatyczne przypisanie domyślnej roli Member.
    // Po co: zapewnia bezkonfiguracyjne zapraszanie członków z bezpiecznym zestawem domyślnych uprawnień.
    [Fact]
    public async Task Invite_member_without_roleId_assigns_default_Member_role()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var (_, inviteeEmail, inviteeId) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var inviteRes = await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = $"  {inviteeEmail.ToUpperInvariant()}  " });

        inviteRes.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var members = (await owner.GetFromJsonAsync<List<ProjectMemberDto>>(
            $"/api/projects/{projectId}/members"))!;

        members.Count.ShouldBe(2);
        members[0].IsOwner.ShouldBeTrue();
        members[0].RoleName.ShouldBe("Owner");
        members[0].RoleColor.ShouldBe("teal");

        members[1].UserId.ShouldBe(inviteeId);
        members[1].IsOwner.ShouldBeFalse();
        members[1].RoleName.ShouldBe("Member");
        members[1].RoleColor.ShouldBe("blue");
    }

    // Co testuje: walidację zaproszeń: pusty e-mail (400), nieznany użytkownik (404), obca rola (400), duplikat członka (409).
    // Po co: chroni integralność relacji członkowskich i zapobiega przypisaniu roli z innego projektu.
    [Fact]
    public async Task Invite_member_validation_and_conflict_cases()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var otherProjectOwner = await factory.CreateAuthenticatedClientAsync();
        var (_, existingMemberEmail, _) = await factory.CreateUserClientAsync();

        var projectId = await owner.CreateProjectAsync();
        var otherProjectId = await otherProjectOwner.CreateProjectAsync();
        var foreignRole = await otherProjectOwner.CreateRoleAsync(otherProjectId, "Foreign");

        // Blank email -> 400
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members", new { email = "   " }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Unregistered email -> 404
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members", new { email = AuthHelper.NewEmail() }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Role from a different project -> 400
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = existingMemberEmail, roleId = foreignRole.Id }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // First valid invite -> 204; duplicate invite -> 409
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members", new { email = existingMemberEmail }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members", new { email = existingMemberEmail }))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    // Co testuje: zmianę roli członka (PATCH /role), wyczyszczenie roli (fallback na "No Role") i blokadę zmiany roli właściciela (400).
    // Po co: gwarantuje, że właściciel projektu nie może przypadkowo stracić kontroli administracyjnej.
    [Fact]
    public async Task Patch_member_role_updates_role_and_protects_owner()
    {
        var (owner, _, ownerId) = await factory.CreateUserClientAsync();
        var (_, memberEmail, memberId) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var customRole = await owner.CreateRoleAsync(projectId, "Maintainer", "EditProject");
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members", new { email = memberEmail }))
            .EnsureSuccessStatusCode();

        // Update member role -> 204
        var patchRes = await owner.PatchAsJsonAsync(
            $"/api/projects/{projectId}/members/{memberId}/role",
            new { roleId = customRole.Id });
        patchRes.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var members = (await owner.GetFromJsonAsync<List<ProjectMemberDto>>(
            $"/api/projects/{projectId}/members"))!;
        members.Single(m => m.UserId == memberId).RoleName.ShouldBe("Maintainer");

        // Unassign role (null) -> falls back to "No Role" / "gray"
        (await owner.PatchAsJsonAsync(
            $"/api/projects/{projectId}/members/{memberId}/role",
            new { roleId = (Guid?)null })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        members = (await owner.GetFromJsonAsync<List<ProjectMemberDto>>(
            $"/api/projects/{projectId}/members"))!;
        var updated = members.Single(m => m.UserId == memberId);
        updated.RoleName.ShouldBe("No Role");
        updated.RoleColor.ShouldBe("gray");

        // Changing owner's role -> 400
        (await owner.PatchAsJsonAsync(
            $"/api/projects/{projectId}/members/{ownerId}/role",
            new { roleId = customRole.Id })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // Co testuje: usunięcie zwykłego członka (z natychmiastową utratą dostępu do projektu) oraz ochronę właściciela (400).
    // Po co: weryfikuje natychmiastowe cofnięcie dostępu po usunięciu z zespołu i nieusuwalność właściciela.
    [Fact]
    public async Task Delete_member_removes_regular_member_and_protects_owner()
    {
        var (owner, _, ownerId) = await factory.CreateUserClientAsync();
        var (member, memberEmail, memberId) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members", new { email = memberEmail }))
            .EnsureSuccessStatusCode();

        // Cannot remove owner -> 400
        (await owner.DeleteAsync($"/api/projects/{projectId}/members/{ownerId}"))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Remove regular member -> 204
        (await owner.DeleteAsync($"/api/projects/{projectId}/members/{memberId}"))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Removed user loses access to project
        var accessAfterRemoval = await member.GetAsync($"/api/projects/{projectId}");
        accessAfterRemoval.StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }
}