using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

public static class Common
{
    private const string PermissionsKey = "AgentHub.ProjectPermissions";

    public static string UserId(this ClaimsPrincipal u) => u.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public static void SetProjectPermissions(this HttpContext ctx, ProjectPermission perms)
        => ctx.Items[PermissionsKey] = perms;

    public static ProjectPermission GetProjectPermissions(this HttpContext ctx)
        => ctx.Items.TryGetValue(PermissionsKey, out var val) && val is ProjectPermission p
            ? p
            : ProjectPermission.None;

    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, ProjectPermission required)
        where TBuilder : IEndpointConventionBuilder
        => builder.AddEndpointFilter(async (ctx, next) =>
        {
            var perms = ctx.HttpContext.GetProjectPermissions();
            return (perms & required) == required ? await next(ctx) : Results.Forbid();
        });
}

public class MemberFilter(AppDb db) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var http = ctx.HttpContext;
        var projectId = Guid.Parse((string)http.GetRouteValue("projectId")!);
        var userId = http.User.UserId();

        var member = await db.Members
            .Where(m => m.ProjectId == projectId && m.UserId == userId)
            .Select(m => new
            {
                m.IsOwner,
                Permissions = m.Role != null ? m.Role.Permissions : ProjectPermission.None
            })
            .FirstOrDefaultAsync();

        if (member is null) return Results.NotFound();

        http.SetProjectPermissions(member.IsOwner ? ProjectPermission.All : member.Permissions);
        return await next(ctx);
    }
}