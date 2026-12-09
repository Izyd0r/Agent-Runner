using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using AgentHub.Api.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace AgentHub.Api.UnitTests;

/// <summary>
/// Testy jednostkowe usługi w tle <see cref="AgentRunner"/>, która wykonuje zadania przypisane do agentów AI.
/// Cel: weryfikacja pełnego cyklu życia uruchomienia (odzyskiwanie po awarii, pętla wywołań narzędzi LLM,
/// commit i push do lokalnego repozytorium Git, utworzenie Pull Requesta na GitHubie, przeniesienie zadania
/// do kolumny Review oraz obsługa błędów i limitu kroków).
/// Używa tymczasowej bazy SQLite, lokalnego bare-repo Git oraz atrap HTTP dla Ollamy i GitHub API.
/// </summary>
public sealed class AgentRunnerTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "agent-runner-test-" + Guid.NewGuid());
    private readonly string _workspacesRoot;
    private readonly string _fakeHome;
    private readonly string _bareRemote;
    private readonly string _dbPath;
    private readonly string _fakeGitHubUrl;
    private readonly string? _prevHome;
    private readonly IDataProtectionProvider _dp = new EphemeralDataProtectionProvider();

    public AgentRunnerTests()
    {
        _workspacesRoot = Path.Combine(_tempDir, "workspaces");
        _fakeHome = Path.Combine(_tempDir, "home");
        _bareRemote = Path.Combine(_tempDir, "remote.git");
        _dbPath = Path.Combine(_tempDir, "test.db");
        var seedDir = Path.Combine(_tempDir, "seed");

        Directory.CreateDirectory(_workspacesRoot);
        Directory.CreateDirectory(_fakeHome);
        Directory.CreateDirectory(_bareRemote);
        Directory.CreateDirectory(seedDir);

        _fakeGitHubUrl = $"https://github.com/acme/repo-{Guid.NewGuid():N}.git";

        _prevHome = Environment.GetEnvironmentVariable("HOME");
        Environment.SetEnvironmentVariable("HOME", _fakeHome);
        File.WriteAllText(
            Path.Combine(_fakeHome, ".gitconfig"),
            $"[url \"{_bareRemote.Replace('\\', '/')}\"]\n\tinsteadOf = {_fakeGitHubUrl}\n");

        InitLocalGitRemote(seedDir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("HOME", _prevHome);
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private void InitLocalGitRemote(string seedDir)
    {
        RunGit(seedDir, "init", "--initial-branch=main");
        RunGit(seedDir, "config", "user.email", "seed@test.local");
        RunGit(seedDir, "config", "user.name", "Seed");
        File.WriteAllText(Path.Combine(seedDir, "README.md"), "# Seed Repo\n");
        RunGit(seedDir, "add", ".");
        RunGit(seedDir, "commit", "-m", "initial commit");

        RunGit(_bareRemote, "init", "--bare", "--initial-branch=main");
        RunGit(seedDir, "remote", "add", "origin", _bareRemote);
        RunGit(seedDir, "push", "-u", "origin", "main");
    }

    private static string RunGit(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"git failed: {stderr}");
        return stdout.Trim();
    }

    private sealed class QueueHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn)
        : HttpMessageHandler
    {
        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken));
            return await fn(request, cancellationToken);
        }
    }

    private static HttpResponseMessage JsonResponse(object payload, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private (ServiceProvider Provider, RunQueue Queue, AgentRunner Runner) BuildHarness(
        QueueHandler ollamaHandler,
        QueueHandler? githubHandler = null)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDb>(o => o.UseSqlite($"Data Source={_dbPath};Default Timeout=10"));
        services.Configure<WorkspaceOptions>(o => o.Root = _workspacesRoot);
        services.AddSingleton<WorkspaceService>();
        services.AddSingleton(_ => new OllamaClient(
            new HttpClient(ollamaHandler) { BaseAddress = new Uri("http://localhost:11434") }));

        var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
            scope.ServiceProvider.GetRequiredService<AppDb>().Database.EnsureCreated();

        var queue = new RunQueue();
        var github = new GitHubService(new HttpClient(githubHandler ?? new QueueHandler((_, _) =>
            Task.FromResult(JsonResponse(new { html_url = "https://github.com/acme/repo/pull/1" }, HttpStatusCode.Created)))));

        var runner = new AgentRunner(
            queue,
            provider.GetRequiredService<IServiceScopeFactory>(),
            _dp,
            github,
            NullLogger<AgentRunner>.Instance);

        return (provider, queue, runner);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < deadline)
        {
            if (await predicate()) return;
            await Task.Delay(25);
        }
        throw new TimeoutException("Timed out waiting for AgentRunner condition.");
    }

    /// <summary>
    /// Starts AgentRunner and waits until its startup RecoverAsync pass has completed
    /// so subsequent seeded runs are not swept by startup recovery.
    /// </summary>
    private async Task StartAndWaitForRecoveryAsync(ServiceProvider provider, AgentRunner runner)
    {
        var (_, _, _, _, sentinel) = await SeedRunAsync(provider, _fakeGitHubUrl, null, RunStatus.Queued);
        await runner.StartAsync(CancellationToken.None);
        await WaitUntilAsync(async () =>
        {
            using var s = provider.CreateScope();
            var r = await s.ServiceProvider.GetRequiredService<AppDb>().Runs.FindAsync(sentinel.Id);
            return r?.Status == RunStatus.Failed;
        });
    }

    private async Task<(Project Project, BoardColumn ReviewCol, TaskItem Task, Agent Agent, AgentRun Run)> SeedRunAsync(
        ServiceProvider provider,
        string? gitHubUrl,
        string? rawToken,
        RunStatus initialStatus = RunStatus.Queued)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();

        var protector = _dp.CreateProtector("AgentHub.Project.GitHubToken");
        var project = new Project
        {
            Name = "Test Project",
            GitHubUrl = gitHubUrl,
            EncryptedGitHubToken = string.IsNullOrEmpty(rawToken) ? null : protector.Protect(rawToken)
        };
        var todoCol = new BoardColumn { ProjectId = project.Id, Name = "Todo", Color = "gray", Position = 1, IsReviewTarget = false };
        var reviewCol = new BoardColumn { ProjectId = project.Id, Name = "Review", Color = "teal", Position = 2, IsReviewTarget = true };
        var agent = new Agent
        {
            ProjectId = project.Id,
            Name = "Coder",
            Model = "qwen2.5-coder:7b",
            SystemPrompt = "Write code.",
            Temperature = 0.2
        };
        var task = new TaskItem
        {
            ProjectId = project.Id,
            Title = "Add hello file",
            Description = "Create hello.txt",
            ColumnId = todoCol.Id,
            Position = 1,
            AssigneeAgentId = agent.Id
        };
        var run = new AgentRun
        {
            TaskId = task.Id,
            AgentId = agent.Id,
            Status = initialStatus
        };

        db.Projects.Add(project);
        db.Columns.AddRange(todoCol, reviewCol);
        db.Agents.Add(agent);
        db.Tasks.Add(task);
        db.Runs.Add(run);
        await db.SaveChangesAsync();

        return (project, reviewCol, task, agent, run);
    }

    // ---------- Startup Recovery ----------

    // Co testuje: przy starcie usługi stare uruchomienia Queued/Running są oznaczane jako Failed (bez ruszania Succeeded).
    // Po co: po restarcie lub awarii serwera osierocone runy nie mogą zostać zawieszone w stanie aktywnym.
    [Fact]
    public async Task StartAsync_marks_leftover_Queued_and_Running_runs_as_Failed()
    {
        var ollama = new QueueHandler((_, _) => throw new InvalidOperationException("Should not call Ollama"));
        var (provider, _, runner) = BuildHarness(ollama);

        var (_, _, _, _, staleQueued) = await SeedRunAsync(provider, _fakeGitHubUrl, "ghp_tok", RunStatus.Queued);
        var (_, _, _, _, staleRunning) = await SeedRunAsync(provider, _fakeGitHubUrl, "ghp_tok", RunStatus.Running);
        var (_, _, _, _, completed) = await SeedRunAsync(provider, _fakeGitHubUrl, "ghp_tok", RunStatus.Succeeded);

        await runner.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(async () =>
            {
                using var s = provider.CreateScope();
                var db = s.ServiceProvider.GetRequiredService<AppDb>();
                var qCheck = await db.Runs.FindAsync(staleQueued.Id);
                var rCheck = await db.Runs.FindAsync(staleRunning.Id);
                return qCheck?.Status == RunStatus.Failed && rCheck?.Status == RunStatus.Failed;
            });
        }
        finally
        {
            await runner.StopAsync(CancellationToken.None);
        }

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();

        var q = await db.Runs.FindAsync(staleQueued.Id);
        q!.Status.ShouldBe(RunStatus.Failed);
        q.FinishedAt.ShouldNotBeNull();

        var r = await db.Runs.FindAsync(staleRunning.Id);
        r!.Status.ShouldBe(RunStatus.Failed);
        r.FinishedAt.ShouldNotBeNull();

        var s = await db.Runs.FindAsync(completed.Id);
        s!.Status.ShouldBe(RunStatus.Succeeded);
    }

    // ---------- Happy Path: Tool Loop -> Commit -> Push -> PR -> Review Column ----------

    // Co testuje: pełny scenariusz sukcesu — wywołanie narzędzia write_file przez LLM, commit, push, utworzenie PR i przeniesienie zadania do kolumny Review.
    // Po co: sprawdza integrację pętli agentowej, Git, GitHub API, logów uruchomienia i czyszczenia worktree po zakończeniu.
    [Fact]
    public async Task RunOneAsync_executes_tool_loop_commits_pushes_creates_PR_and_moves_task_to_review_column()
    {
        var turn = 0;
        var ollama = new QueueHandler((_, _) =>
        {
            turn++;
            if (turn == 1)
            {
                return Task.FromResult(JsonResponse(new
                {
                    message = new
                    {
                        role = "assistant",
                        content = "",
                        tool_calls = new[]
                        {
                            new
                            {
                                function = new
                                {
                                    name = "write_file",
                                    arguments = new { path = "hello.txt", content = "Hello from AgentHub!\n" }
                                }
                            }
                        }
                    },
                    prompt_eval_count = 100,
                    eval_count = 20
                }));
            }

            return Task.FromResult(JsonResponse(new
            {
                message = new { role = "assistant", content = "Created hello.txt successfully." },
                prompt_eval_count = 140,
                eval_count = 15
            }));
        });

        const string expectedPrUrl = "https://github.com/acme/repo/pull/99";
        var github = new QueueHandler((_, _) =>
            Task.FromResult(JsonResponse(new { html_url = expectedPrUrl }, HttpStatusCode.Created)));

        var (provider, queue, runner) = BuildHarness(ollama, github);
        await StartAndWaitForRecoveryAsync(provider, runner);

        var (project, reviewCol, task, _, run) = await SeedRunAsync(provider, _fakeGitHubUrl, "ghp_valid_token");
        await queue.EnqueueAsync(run.Id);

        try
        {
            await WaitUntilAsync(async () =>
            {
                using var s = provider.CreateScope();
                var r = await s.ServiceProvider.GetRequiredService<AppDb>().Runs.FindAsync(run.Id);
                return r?.FinishedAt is not null;
            });
        }
        finally
        {
            await runner.StopAsync(CancellationToken.None);
        }

        using var verifyScope = provider.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDb>();

        var finalRun = (await db.Runs.FindAsync(run.Id))!;
        finalRun.Status.ShouldBe(RunStatus.Succeeded);
        finalRun.FinishedAt.ShouldNotBeNull();
        finalRun.Branch.ShouldNotBeNullOrWhiteSpace();
        finalRun.PullRequestUrl.ShouldBe(expectedPrUrl);

        var updatedTask = (await db.Tasks.FindAsync(task.Id))!;
        updatedTask.ColumnId.ShouldBe(reviewCol.Id);

        github.Bodies.Count.ShouldBe(1);
        github.Bodies[0]!.ShouldContain("Created hello.txt successfully.");

        var logs = await db.RunLogs.Where(l => l.RunId == run.Id).OrderBy(l => l.Id).ToListAsync();
        logs.ShouldContain(l => l.Kind == "tool_call" && l.Message.Contains("write_file"));
        logs.ShouldContain(l => l.Kind == "tool_result" && l.Message == "ok");
        logs.ShouldContain(l => l.Kind == "message" && l.Message == "Created hello.txt successfully.");
        logs.ShouldContain(l => l.Kind == "info" && l.Message.Contains(expectedPrUrl));

        var runWorktreeDir = Path.Combine(_workspacesRoot, project.Id.ToString("N"), "runs", run.Id.ToString("N"));
        Directory.Exists(runWorktreeDir).ShouldBeFalse();
    }

    // ---------- No Token: Local Commit Only, Keep Workspace ----------

    // Co testuje: zachowanie przy braku tokena GitHub PAT — agent zapisuje commit lokalnie i nie wywołuje GitHub PR API.
    // Po co: chroni przed utratą zmian wygenerowanych przez agenta (worktree zostaje na dysku do ręcznego wglądu).
    [Fact]
    public async Task RunOneAsync_commits_locally_and_keeps_worktree_when_no_github_token_is_set()
    {
        var turn = 0;
        var ollama = new QueueHandler((_, _) =>
        {
            turn++;
            if (turn == 1)
            {
                return Task.FromResult(JsonResponse(new
                {
                    message = new
                    {
                        role = "assistant",
                        content = "",
                        tool_calls = new[]
                        {
                            new
                            {
                                function = new
                                {
                                    name = "write_file",
                                    arguments = new { path = "local.txt", content = "local change" }
                                }
                            }
                        }
                    }
                }));
            }

            return Task.FromResult(JsonResponse(new
            {
                message = new { role = "assistant", content = "Done locally." }
            }));
        });

        var github = new QueueHandler((_, _) =>
            throw new InvalidOperationException("GitHub PR API must not be called without a token"));

        var (provider, queue, runner) = BuildHarness(ollama, github);
        await StartAndWaitForRecoveryAsync(provider, runner);

        var (project, _, _, _, run) = await SeedRunAsync(provider, _fakeGitHubUrl, rawToken: null);
        await queue.EnqueueAsync(run.Id);

        try
        {
            await WaitUntilAsync(async () =>
            {
                using var s = provider.CreateScope();
                var r = await s.ServiceProvider.GetRequiredService<AppDb>().Runs.FindAsync(run.Id);
                return r?.FinishedAt is not null;
            });
        }
        finally
        {
            await runner.StopAsync(CancellationToken.None);
        }

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var finalRun = (await db.Runs.FindAsync(run.Id))!;
        finalRun.Status.ShouldBe(RunStatus.Succeeded);
        finalRun.PullRequestUrl.ShouldBeNull();

        var runWorktreeDir = Path.Combine(_workspacesRoot, project.Id.ToString("N"), "runs", run.Id.ToString("N"));
        Directory.Exists(runWorktreeDir).ShouldBeTrue();
        File.Exists(Path.Combine(runWorktreeDir, "local.txt")).ShouldBeTrue();
    }

    // ---------- MaxSteps (25) Limit ----------

    // Co testuje: przerwanie pętli po przekroczeniu limitu MaxSteps = 25 i oznaczenie uruchomienia jako Failed.
    // Po co: zabezpiecza przed nieskończoną pętlą wywołań modelu LLM i wyczerpaniem zasobów/czasu.
    [Fact]
    public async Task RunOneAsync_stops_and_marks_run_Failed_when_MaxSteps_25_is_exceeded()
    {
        var callCount = 0;
        var ollama = new QueueHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(JsonResponse(new
            {
                message = new
                {
                    role = "assistant",
                    content = "",
                    tool_calls = new[]
                    {
                        new
                        {
                            function = new
                            {
                                name = "list_files",
                                arguments = new { path = "." }
                            }
                        }
                    }
                }
            }));
        });

        var (provider, queue, runner) = BuildHarness(ollama);
        await StartAndWaitForRecoveryAsync(provider, runner);

        var (_, reviewCol, task, _, run) = await SeedRunAsync(provider, _fakeGitHubUrl, "ghp_tok");
        await queue.EnqueueAsync(run.Id);

        try
        {
            await WaitUntilAsync(async () =>
            {
                using var s = provider.CreateScope();
                var r = await s.ServiceProvider.GetRequiredService<AppDb>().Runs.FindAsync(run.Id);
                return r?.FinishedAt is not null;
            });
        }
        finally
        {
            await runner.StopAsync(CancellationToken.None);
        }

        callCount.ShouldBe(25);

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();

        var finalRun = (await db.Runs.FindAsync(run.Id))!;
        finalRun.Status.ShouldBe(RunStatus.Failed);
        finalRun.PullRequestUrl.ShouldBeNull();

        var unchangedTask = (await db.Tasks.FindAsync(task.Id))!;
        unchangedTask.ColumnId.ShouldNotBe(reviewCol.Id);

        var logs = await db.RunLogs.Where(l => l.RunId == run.Id).ToListAsync();
        logs.ShouldContain(l => l.Kind == "error" && l.Message == "Stopped: step limit (25) reached.");
    }

    // ---------- Missing GitHub URL Failure ----------

    // Co testuje: natychmiastowe zakończenie runa błędem, gdy projekt nie ma skonfigurowanego adresu GitHubUrl.
    // Po co: zapobiega zbędnemu wywołaniu Ollamy i zapisuje czytelny komunikat błędu w RunLogs.
    [Fact]
    public async Task RunOneAsync_marks_run_Failed_and_logs_error_when_project_has_no_GitHubUrl()
    {
        var ollama = new QueueHandler((_, _) => throw new InvalidOperationException("Should not reach Ollama"));
        var (provider, queue, runner) = BuildHarness(ollama);
        await StartAndWaitForRecoveryAsync(provider, runner);

        var (_, _, _, _, run) = await SeedRunAsync(provider, gitHubUrl: null, rawToken: null);
        await queue.EnqueueAsync(run.Id);

        try
        {
            await WaitUntilAsync(async () =>
            {
                using var s = provider.CreateScope();
                var r = await s.ServiceProvider.GetRequiredService<AppDb>().Runs.FindAsync(run.Id);
                return r?.FinishedAt is not null;
            });
        }
        finally
        {
            await runner.StopAsync(CancellationToken.None);
        }

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();

        var finalRun = (await db.Runs.FindAsync(run.Id))!;
        finalRun.Status.ShouldBe(RunStatus.Failed);
        finalRun.FinishedAt.ShouldNotBeNull();

        var logs = await db.RunLogs.Where(l => l.RunId == run.Id).ToListAsync();
        logs.ShouldContain(l => l.Kind == "error" && l.Message == "Project has no GitHub URL.");
    }
}