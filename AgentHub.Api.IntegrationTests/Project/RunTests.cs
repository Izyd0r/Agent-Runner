using System.Net;
using System.Net.Http.Json;
using AgentHub.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Runs;

/// <summary>
/// Testy integracyjne kolejkowania uruchomień agentów i pobierania logów (/api/projects/{projectId}/tasks/{id}/run, /runs/*).
/// Cel: weryfikacja zwracania HTTP 202 i umieszczania zadania w <see cref="RunQueue"/>, blokady równoległych uruchomień (409),
/// izolacji projektów, paginacji kursorowej logów przez parametr ?after= oraz uprawnienia RunAgents (403).
/// </summary>
public class RunTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record AgentDto(Guid Id, Guid ProjectId, string Name, string Model, string SystemPrompt, double Temperature);
    private record TaskDto(Guid Id, Guid ProjectId, string Title, Guid? AssigneeAgentId);
    private record AgentRunDto(
        Guid Id,
        Guid TaskId,
        Guid AgentId,
        string Status,
        DateTime StartedAt,
        DateTime? FinishedAt,
        string? Branch,
        string? PullRequestUrl);
    private record RunLogDto(long Id, Guid RunId, string Message);

    // ---------- POST /tasks/{taskId}/run ----------

    // Co testuje: przyjęcie zlecenia uruchomienia agenta (202 Accepted, status Queued) i dodanie ID do kolejki RunQueue.
    // Po co: weryfikuje asynchroniczne kolejkowanie zadań bez blokowania żądania HTTP.
    [Fact]
    public async Task Start_run_returns_202_creates_queued_run_and_enqueues_id()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var agent = await CreateAgentAsync(client, projectId, "Runner Agent");
        var task = await CreateTaskAsync(client, projectId, "Implement feature", agent.Id);

        var res = await client.PostAsync($"/api/projects/{projectId}/tasks/{task.Id}/run", null);

        res.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var run = (await res.Content.ReadFromJsonAsync<AgentRunDto>())!;
        res.Headers.Location!.ToString().ShouldBe($"/api/projects/{projectId}/runs/{run.Id}");
        run.TaskId.ShouldBe(task.Id);
        run.AgentId.ShouldBe(agent.Id);
        run.Status.ShouldBe("Queued");

        // Verify RunQueue received the run ID
        var queue = factory.Services.GetRequiredService<RunQueue>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var drained = new List<Guid>();
        await foreach (var queuedId in queue.ReadAllAsync(cts.Token))
        {
            drained.Add(queuedId);
            if (queuedId == run.Id) break;
        }
        drained.ShouldContain(run.Id);
    }

    // Co testuje: odrzucanie uruchomienia zadania bez przypisanego agenta (400) oraz zadań z innych projektów (404).
    // Po co: zapobiega uruchamianiu błędnych lub obcych zadań w RunQueue.
    [Fact]
    public async Task Start_run_validation_and_not_found_cases()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var unassignedTask = await CreateTaskAsync(client, projectId, "Unassigned Task", assigneeAgentId: null);
        var otherAgent = await CreateAgentAsync(client, otherProjectId, "Other Agent");
        var foreignTask = await CreateTaskAsync(client, otherProjectId, "Foreign Task", otherAgent.Id);

        // Task without assigned agent -> 400
        (await client.PostAsync($"/api/projects/{projectId}/tasks/{unassignedTask.Id}/run", null))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Task belonging to another project -> 404
        (await client.PostAsync($"/api/projects/{projectId}/tasks/{foreignTask.Id}/run", null))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Non-existent task -> 404
        (await client.PostAsync($"/api/projects/{projectId}/tasks/{Guid.NewGuid()}/run", null))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // Co testuje: blokadę kolejnego runa dla zadania w stanie Queued/Running (409) oraz odblokowanie po Succeeded.
    // Po co: eliminuje wyścigi (race conditions) dwóch agentów pracujących jednocześnie nad tym samym zadaniem.
    [Fact]
    public async Task Start_run_conflicts_while_queued_or_running_but_allows_rerun_after_completion()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var agent = await CreateAgentAsync(client, projectId, "Agent");
        var task = await CreateTaskAsync(client, projectId, "Task", agent.Id);

        // First run -> 202 (Queued)
        var firstRes = await client.PostAsync($"/api/projects/{projectId}/tasks/{task.Id}/run", null);
        firstRes.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var firstRun = (await firstRes.Content.ReadFromJsonAsync<AgentRunDto>())!;

        // Second run while Queued -> 409
        (await client.PostAsync($"/api/projects/{projectId}/tasks/{task.Id}/run", null))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Transition to Running -> still 409
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var entity = await db.Runs.FindAsync(firstRun.Id);
            entity!.Status = RunStatus.Running;
            await db.SaveChangesAsync();
        }

        (await client.PostAsync($"/api/projects/{projectId}/tasks/{task.Id}/run", null))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Transition to Succeeded -> new run succeeds (202)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var entity = await db.Runs.FindAsync(firstRun.Id);
            entity!.Status = RunStatus.Succeeded;
            entity.FinishedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        var rerunRes = await client.PostAsync($"/api/projects/{projectId}/tasks/{task.Id}/run", null);
        rerunRes.StatusCode.ShouldBe(HttpStatusCode.Accepted);
    }

    // ---------- GET /runs & GET /runs/{runId} ----------

    [Fact]
    public async Task Get_runs_returns_project_runs_newest_first_and_isolates_projects()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var agent = await CreateAgentAsync(client, projectId, "Agent");
        var task1 = await CreateTaskAsync(client, projectId, "Task 1", agent.Id);
        var task2 = await CreateTaskAsync(client, projectId, "Task 2", agent.Id);

        var otherAgent = await CreateAgentAsync(client, otherProjectId, "Other Agent");
        var otherTask = await CreateTaskAsync(client, otherProjectId, "Other Task", otherAgent.Id);

        var r1 = (await (await client.PostAsync($"/api/projects/{projectId}/tasks/{task1.Id}/run", null))
            .Content.ReadFromJsonAsync<AgentRunDto>())!;
        await Task.Delay(15); // ensure distinct StartedAt timestamps
        var r2 = (await (await client.PostAsync($"/api/projects/{projectId}/tasks/{task2.Id}/run", null))
            .Content.ReadFromJsonAsync<AgentRunDto>())!;
        var foreignRun = (await (await client.PostAsync($"/api/projects/{otherProjectId}/tasks/{otherTask.Id}/run", null))
            .Content.ReadFromJsonAsync<AgentRunDto>())!;

        var runs = (await client.GetFromJsonAsync<List<AgentRunDto>>(
            $"/api/projects/{projectId}/runs"))!;

        runs.Select(r => r.Id).ShouldBe([r2.Id, r1.Id]);
        runs.ShouldNotContain(r => r.Id == foreignRun.Id);

        // GET /runs/{runId} succeeds for own run and returns 404 for foreign run
        var singleRes = await client.GetAsync($"/api/projects/{projectId}/runs/{r1.Id}");
        singleRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await singleRes.Content.ReadFromJsonAsync<AgentRunDto>())!.Id.ShouldBe(r1.Id);

        (await client.GetAsync($"/api/projects/{projectId}/runs/{foreignRun.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- GET /runs/{runId}/logs ----------

    // Co testuje: paginację kursorową logów uruchomienia za pomocą parametru ?after=<lastId> i izolację między projektami.
    // Po co: RunLogModal na frontendzie odpytuje serwer co chwilę tylko o nowe wpisy bez duplikowania i zbędnego transferu.
    [Fact]
    public async Task Get_run_logs_supports_cursor_pagination_via_after_query()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var agent = await CreateAgentAsync(client, projectId, "Agent");
        var task = await CreateTaskAsync(client, projectId, "Logged Task", agent.Id);
        var run = (await (await client.PostAsync($"/api/projects/{projectId}/tasks/{task.Id}/run", null))
            .Content.ReadFromJsonAsync<AgentRunDto>())!;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            db.RunLogs.AddRange(
                new() { RunId = run.Id, Message = "Step 1: Cloning repo" },
                new() { RunId = run.Id, Message = "Step 2: Running tests" },
                new() { RunId = run.Id, Message = "Step 3: Done" }
            );
            await db.SaveChangesAsync();
        }

        // Full fetch without 'after'
        var allLogs = (await client.GetFromJsonAsync<List<RunLogDto>>(
            $"/api/projects/{projectId}/runs/{run.Id}/logs"))!;
        allLogs.Count.ShouldBe(3);
        allLogs.Select(l => l.Id).ShouldBeInOrder();

        // Incremental fetch using 'after' first log ID
        var tailLogs = (await client.GetFromJsonAsync<List<RunLogDto>>(
            $"/api/projects/{projectId}/runs/{run.Id}/logs?after={allLogs[0].Id}"))!;
        tailLogs.Select(l => l.Id).ShouldBe([allLogs[1].Id, allLogs[2].Id]);

        // Cross-project access to logs -> 404
        (await client.GetAsync($"/api/projects/{otherProjectId}/runs/{run.Id}/logs"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- Authorization ----------

    // Co testuje: egzekwowanie uprawnienia RunAgents — odczyt logów dozwolony (200), uruchomienie agenta zablokowane (403).
    // Po co: chroni kosztowne/autonomiczne uruchamianie agentów przed nieuprawnionymi użytkownikami.
    [Fact]
    public async Task Member_without_RunAgents_can_read_runs_and_logs_but_gets_403_on_trigger()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var (member, memberEmail, _) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var viewerRole = await owner.CreateRoleAsync(projectId, "Viewer"); // no RunAgents
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = memberEmail, roleId = viewerRole.Id })).EnsureSuccessStatusCode();

        var agent = await CreateAgentAsync(owner, projectId, "Agent");
        var task = await CreateTaskAsync(owner, projectId, "Task", agent.Id);

        // Triggering run without RunAgents -> 403
        (await member.PostAsync($"/api/projects/{projectId}/tasks/{task.Id}/run", null))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Owner starts run; member can view runs and logs
        var run = (await (await owner.PostAsync($"/api/projects/{projectId}/tasks/{task.Id}/run", null))
            .Content.ReadFromJsonAsync<AgentRunDto>())!;

        (await member.GetAsync($"/api/projects/{projectId}/runs"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await member.GetAsync($"/api/projects/{projectId}/runs/{run.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await member.GetAsync($"/api/projects/{projectId}/runs/{run.Id}/logs"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<AgentDto> CreateAgentAsync(HttpClient client, Guid projectId, string name)
    {
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/agents", new
        {
            name,
            model = "qwen2.5-coder:7b",
            systemPrompt = "System prompt",
            temperature = 0.1
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<AgentDto>())!;
    }

    private static async Task<TaskDto> CreateTaskAsync(
        HttpClient client, Guid projectId, string title, Guid? assigneeAgentId)
    {
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title,
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId,
            columnId = (Guid?)null
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<TaskDto>())!;
    }
}