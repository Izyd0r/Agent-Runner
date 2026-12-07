using Microsoft.EntityFrameworkCore;

public record RoleInput(string Name, string? Color, List<string> Permissions, bool IsDefault = false);
public record AssignMemberRole(Guid? RoleId);

public static class RoleEndpoints
{
    static readonly HashSet<string> Colors =
        ["gray", "blue", "yellow", "teal", "violet", "red", "orange", "pink"];

    public static ProjectPermission ParsePermissions(IEnumerable<string>? names)
    {
        var mask = ProjectPermission.None;
        if (names is null) return mask;
        foreach (var n in names)
        {
            if (Enum.TryParse<ProjectPermission>(n, ignoreCase: true, out var flag)
                && Enum.IsDefined(flag)
                && flag != ProjectPermission.All
                && flag != ProjectPermission.DefaultMember)
            {
                mask |= flag;
            }
        }
        return mask;
    }

    public static List<string> ToPermissionList(ProjectPermission mask) =>
        Enum.GetValues<ProjectPermission>()
            .Where(p => p != ProjectPermission.None && p != ProjectPermission.All && p != ProjectPermission.DefaultMember && mask.HasFlag(p))
            .Select(p => p.ToString())
            .ToList();

    public static void MapRoleEndpoints(this IEndpointRouteBuilder proj)
    {
        // Catalog of all available permission flags for the frontend UI
        proj.MapGet("/permissions", () =>
            Enum.GetValues<ProjectPermission>()
                .Where(p => p != ProjectPermission.None && p != ProjectPermission.All && p != ProjectPermission.DefaultMember)
                .Select(p => p.ToString())
                .ToList()
        ).WithTags("Roles");

        var g = proj.MapGroup("/roles").WithTags("Roles");

        g.MapGet("/", async (Guid projectId, AppDb db) =>
        {
            var roles = await db.Roles.Where(r => r.ProjectId == projectId).OrderBy(r => r.Name).ToListAsync();
            return roles.Select(r => new
            {
                r.Id,
                r.Name,
                r.Color,
                r.IsDefault,
                Permissions = ToPermissionList(r.Permissions)
            });
        });

        g.MapPost("/", async (Guid projectId, RoleInput req, AppDb db) =>
        {
            var name = req.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest("Role name is required.");
            if (name.Length > 32) return Results.BadRequest("Role name is too long (max 32).");
            var color = req.Color ?? "gray";
            if (!Colors.Contains(color)) return Results.BadRequest("Unknown color.");

            if (await db.Roles.AnyAsync(r => r.ProjectId == projectId && r.Name == name))
                return Results.Conflict("A role with this name already exists.");

            if (req.IsDefault)
            {
                await db.Roles.Where(r => r.ProjectId == projectId && r.IsDefault)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.IsDefault, false));
            }

            var role = new ProjectRole
            {
                ProjectId = projectId,
                Name = name,
                Color = color,
                Permissions = ParsePermissions(req.Permissions),
                IsDefault = req.IsDefault
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync();

            return Results.Created($"/api/projects/{projectId}/roles/{role.Id}", new
            {
                role.Id,
                role.Name,
                role.Color,
                role.IsDefault,
                Permissions = ToPermissionList(role.Permissions)
            });
        }).RequirePermission(ProjectPermission.ManageRoles);

        g.MapPut("/{roleId:guid}", async (Guid projectId, Guid roleId, RoleInput req, AppDb db) =>
        {
            var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == roleId && r.ProjectId == projectId);
            if (role is null) return Results.NotFound();

            var name = req.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest("Role name is required.");
            var color = req.Color ?? "gray";
            if (!Colors.Contains(color)) return Results.BadRequest("Unknown color.");

            if (await db.Roles.AnyAsync(r => r.ProjectId == projectId && r.Id != roleId && r.Name == name))
                return Results.Conflict("A role with this name already exists.");

            if (req.IsDefault)
            {
                await db.Roles.Where(r => r.ProjectId == projectId && r.Id != roleId && r.IsDefault)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.IsDefault, false));
            }

            role.Name = name;
            role.Color = color;
            role.Permissions = ParsePermissions(req.Permissions);
            role.IsDefault = req.IsDefault;
            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                role.Id,
                role.Name,
                role.Color,
                role.IsDefault,
                Permissions = ToPermissionList(role.Permissions)
            });
        }).RequirePermission(ProjectPermission.ManageRoles);

        g.MapDelete("/{roleId:guid}", async (Guid projectId, Guid roleId, AppDb db) =>
        {
            var n = await db.Roles.Where(r => r.Id == roleId && r.ProjectId == projectId).ExecuteDeleteAsync();
            return n == 0 ? Results.NotFound() : Results.NoContent();
        }).RequirePermission(ProjectPermission.ManageRoles);
    }
}