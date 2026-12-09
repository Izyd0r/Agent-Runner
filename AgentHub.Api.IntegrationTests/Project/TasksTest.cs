using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Tasks;

/// <summary>
/// Testy integracyjne zadań na tablicy Kanban (/api/projects/{projectId}/tasks/*).
/// Cel: weryfikacja domyślnego umieszczania w pierwszej kolumnie, przypisywania do człowieka lub agenta (z wykluczeniem obu naraz),
/// przenoszenia zadań między kolumnami (PATCH /move), walidacji odwołań międzyprojektowych (400/404)
/// oraz egzekwowania uprawnień RBAC (CreateTasks, EditTasks, MoveTasks, DeleteTasks).
/// </summary>
public class TaskTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record ColumnDto(Guid Id, string Name, string Color, int Position, bool IsReviewTarget);
    private record AgentDto(Guid Id, Guid ProjectId, string Name, string Model, string SystemPrompt, double Temperature);
    private record TaskDto(
        Guid Id,
        Guid ProjectId,
        string Title,
        string? Description,
        Guid ColumnId,
        int Position,
        string? AssigneeUserId,
        Guid? AssigneeAgentId,
        DateTime CreatedAt);

    // ---------- POST & GET ----------

    // Co testuje: tworzenie zadania w domyślnej pierwszej kolumnie tablicy z rosnącą wartością Position.
    // Po co: gwarantuje spójne układanie nowo dodanych kart Kanban na górze/dole pierwszej kolumny.
    [Fact]
    public async Task Create_task_defaults_to_first_column_and_increments_position()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res1 = await client.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "First Task",
            description = "Details",
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null,
            columnId = (Guid?)null
        });
        res1.StatusCode.ShouldBe(HttpStatusCode.Created);
        var task1 = (await res1.Content.ReadFromJsonAsync<TaskDto>())!;
        res1.Headers.Location!.ToString().ShouldBe($"/api/projects/{projectId}/tasks/{task1.Id}");

        var res2 = await client.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "Second Task",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null,
            columnId = (Guid?)null
        });
        res2.StatusCode.ShouldBe(HttpStatusCode.Created);
        var task2 = (await res2.Content.ReadFromJsonAsync<TaskDto>())!;

        var cols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;

        task1.ProjectId.ShouldBe(projectId);
        task1.Title.ShouldBe("First Task");
        task1.Description.ShouldBe("Details");
        task1.ColumnId.ShouldBe(cols[0].Id);
        task1.Position.ShouldBe(1);

        task2.ColumnId.ShouldBe(cols[0].Id);
        task2.Position.ShouldBe(2);
    }

    [Fact]
    public async Task Create_task_supports_explicit_column_and_member_or_agent_assignee()
    {
        var (owner, _, ownerId) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var cols = (await owner.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var targetCol = cols[1];
        var agent = await CreateAgentAsync(owner, projectId, "Coder Agent");

        var memberTaskRes = await owner.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "Human Task",
            description = (string?)null,
            assigneeUserId = ownerId,
            assigneeAgentId = (Guid?)null,
            columnId = targetCol.Id
        });
        memberTaskRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var memberTask = (await memberTaskRes.Content.ReadFromJsonAsync<TaskDto>())!;
        memberTask.ColumnId.ShouldBe(targetCol.Id);
        memberTask.AssigneeUserId.ShouldBe(ownerId);
        memberTask.AssigneeAgentId.ShouldBeNull();

        var agentTaskRes = await owner.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "Agent Task",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = agent.Id,
            columnId = targetCol.Id
        });
        agentTaskRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var agentTask = (await agentTaskRes.Content.ReadFromJsonAsync<TaskDto>())!;
        agentTask.AssigneeUserId.ShouldBeNull();
        agentTask.AssigneeAgentId.ShouldBe(agent.Id);
    }

    // Co testuje: walidację tworzenia zadania — zakaz pustego tytułu, podwójnego przypisania (człowiek+agent) oraz obcych ID (400).
    // Po co: utrzymuje jednoznaczność wykonawcy zadania oraz izolację odwołań wewnątrz jednego projektu.
    [Fact]
    public async Task Create_task_validation_cases_return_400()
    {
        var (owner, _, ownerId) = await factory.CreateUserClientAsync();
        var (_, _, outsiderId) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();
        var otherProjectId = await owner.CreateProjectAsync();

        var agent = await CreateAgentAsync(owner, projectId, "Local Agent");
        var foreignAgent = await CreateAgentAsync(owner, otherProjectId, "Foreign Agent");
        var foreignCols = (await owner.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{otherProjectId}/columns"))!;

        // Blank title -> 400
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "   ",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null,
            columnId = (Guid?)null
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Both human and agent assigned -> 400
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "Both Assignees",
            description = (string?)null,
            assigneeUserId = ownerId,
            assigneeAgentId = agent.Id,
            columnId = (Guid?)null
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // AssigneeUserId is not a member of this project -> 400
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "Outsider Assignee",
            description = (string?)null,
            assigneeUserId = outsiderId,
            assigneeAgentId = (Guid?)null,
            columnId = (Guid?)null
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // AssigneeAgentId belongs to another project -> 400
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "Foreign Agent Assignee",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = foreignAgent.Id,
            columnId = (Guid?)null
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // ColumnId belongs to another project -> 400
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "Foreign Column",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null,
            columnId = foreignCols[0].Id
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Get_tasks_returns_only_project_tasks_ordered_by_position()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var t1 = await CreateTaskAsync(client, projectId, "Task 1");
        var t2 = await CreateTaskAsync(client, projectId, "Task 2");
        var otherTask = await CreateTaskAsync(client, otherProjectId, "Other Project Task");

        var list = (await client.GetFromJsonAsync<List<TaskDto>>(
            $"/api/projects/{projectId}/tasks"))!;

        list.Select(t => t.Id).ShouldBe([t1.Id, t2.Id]);
        list.ShouldNotContain(t => t.Id == otherTask.Id);
    }

    // ---------- PUT /{id} ----------

    [Fact]
    public async Task Update_task_updates_fields_and_switches_assignee()
    {
        var (owner, _, ownerId) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();
        var agent = await CreateAgentAsync(owner, projectId, "Reviewer Agent");
        var task = await CreateTaskAsync(owner, projectId, "Original Title", assigneeUserId: ownerId);

        var res = await owner.PutAsJsonAsync($"/api/projects/{projectId}/tasks/{task.Id}", new
        {
            title = "Updated Title",
            description = "New description",
            assigneeUserId = (string?)null,
            assigneeAgentId = agent.Id
        });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await res.Content.ReadFromJsonAsync<TaskDto>())!;
        updated.Title.ShouldBe("Updated Title");
        updated.Description.ShouldBe("New description");
        updated.AssigneeUserId.ShouldBeNull();
        updated.AssigneeAgentId.ShouldBe(agent.Id);
    }

    [Fact]
    public async Task Update_task_returns_404_for_foreign_task_and_400_for_invalid_payload()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var task = await CreateTaskAsync(client, projectId, "Valid Task");
        var foreignTask = await CreateTaskAsync(client, otherProjectId, "Foreign Task");

        // Foreign task -> 404
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/tasks/{foreignTask.Id}", new
        {
            title = "Cross Project",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null
        })).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Blank title -> 400
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/tasks/{task.Id}", new
        {
            title = "",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- PATCH /{id}/move ----------

    // Co testuje: przenoszenie zadania (PATCH /move) między kolumnami oraz blokadę przeniesienia do kolumny z innego projektu.
    // Po co: obsługuje operację Drag & Drop na tablicy Kanban i pilnuje granic projektu.
    [Fact]
    public async Task Move_task_updates_column_and_position_and_validates_target_column()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var cols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var foreignCols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{otherProjectId}/columns"))!;

        var task = await CreateTaskAsync(client, projectId, "Movable Task");
        var foreignTask = await CreateTaskAsync(client, otherProjectId, "Foreign Task");

        // Valid move -> 200
        var moveRes = await client.PatchAsJsonAsync(
            $"/api/projects/{projectId}/tasks/{task.Id}/move",
            new { columnId = cols[1].Id, position = 42 });
        moveRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var moved = (await moveRes.Content.ReadFromJsonAsync<TaskDto>())!;
        moved.ColumnId.ShouldBe(cols[1].Id);
        moved.Position.ShouldBe(42);

        // Foreign column -> 400
        (await client.PatchAsJsonAsync(
            $"/api/projects/{projectId}/tasks/{task.Id}/move",
            new { columnId = foreignCols[0].Id, position = 1 }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Foreign task -> 404
        (await client.PatchAsJsonAsync(
            $"/api/projects/{projectId}/tasks/{foreignTask.Id}/move",
            new { columnId = cols[1].Id, position = 1 }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- DELETE /{id} ----------

    [Fact]
    public async Task Delete_task_returns_204_and_404_for_missing_or_foreign_task()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var task = await CreateTaskAsync(client, projectId, "To Delete");
        var foreignTask = await CreateTaskAsync(client, otherProjectId, "Foreign Task");

        // Foreign task -> 404
        (await client.DeleteAsync($"/api/projects/{projectId}/tasks/{foreignTask.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Own task -> 204, then 404 on repeat
        (await client.DeleteAsync($"/api/projects/{projectId}/tasks/{task.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await client.DeleteAsync($"/api/projects/{projectId}/tasks/{task.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- Authorization ----------

    // Co testuje: egzekwowanie uprawnień RBAC dla zadań (CreateTasks, EditTasks, MoveTasks, DeleteTasks -> 403 dla roli Viewer).
    // Po co: potwierdza, że wszystkie mutacje na tablicy wymagają odpowiedniej flagi uprawnień.
    [Fact]
    public async Task Member_without_task_permissions_can_read_but_gets_403_on_mutations()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var (member, memberEmail, _) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var viewerRole = await owner.CreateRoleAsync(projectId, "Viewer"); // zero task permissions
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = memberEmail, roleId = viewerRole.Id })).EnsureSuccessStatusCode();

        var cols = (await owner.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var task = await CreateTaskAsync(owner, projectId, "Protected Task");

        // GET is allowed
        (await member.GetAsync($"/api/projects/{projectId}/tasks"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // POST -> 403
        (await member.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title = "Blocked",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null,
            columnId = (Guid?)null
        })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // PUT -> 403
        (await member.PutAsJsonAsync($"/api/projects/{projectId}/tasks/{task.Id}", new
        {
            title = "Blocked Edit",
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null
        })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // PATCH /move -> 403
        (await member.PatchAsJsonAsync($"/api/projects/{projectId}/tasks/{task.Id}/move",
            new { columnId = cols[1].Id, position = 1 }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // DELETE -> 403
        (await member.DeleteAsync($"/api/projects/{projectId}/tasks/{task.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static async Task<TaskDto> CreateTaskAsync(
        HttpClient client, Guid projectId, string title, string? assigneeUserId = null)
    {
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title,
            description = (string?)null,
            assigneeUserId,
            assigneeAgentId = (Guid?)null,
            columnId = (Guid?)null
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<TaskDto>())!;
    }

    private static async Task<AgentDto> CreateAgentAsync(HttpClient client, Guid projectId, string name)
    {
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/agents", new
        {
            name,
            model = "qwen2.5-coder:7b",
            systemPrompt = "You are a helpful coding agent.",
            temperature = 0.2
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<AgentDto>())!;
    }
}