using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using AgentHub.Api.Services;

public record CreateProject(string Name, string? Description, string? GitHubUrl, string? GitHubToken, bool ClearGitHubToken = false);
public record InviteRequest(string Email, Guid? RoleId = null);

public static class ProjectEndpoints
{
    private const string ProtectorPurpose = "AgentHub.Project.GitHubToken";

    public static void MapProjectEndpoints(this IEndpointRouteBuilder app)
    {
        var root = app.MapGroup("/api/projects").RequireAuthorization().WithTags("Projects");

        root.MapGet("/", async (AppDb db, ClaimsPrincipal u) =>
        {
            var uid = u.UserId();
            return await db.Projects
                .Where(p => p.Members.Any(m => m.UserId == uid))
                .OrderByDescending(p => p.CreatedAt)
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.Description,
                    p.GitHubUrl,
                    HasGitHubToken = p.EncryptedGitHubToken != null
                })
                .ToListAsync();
        });

        root.MapPost("/", async (CreateProject req, AppDb db, IDataProtectionProvider dp, ClaimsPrincipal u) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.BadRequest("Name is required");
            var protector = dp.CreateProtector(ProtectorPurpose);

            var p = new Project
            {
                Name = req.Name.Trim(),
                Description = req.Description,
                GitHubUrl = req.GitHubUrl,
                EncryptedGitHubToken = string.IsNullOrWhiteSpace(req.GitHubToken)
                    ? null
                    : protector.Protect(req.GitHubToken.Trim())
            };

            var defaultRole = new ProjectRole
            {
                ProjectId = p.Id,
                Name = "Member",
                Color = "blue",
                Permissions = ProjectPermission.DefaultMember,
                IsDefault = true
            };
            p.Roles.Add(defaultRole);
            p.Members.Add(new ProjectMember { UserId = u.UserId(), IsOwner = true });

            db.Projects.Add(p);
            await db.SaveChangesAsync();
            return Results.Created($"/api/projects/{p.Id}", new { p.Id });
        });

        // Everything below requires membership (MemberFilter populates effective ProjectPermission in HttpContext)
        var proj = root.MapGroup("/{projectId:guid}").AddEndpointFilter<MemberFilter>();

        proj.MapGet("/", async (Guid projectId, AppDb db, HttpContext http, ClaimsPrincipal u) =>
        {
            var uid = u.UserId();
            var isOwner = await db.Members.AnyAsync(m => m.ProjectId == projectId && m.UserId == uid && m.IsOwner);
            var permissions = RoleEndpoints.ToPermissionList(http.GetProjectPermissions());

            var p = await db.Projects.Where(x => x.Id == projectId)
                .Select(x => new
                {
                    x.Id,
                    x.Name,
                    x.Description,
                    x.GitHubUrl,
                    HasGitHubToken = x.EncryptedGitHubToken != null
                }).FirstAsync();

            return Results.Ok(new
            {
                p.Id,
                p.Name,
                p.Description,
                p.GitHubUrl,
                p.HasGitHubToken,
                isOwner,
                permissions
            });
        });

        proj.MapPut("/", async (Guid projectId, CreateProject req, AppDb db, IDataProtectionProvider dp) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.BadRequest("Name is required");
            var p = await db.Projects.FindAsync(projectId);
            p!.Name = req.Name.Trim();
            p.Description = req.Description;
            p.GitHubUrl = req.GitHubUrl;

            if (req.ClearGitHubToken)
            {
                p.EncryptedGitHubToken = null;
            }
            else if (!string.IsNullOrWhiteSpace(req.GitHubToken))
            {
                var protector = dp.CreateProtector(ProtectorPurpose);
                p.EncryptedGitHubToken = protector.Protect(req.GitHubToken.Trim());
            }

            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequirePermission(ProjectPermission.EditProject);

        proj.MapDelete("/", async (Guid projectId, AppDb db, ClaimsPrincipal u) =>
        {
            var uid = u.UserId();
            var isOwner = await db.Members.AnyAsync(m => m.ProjectId == projectId && m.UserId == uid && m.IsOwner);
            if (!isOwner) return Results.Forbid();
            await db.Projects.Where(p => p.Id == projectId).ExecuteDeleteAsync();
            return Results.NoContent();
        });

        proj.MapPost("/sync", async (Guid projectId, AppDb db, WorkspaceService ws, IDataProtectionProvider dp, CancellationToken ct) =>
        {
            var project = await db.Projects.FindAsync([projectId], ct);
            if (string.IsNullOrWhiteSpace(project?.GitHubUrl))
                return Results.BadRequest("Project has no GitHub URL.");

            string? token = null;
            if (!string.IsNullOrEmpty(project.EncryptedGitHubToken))
            {
                var protector = dp.CreateProtector(ProtectorPurpose);
                token = protector.Unprotect(project.EncryptedGitHubToken);
            }

            try
            {
                var (branch, commit) = await ws.SyncAsync(projectId, project.GitHubUrl, token, ct);
                return Results.Ok(new { defaultBranch = branch, commit });
            }
            catch (GitException ex) { return Results.Problem(ex.Message, statusCode: 502); }
            catch (ArgumentException ex) { return Results.BadRequest(ex.Message); }
        }).RequirePermission(ProjectPermission.SyncRepo);

        proj.MapGet("/members", async (Guid projectId, AppDb db) =>
            await db.Members.Where(m => m.ProjectId == projectId)
                .OrderByDescending(m => m.IsOwner)
                .ThenBy(m => m.User.DisplayName ?? m.User.Email)
                .Select(m => new
                {
                    m.UserId,
                    m.User.Email,
                    m.User.DisplayName,
                    m.IsOwner,
                    m.RoleId,
                    RoleName = m.IsOwner ? "Owner" : (m.Role != null ? m.Role.Name : "No Role"),
                    RoleColor = m.IsOwner ? "teal" : (m.Role != null ? m.Role.Color : "gray")
                }).ToListAsync());

        // Invite = add an already-registered user by email
        proj.MapPost("/members", async (Guid projectId, InviteRequest req, AppDb db) =>
        {
            var normalized = req.Email?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(normalized)) return Results.BadRequest("Email is required");

            var user = await db.Users.FirstOrDefaultAsync(x => x.NormalizedEmail == normalized);
            if (user is null) return Results.NotFound("User must register first");
            if (await db.Members.AnyAsync(m => m.ProjectId == projectId && m.UserId == user.Id))
                return Results.Conflict("Already a member");

            Guid? roleId = req.RoleId;
            if (roleId is not null)
            {
                if (!await db.Roles.AnyAsync(r => r.Id == roleId && r.ProjectId == projectId))
                    return Results.BadRequest("Role not found in this project");
            }
            else
            {
                roleId = await db.Roles
                    .Where(r => r.ProjectId == projectId && r.IsDefault)
                    .Select(r => (Guid?)r.Id)
                    .FirstOrDefaultAsync();
            }

            db.Members.Add(new ProjectMember
            {
                ProjectId = projectId,
                UserId = user.Id,
                IsOwner = false,
                RoleId = roleId
            });
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequirePermission(ProjectPermission.InviteMembers);

        proj.MapPatch("/members/{userId}/role", async (Guid projectId, string userId, AssignMemberRole req, AppDb db) =>
        {
            var member = await db.Members.FirstOrDefaultAsync(m => m.ProjectId == projectId && m.UserId == userId);
            if (member is null) return Results.NotFound();
            if (member.IsOwner) return Results.BadRequest("Cannot change the project owner's role.");

            if (req.RoleId is not null && !await db.Roles.AnyAsync(r => r.Id == req.RoleId && r.ProjectId == projectId))
                return Results.BadRequest("Role not found in this project");

            member.RoleId = req.RoleId;
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequirePermission(ProjectPermission.ManageRoles);

        proj.MapDelete("/members/{userId}", async (Guid projectId, string userId, AppDb db) =>
        {
            var member = await db.Members.FirstOrDefaultAsync(m => m.ProjectId == projectId && m.UserId == userId);
            if (member is null) return Results.NotFound();
            if (member.IsOwner) return Results.BadRequest("Cannot remove the project owner.");

            db.Members.Remove(member);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequirePermission(ProjectPermission.InviteMembers);

        // Feature modules plug into the same protected group
        proj.MapRoleEndpoints();
        proj.MapTaskEndpoints();
        proj.MapAgentEndpoints();
        proj.MapRunEndpoints();
        proj.MapColumnEndpoints();
    }
}