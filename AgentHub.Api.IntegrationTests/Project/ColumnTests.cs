using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Columns;

/// <summary>
/// Testy integracyjne dynamicznych kolumn tablicy Kanban (/api/projects/{projectId}/columns/*).
/// Cel: weryfikacja leniwego tworzenia kolumn domyślnych, zmiany kolejności (reorder), wyłączności flagi IsReviewTarget,
/// przenoszenia zadań przy usuwaniu niepustej kolumny (moveTo), blokady usunięcia ostatniej kolumny i uprawnienia ManageColumns.
/// </summary>
public class ColumnTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record ColumnDto(Guid Id, string Name, string Color, int Position, bool IsReviewTarget);
    private record TaskDto(Guid Id, string Title, Guid ColumnId, int Position);

    // ---------- GET (lazy defaults) ----------

    // Co testuje: jednorazowe leniwe utworzenie domyślnych kolumn (To Do, In Progress, In Review, Done) przy pierwszym GET.
    // Po co: gwarantuje spójną kolejność i idempotentność tablicy Kanban dla każdego nowego projektu.
    [Fact]
    public async Task Get_columns_seeds_defaults_once_in_position_order()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var first = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var second = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;

        first.ShouldNotBeEmpty();
        first.Select(c => c.Position).ShouldBeInOrder();
        second.Select(c => c.Id).ShouldBe(first.Select(c => c.Id));
    }

    // ---------- POST ----------

    [Fact]
    public async Task Create_column_returns_201_appends_position_and_defaults_color_to_gray()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var initial = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var maxPos = initial.Max(c => c.Position);

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/columns", new
        {
            name = "  QA Review  ",
            color = (string?)null
        });

        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await res.Content.ReadFromJsonAsync<ColumnDto>())!;
        res.Headers.Location!.ToString().ShouldBe($"/api/projects/{projectId}/columns/{created.Id}");
        created.Name.ShouldBe("QA Review");
        created.Color.ShouldBe("gray");
        created.Position.ShouldBe(maxPos + 1);
        created.IsReviewTarget.ShouldBeFalse();
    }

    [Theory]
    [InlineData("", "blue")]
    [InlineData("   ", "blue")]
    [InlineData("12345678901234567890123456789012345678901", "blue")] // 41 chars
    [InlineData("Valid Name", "chartreuse")]
    public async Task Create_column_with_invalid_input_returns_400(string name, string color)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/columns", new { name, color });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- PUT /reorder ----------

    // Co testuje: zmianę kolejności kolumn (PUT /reorder) oraz odrzucanie niepełnej listy, duplikatów i ID z obcego projektu.
    // Po co: utrzymuje spójność pozycji kolumn podczas przeciągania (DnD) i chroni przed manipulacją między projektami.
    [Fact]
    public async Task Reorder_columns_updates_positions_sequentially()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var cols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var reversedIds = cols.Select(c => c.Id).Reverse().ToList();

        var res = await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/reorder",
            new { ids = reversedIds });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var reordered = (await res.Content.ReadFromJsonAsync<List<ColumnDto>>())!;
        reordered.Select(c => c.Id).ShouldBe(reversedIds);
        reordered.Select(c => c.Position).ShouldBe(Enumerable.Range(1, reversedIds.Count));
    }

    [Fact]
    public async Task Reorder_columns_rejects_incomplete_duplicate_or_foreign_ids()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var cols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var otherCols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{otherProjectId}/columns"))!;

        // Missing one column -> 400
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/reorder",
            new { ids = cols.Select(c => c.Id).Skip(1).ToList() }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Duplicate ID -> 400
        var withDup = cols.Select(c => c.Id).Skip(1).Append(cols[1].Id).ToList();
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/reorder",
            new { ids = withDup }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Foreign ID from another project -> 400
        var withForeign = cols.Select(c => c.Id).Skip(1).Append(otherCols[0].Id).ToList();
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/reorder",
            new { ids = withForeign }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- PUT /{id} ----------

    // Co testuje: wyłączność flagi IsReviewTarget — ustawienie jej na jednej kolumnie automatycznie czyści ją na poprzedniej.
    // Po co: AgentRunner po sukcesie przenosi zadanie dokładnie do jednej kolumny docelowej (Review).
    [Fact]
    public async Task Update_column_sets_review_target_exclusively_within_project()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var cols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var first = cols[0];
        var second = cols[1];

        // Mark first column as review target
        var res1 = await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/{first.Id}", new
        {
            name = "  Stage 1  ",
            color = "violet",
            isReviewTarget = true
        });
        res1.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated1 = (await res1.Content.ReadFromJsonAsync<ColumnDto>())!;
        updated1.Name.ShouldBe("Stage 1");
        updated1.Color.ShouldBe("violet");
        updated1.IsReviewTarget.ShouldBeTrue();

        // Mark second column as review target -> first must automatically clear
        var res2 = await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/{second.Id}", new
        {
            name = "Stage 2",
            color = "teal",
            isReviewTarget = true
        });
        res2.StatusCode.ShouldBe(HttpStatusCode.OK);

        var all = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        all.Single(c => c.Id == first.Id).IsReviewTarget.ShouldBeFalse();
        all.Single(c => c.Id == second.Id).IsReviewTarget.ShouldBeTrue();
    }

    [Fact]
    public async Task Update_column_validation_and_not_found_cases()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var cols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var otherCols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{otherProjectId}/columns"))!;

        // Column belonging to another project -> 404
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/{otherCols[0].Id}", new
        {
            name = "Cross Project",
            color = "blue",
            isReviewTarget = false
        })).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Blank name -> 400
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/{cols[0].Id}", new
        {
            name = "   ",
            color = "blue",
            isReviewTarget = false
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Invalid color -> 400
        (await client.PutAsJsonAsync($"/api/projects/{projectId}/columns/{cols[0].Id}", new
        {
            name = "Valid",
            color = "neon",
            isReviewTarget = false
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- DELETE /{id} ----------

    [Fact]
    public async Task Delete_empty_column_succeeds_and_blocks_deleting_last_column()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();

        var cols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;

        // Delete all but the last column
        foreach (var col in cols.SkipLast(1))
        {
            var del = await client.DeleteAsync($"/api/projects/{projectId}/columns/{col.Id}");
            del.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // Deleting the final remaining column -> 400
        var lastDel = await client.DeleteAsync($"/api/projects/{projectId}/columns/{cols.Last().Id}");
        lastDel.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // Co testuje: wymóg podania poprawnego ?moveTo przy usuwaniu niepustej kolumny oraz blokadę usunięcia ostatniej kolumny.
    // Po co: realizuje DeleteBehavior.NoAction z AppDb — żadne zadanie nie może zostać osierocone bez kolumny.
    [Fact]
    public async Task Delete_column_with_tasks_requires_valid_moveTo_and_appends_tasks()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var projectId = await client.CreateProjectAsync();
        var otherProjectId = await client.CreateProjectAsync();

        var cols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        var otherCols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{otherProjectId}/columns"))!;

        var sourceCol = cols[0];
        var targetCol = cols[1];

        // Seed 1 task in targetCol and 2 tasks in sourceCol
        var existingTargetTask = await CreateTaskAsync(client, projectId, "Existing Target Task", targetCol.Id);
        var movedTask1 = await CreateTaskAsync(client, projectId, "Moved Task 1", sourceCol.Id);
        var movedTask2 = await CreateTaskAsync(client, projectId, "Moved Task 2", sourceCol.Id);

        // Missing moveTo -> 400
        (await client.DeleteAsync($"/api/projects/{projectId}/columns/{sourceCol.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Self moveTo -> 400
        (await client.DeleteAsync($"/api/projects/{projectId}/columns/{sourceCol.Id}?moveTo={sourceCol.Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Foreign project moveTo -> 400
        (await client.DeleteAsync($"/api/projects/{projectId}/columns/{sourceCol.Id}?moveTo={otherCols[0].Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Valid moveTo -> 204 and tasks appended in order after existingTargetTask
        var delRes = await client.DeleteAsync(
            $"/api/projects/{projectId}/columns/{sourceCol.Id}?moveTo={targetCol.Id}");
        delRes.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var remainingCols = (await client.GetFromJsonAsync<List<ColumnDto>>(
            $"/api/projects/{projectId}/columns"))!;
        remainingCols.ShouldNotContain(c => c.Id == sourceCol.Id);

        var tasks = (await client.GetFromJsonAsync<List<TaskDto>>(
            $"/api/projects/{projectId}/tasks"))!;
        var targetTasks = tasks
            .Where(t => t.ColumnId == targetCol.Id)
            .OrderBy(t => t.Position)
            .ToList();

        targetTasks.Select(t => t.Id).ShouldBe([existingTargetTask.Id, movedTask1.Id, movedTask2.Id]);
    }

    // ---------- Authorization ----------

    // Co testuje: egzekwowanie uprawnienia ManageColumns (odczyt 200, tworzenie/edycja/reorder/usuwanie 403).
    // Po co: potwierdza, że członkowie tylko-do-odczytu nie mogą zmieniać struktury tablicy przez API.
    [Fact]
    public async Task Member_without_ManageColumns_can_read_but_gets_403_on_mutations()
    {
        var owner = await factory.CreateAuthenticatedClientAsync();
        var (member, memberEmail, _) = await factory.CreateUserClientAsync();
        var projectId = await owner.CreateProjectAsync();

        var viewerRole = await owner.CreateRoleAsync(projectId, "Viewer"); // no ManageColumns
        (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members",
            new { email = memberEmail, roleId = viewerRole.Id })).EnsureSuccessStatusCode();

        // GET is allowed
        var getRes = await member.GetAsync($"/api/projects/{projectId}/columns");
        getRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cols = (await getRes.Content.ReadFromJsonAsync<List<ColumnDto>>())!;

        // POST, PUT, PUT /reorder, DELETE -> 403
        (await member.PostAsJsonAsync($"/api/projects/{projectId}/columns",
            new { name = "Blocked", color = "gray" }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await member.PutAsJsonAsync($"/api/projects/{projectId}/columns/{cols[0].Id}",
            new { name = "Blocked", color = "gray", isReviewTarget = false }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await member.PutAsJsonAsync($"/api/projects/{projectId}/columns/reorder",
            new { ids = cols.Select(c => c.Id).ToList() }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await member.DeleteAsync($"/api/projects/{projectId}/columns/{cols[0].Id}"))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static async Task<TaskDto> CreateTaskAsync(
        HttpClient client, Guid projectId, string title, Guid columnId)
    {
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/tasks", new
        {
            title,
            description = (string?)null,
            assigneeUserId = (string?)null,
            assigneeAgentId = (Guid?)null,
            columnId
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<TaskDto>())!;
    }
}