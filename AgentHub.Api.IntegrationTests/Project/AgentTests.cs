using System.Net;
using System.Net.Http.Json;
using System.Text;
using AgentHub.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Agents;

/// <summary>
/// Testy integracyjne endpointów zarządzania agentami AI (/api/projects/{projectId}/agents/*).
/// Cel: sprawdzenie operacji CRUD na agentach, izolacji między projektami, historii uruchomień z liczbą logów,
/// pobierania listy modeli z Ollamy (oraz fallbacku gdy Ollama jest niedostępna) i egzekwowania uprawnienia ManageAgents (403).
/// </summary>
public class AgentTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record AgentDto(
        Guid Id,
        Guid ProjectId,
        string Name,
        string Model,
        string SystemPrompt,
        double Temperature);

    private record TaskDto(Guid Id, Guid ProjectId, string Title, Guid? AssigneeAgentId);
    private record AgentRunDto(Guid Id, Guid TaskId, Guid AgentId, string Status);

    private record AgentRunHistoryDto(
        Guid Id,
        Guid TaskId,
        string TaskTitle,
        Guid AgentId,
        string Status,
        DateTime StartedAt,
        DateTime? FinishedAt,
        string? Branch,
        string? PullRequestUrl,
        int LogCount);

    private record ModelsResponseDto(
        bool Available,
        string? Error,
        List<OllamaModelDto> Models);

    // ---------- POST & GET /agents ----------

    // Co testuje: tworzenie agenta (201 Created + Location) oraz izolację listy agentów między projektami.
    // Po co: zapewnia, że konfiguracja agentów z jednego projektu nigdy nie wycieka do innego.
    [Fact]
    public async Task Create_and_list_agents_returns_201_and_isolates_by_project()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var createRes = await client.PostAsJsonAsync($"/api/projects/{projectId}/agents", new
        {
            name = "Backend Coder",
            model = "qwen2.5-coder:14b",
            systemPrompt = "Write clean C# code.",
            temperature = 0.25
        });

        createRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await createRes.Content.ReadFromJsonAsync<AgentDto>())!;
        createRes.Headers.Location!.ToString().ShouldBe($"/api/projects/{projectId}/agents/{created.Id}");
        created.ProjectId.ShouldBe(projectId);
        created.Name.ShouldBe("Backend Coder");
        created.Model.ShouldBe("qwen2.5-coder:14b");
        created.SystemPrompt.ShouldBe("Write clean C# code.");
        created.Temperature.ShouldBe(0.25);

        // Seed an agent in another project
        (await client.PostAsJsonAsync($"/api/projects/{otherProjectId}/agents", new
        {
            name = "Other Project Agent",
            model = "llama3.2",
            systemPrompt = "Prompt",
            temperature = 0.5
        })).EnsureSuccessStatusCode();

        var list = (await client.GetFromJsonAsync<List<AgentDto>>(
            $"/api/projects/{projectId}/agents"))!;
        list.Count.ShouldBe(1);
        list[0].Id.ShouldBe(created.Id);
    }

    [Theory]
    [InlineData("", "qwen2.5-coder:7b")]
    [InlineData("   ", "qwen2.5-coder:7b")]
    [InlineData("Valid Agent", "")]
    [InlineData("Valid Agent", "   ")]
    public async Task Create_agent_with_missing_name_or_model_returns_400(string name, string model)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/agents", new
        {
            name,
            model,
            systemPrompt = "System prompt",
            temperature = 0.2
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- PUT /agents/{id} ----------

    // Co testuje: aktualizację pól agenta, walidację pustego modelu (400) i blokadę edycji obcego agenta (404).
    // Po co: zapobiega modyfikacji agentów między projektami (IDOR) oraz zapisowi błędnej konfiguracji LLM.
    [Fact]
    public async Task Update_agent_updates_fields_and_validates_ownership_and_required_fields()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var agent = await CreateAgentAsync(client, projectId, "Initial Name");
        var foreignAgent = await CreateAgentAsync(client, otherProjectId, "Foreign Agent");

        // Valid update -> 200
        var updateRes = await client.PutAsJsonAsync($"/api/projects/{projectId}/agents/{agent.Id}", new
        {
            name = "Updated Name",
            model = "deepseek-coder-v2:16b",
            systemPrompt = "Updated instructions",
            temperature = 0.7
        });

        updateRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await updateRes.Content.ReadFromJsonAsync<AgentDto>())!;
        updated.Name.ShouldBe("Updated Name");
        updated.Model.ShouldBe("deepseek-coder-v2:16b");
        updated.SystemPrompt.ShouldBe("Updated instructions");
        updated.Temperature.ShouldBe(0.7);

        // Blank model -> 400
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/agents/{agent.Id}", new
        {
            name = "Updated Name",
            model = "   ",
            systemPrompt = "Updated instructions",
            temperature = 0.7
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Foreign agent -> 404
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/agents/{foreignAgent.Id}", new
        {
            name = "Cross Project",
            model = "llama3.2",
            systemPrompt = "Prompt",
            temperature = 0.1
        })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- DELETE /agents/{id} ----------

    [Fact]
    public async Task Delete_agent_returns_204_and_404_for_missing_or_foreign_agent()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var agent = await CreateAgentAsync(client, projectId, "Disposable Agent");
        var foreignAgent = await CreateAgentAsync(client, otherProjectId, "Foreign Agent");

        // Foreign agent -> 404
        (await client.DeleteAsync($"/api/projects/{projectId}/agents/{foreignAgent.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Own agent -> 204, then 404 on repeat
        (await client.DeleteAsync($"/api/projects/{projectId}/agents/{agent.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await client.DeleteAsync($"/api/projects/{projectId}/agents/{agent.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- GET /agents/{id}/runs ----------

    // Co testuje: pobieranie historii uruchomień agenta posortowanej od najnowszych z tytułem zadania i liczbą logów.
    // Po co: zasila modal historii uruchomień w zakładce AgentsTab i weryfikuje izolację obcych agentów (404).
    [Fact]
    public async Task Get_agent_runs_returns_newest_first_with_task_title_and_log_count()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var targetAgent = await CreateAgentAsync(client, projectId, "Target Agent");
        var otherAgent = await CreateAgentAsync(client, projectId, "Sibling Agent");
        var foreignAgent = await CreateAgentAsync(client, otherProjectId, "Foreign Agent");

        var task1 = await CreateTaskAsync(client, projectId, "Fix login bug", targetAgent.Id);
        var task2 = await CreateTaskAsync(client, projectId, "Add unit tests", targetAgent.Id);
        var siblingTask = await CreateTaskAsync(client, projectId, "Sibling task", otherAgent.Id);

        var run1 = await StartRunAsync(client, projectId, task1.Id);
        await Task.Delay(15); // ensure distinct StartedAt ordering
        var run2 = await StartRunAsync(client, projectId, task2.Id);
        await StartRunAsync(client, projectId, siblingTask.Id);

        // Seed 2 log entries on run1
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            db.RunLogs.AddRange(
                new() { RunId = run1.Id, Message = "Log A" },
                new() { RunId = run1.Id, Message = "Log B" }
            );
            await db.SaveChangesAsync();
        }

        var res = await client.GetAsync($"/api/projects/{projectId}/agents/{targetAgent.Id}/runs");
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var history = (await res.Content.ReadFromJsonAsync<List<AgentRunHistoryDto>>())!;

        history.Select(r => r.Id).ShouldBe([run2.Id, run1.Id]);

        history[0].TaskTitle.ShouldBe("Add unit tests");
        history[0].LogCount.ShouldBe(0);

        history[1].TaskTitle.ShouldBe("Fix login bug");
        history[1].LogCount.ShouldBe(2);

        // Foreign agent ID -> 404
        (await client.GetAsync($"/api/projects/{projectId}/agents/{foreignAgent.Id}/runs"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- GET /agents/models ----------

    // Co testuje: pobieranie i sortowanie lokalnych modeli z Ollama (/api/tags) oraz graceful degradation gdy Ollama nie odpowiada.
    // Po co: UI musi wyświetlić listę modeli albo przełączyć się na ręczne wpisywanie nazwy bez błędu 500.
    [Fact]
    public async Task Get_models_returns_available_true_and_sorted_models_when_ollama_responds()
    {
        const string ollamaTagsJson = """
        {
          "models": [
            {
              "name": "qwen2.5-coder:7b",
              "size": 4683075271,
              "details": { "parameter_size": "7.6B", "quantization_level": "Q4_K_M" }
            },
            {
              "name": "deepseek-r1:8b",
              "size": 4920739210,
              "details": { "parameter_size": "8.2B", "quantization_level": "Q4_K_M" }
            }
          ]
        }
        """;

        using var customFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddHttpClient<OllamaClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(
                        _ => new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(ollamaTagsJson, Encoding.UTF8, "application/json")
                        }));
            });
        });

        var client = await customFactory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res = await client.GetAsync($"/api/projects/{projectId}/agents/models");

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var payload = (await res.Content.ReadFromJsonAsync<ModelsResponseDto>())!;
        payload.Available.ShouldBeTrue();
        payload.Error.ShouldBeNull();
        payload.Models.Select(m => m.Name).ShouldBe(["deepseek-r1:8b", "qwen2.5-coder:7b"]);
        payload.Models[1].ParameterSize.ShouldBe("7.6B");
        payload.Models[1].Quantization.ShouldBe("Q4_K_M");
    }

    [Fact]
    public async Task Get_models_returns_available_false_when_ollama_is_unreachable()
    {
        using var customFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddHttpClient<OllamaClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(
                        _ => throw new HttpRequestException("Connection refused")));
            });
        });

        var client = await customFactory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res = await client.GetAsync($"/api/projects/{projectId}/agents/models");

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var payload = (await res.Content.ReadFromJsonAsync<ModelsResponseDto>())!;
        payload.Available.ShouldBeFalse();
        payload.Error.ShouldContain("Connection refused");
        payload.Models.ShouldBeEmpty();
    }

    // ---------- Authorization ----------

    // Co testuje: że członek bez uprawnienia ManageAgents może czytać listę agentów (200), ale mutacje zwracają 403.
    // Po co: weryfikuje egzekwowanie RBAC po stronie serwera niezależnie od ukrycia przycisków w UI.
    [Fact]
    public async Task Member_without_ManageAgents_can_read_agents_and_models_but_gets_403_on_mutations()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var (member, memberEmail, _) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var viewerRole = await owner.CreateRoleAsync(projectId, "Viewer"); // no ManageAgents
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = memberEmail, roleId = viewerRole.Id })).EnsureSuccessStatusCode();

        var agent = await CreateAgentAsync(owner, projectId, "Protected Agent");

        // GET /agents and GET /agents/{id}/runs -> 200
        (await member.GetAsync($"/api/projects/{projectId}/agents"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await member.GetAsync($"/api/projects/{projectId}/agents/{agent.Id}/runs"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // POST, PUT, DELETE -> 403
        (await member.PostAsJsonAsync($"/api/projects/{projectId}/agents", new
        {
            name = "Blocked",
            model = "llama3.2",
            systemPrompt = "Prompt",
            temperature = 0.2
        })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await member.PutAsJsonAsync($"/api/projects/{projectId}/agents/{agent.Id}", new
        {
            name = "Blocked Update",
            model = "llama3.2",
            systemPrompt = "Prompt",
            temperature = 0.2
        })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await member.DeleteAsync($"/api/projects/{projectId}/agents/{agent.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }

    private static async Task<AgentDto> CreateAgentAsync(HttpClient client, Guid projectId, string name)
    {
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/agents", new
        {
            name,
            model = "qwen2.5-coder:7b",
            systemPrompt = "System prompt",
            temperature = 0.2
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<AgentDto>())!;
    }

    private static async Task<TaskDto> CreateTaskAsync(
        HttpClient client, Guid projectId, string title, Guid assigneeAgentId)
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

    private static async Task<AgentRunDto> StartRunAsync(HttpClient client, Guid projectId, Guid taskId)
    {
        var res = await client.PostAsync($"/api/projects/{projectId}/tasks/{taskId}/run", null);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<AgentRunDto>())!;
    }
}