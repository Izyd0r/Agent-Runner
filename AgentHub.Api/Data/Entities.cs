using Microsoft.AspNetCore.Identity;

[Flags]
public enum ProjectPermission
{
    None = 0,

    // Tasks & Board
    CreateTasks = 1 << 0,
    EditTasks = 1 << 1,
    MoveTasks = 1 << 2,
    DeleteTasks = 1 << 3,
    ManageColumns = 1 << 4,

    // Agents & Runs
    RunAgents = 1 << 5,
    ManageAgents = 1 << 6,

    // Project Administration
    SyncRepo = 1 << 7,
    InviteMembers = 1 << 8,
    EditProject = 1 << 9,
    ManageRoles = 1 << 10,

    DefaultMember = CreateTasks | EditTasks | MoveTasks | RunAgents,
    All = CreateTasks | EditTasks | MoveTasks | DeleteTasks | ManageColumns
        | RunAgents | ManageAgents | SyncRepo | InviteMembers | EditProject | ManageRoles
}

public class ProjectRole
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "gray";
    public ProjectPermission Permissions { get; set; } = ProjectPermission.DefaultMember;
    public bool IsDefault { get; set; } // assigned automatically to newly invited members
}

public class ProjectMember
{
    public Guid ProjectId { get; set; }
    public string UserId { get; set; } = "";
    public AppUser User { get; set; } = null!;
    public bool IsOwner { get; set; }
    public Guid? RoleId { get; set; }
    public ProjectRole? Role { get; set; }
}

public class AppUser : IdentityUser
{
    public string? DisplayName { get; set; }
    public string? GitHubUsername { get; set; }
    public string? RoleTitle { get; set; }
}

public enum RunStatus { Queued, Running, Succeeded, Failed }

public class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? GitHubUrl { get; set; }
    public string? EncryptedGitHubToken { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<ProjectMember> Members { get; set; } = [];
    public List<ProjectRole> Roles { get; set; } = [];
}

public class BoardColumn
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "gray"; // Mantine color name
    public int Position { get; set; }
    public bool IsReviewTarget { get; set; }    // successful agent runs move their task here

    public static List<BoardColumn> Defaults(Guid projectId) =>
    [
        new() { ProjectId = projectId, Name = "To Do",       Color = "gray",   Position = 1 },
        new() { ProjectId = projectId, Name = "In Progress", Color = "blue",   Position = 2 },
        new() { ProjectId = projectId, Name = "In Review",   Color = "yellow", Position = 3, IsReviewTarget = true },
        new() { ProjectId = projectId, Name = "Done",        Color = "teal",   Position = 4 },
    ];
}

public class Agent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Model { get; set; } = "llama3.1";
    public string SystemPrompt { get; set; } = "";
    public double Temperature { get; set; } = 0.2;
}

public class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public Guid ColumnId { get; set; }
    public int Position { get; set; }
    public string? AssigneeUserId { get; set; }
    public Guid? AssigneeAgentId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AgentRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TaskId { get; set; }
    public Guid AgentId { get; set; }
    public RunStatus Status { get; set; } = RunStatus.Queued;
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    public string? Branch { get; set; }
    public string? PullRequestUrl { get; set; }
}

public class AgentRunLog
{
    public long Id { get; set; }
    public Guid RunId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string Kind { get; set; } = "info"; // info | tool_call | tool_result | message | error
    public string Message { get; set; } = "";
}