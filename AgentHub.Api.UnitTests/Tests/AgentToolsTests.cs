using System.Text.Json;
using AgentHub.Api.Services;
using Shouldly;

namespace AgentHub.Api.UnitTests;

/// <summary>
/// Testy jednostkowe klasy <see cref="AgentTools"/> udostępniającej modelowi LLM bezpieczne narzędzia
/// do pracy wewnątrz przestrzeni roboczej (list_files, read_file, write_file, replace_in_file, run_command).
/// Cel: zapewnienie ochrony przed atakami Path Traversal, modyfikacją katalogu .git, wykonaniem
/// niedozwolonych poleceń systemowych oraz sprawdzenie poprawności edycji plików i ucinania długich wyników.
/// </summary>
public sealed class AgentToolsTests : IDisposable
{
    private readonly string _parentDir = Path.Combine(Path.GetTempPath(), "agent-tools-suite-" + Guid.NewGuid());
    private readonly string _root;
    private readonly AgentTools _tools;

    public AgentToolsTests()
    {
        _root = Path.Combine(_parentDir, "workspace");
        Directory.CreateDirectory(_root);
        _tools = new AgentTools(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_parentDir, recursive: true); } catch { }
    }

    private static JsonElement Args(object obj) =>
        JsonSerializer.SerializeToElement(obj);

    // ---------- Path Traversal & .git Protection ----------

    // Co testuje: blokowanie wyjścia poza katalog roboczy (../, kolizja prefiksów nazw katalogów) oraz dostępu do .git.
    // Po co: kluczowa bariera bezpieczeństwa chroniąca system plików hosta i historię Git przed manipulacją przez LLM.
    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("sub/../../outside.txt")]
    [InlineData("../workspace-evil/file.txt")] // prefix-collision against "_root" without trailing separator
    [InlineData(".git/config")]
    [InlineData("nested/.git/HEAD")]
    public async Task File_mutations_block_path_traversal_prefix_collision_and_git_directory(string badPath)
    {
        // Create the sibling prefix-collision directory on disk to prove it cannot be touched
        var evilDir = Path.Combine(_parentDir, "workspace-evil");
        Directory.CreateDirectory(evilDir);
        await File.WriteAllTextAsync(Path.Combine(evilDir, "file.txt"), "top-secret");

        var readRes = await _tools.ExecuteAsync("read_file",
            Args(new { path = badPath }), CancellationToken.None);
        var writeRes = await _tools.ExecuteAsync("write_file",
            Args(new { path = badPath, content = "pwned" }), CancellationToken.None);
        var replaceRes = await _tools.ExecuteAsync("replace_in_file",
            Args(new { path = badPath, old = "a", @new = "b" }), CancellationToken.None);

        readRes.ShouldStartWith("error:");
        writeRes.ShouldStartWith("error:");
        replaceRes.ShouldStartWith("error:");
        (await File.ReadAllTextAsync(Path.Combine(evilDir, "file.txt"))).ShouldBe("top-secret");
    }

    // Co testuje: rozróżnienie ścieżek bezwzględnych poza workspace (blokada) i wewnątrz workspace (dozwolone).
    // Po co: zapobiega obejściu walidacji ścieżek względnych przy użyciu ścieżki absolutnej.
    [Fact]
    public async Task Absolute_path_outside_workspace_is_blocked_while_absolute_path_inside_workspace_is_allowed()
    {
        var outsideFile = Path.Combine(_parentDir, "outside.txt");
        await File.WriteAllTextAsync(outsideFile, "secret");

        var outsideRes = await _tools.ExecuteAsync("read_file",
            Args(new { path = outsideFile }), CancellationToken.None);
        outsideRes.ShouldBe("error: Path escapes the workspace.");

        var insideFile = Path.Combine(_root, "inside.txt");
        await File.WriteAllTextAsync(insideFile, "allowed");

        var insideRes = await _tools.ExecuteAsync("read_file",
            Args(new { path = insideFile }), CancellationToken.None);
        insideRes.ShouldBe("allowed");
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../workspace-evil")]
    [InlineData(".git")]
    public async Task List_files_blocks_directory_traversal_and_git_directory(string badDir)
    {
        var res = await _tools.ExecuteAsync("list_files",
            Args(new { path = badDir }), CancellationToken.None);

        res.ShouldStartWith("error:");
    }

    // ---------- write_file & read_file ----------

    // Co testuje: automatyczne tworzenie zagnieżdżonych katalogów oraz nadpisywanie istniejącego pliku przez write_file.
    // Po co: zapewnia, że agent może tworzyć nowe moduły w strukturze katalogów bez osobnego narzędzia mkdir.
    [Fact]
    public async Task Write_file_creates_nested_directories_and_overwrites_existing_content()
    {
        var first = await _tools.ExecuteAsync("write_file",
            Args(new { path = "a/b/c/file.txt", content = "v1" }), CancellationToken.None);
        first.ShouldBe("ok");

        var second = await _tools.ExecuteAsync("write_file",
            Args(new { path = "a/b/c/file.txt", content = "v2" }), CancellationToken.None);
        second.ShouldBe("ok");

        var read = await _tools.ExecuteAsync("read_file",
            Args(new { path = "a/b/c/file.txt" }), CancellationToken.None);
        read.ShouldBe("v2");
    }

    // Co testuje: próg przycinania treści w read_file (dokładnie 8000 znaków vs >8000 znaków).
    // Po co: chroni okno kontekstowe modelu LLM przed przepełnieniem przez duże pliki.
    [Fact]
    public async Task Read_file_does_not_truncate_at_8000_chars_and_truncates_above_8000_chars()
    {
        var exact8000 = new string('x', 8_000);
        await _tools.ExecuteAsync("write_file",
            Args(new { path = "exact.txt", content = exact8000 }), CancellationToken.None);

        var exactRead = await _tools.ExecuteAsync("read_file",
            Args(new { path = "exact.txt" }), CancellationToken.None);
        exactRead.Length.ShouldBe(8_000);
        exactRead.ShouldNotContain("[truncated]");

        var over8000 = new string('y', 8_001);
        await _tools.ExecuteAsync("write_file",
            Args(new { path = "over.txt", content = over8000 }), CancellationToken.None);

        var overRead = await _tools.ExecuteAsync("read_file",
            Args(new { path = "over.txt" }), CancellationToken.None);
        overRead.ShouldBe(new string('y', 8_000) + "\n...[truncated]");
    }

    [Fact]
    public async Task Read_file_on_missing_file_returns_error_text()
    {
        var res = await _tools.ExecuteAsync("read_file",
            Args(new { path = "does-not-exist.txt" }), CancellationToken.None);

        res.ShouldStartWith("error:");
    }

    // ---------- replace_in_file ----------

    // Co testuje: zachowanie replace_in_file dla 0, wielu oraz dokładnie 1 dopasowania fragmentu.
    // Po co: wymusza jednoznaczne poprawki w kodzie — przy wielokrotnym dopasowaniu zwraca błąd zamiast psuć plik.
    [Fact]
    public async Task Replace_in_file_handles_zero_one_and_multiple_matches()
    {
        await _tools.ExecuteAsync("write_file",
            Args(new { path = "Program.cs", content = "var x = 1;\nvar y = 2;\nvar x = 1;\n" }),
            CancellationToken.None);

        // 0 matches
        var notFound = await _tools.ExecuteAsync("replace_in_file",
            Args(new { path = "Program.cs", old = "var z = 3;", @new = "var z = 4;" }),
            CancellationToken.None);
        notFound.ShouldBe("error: 'old' text not found. Read the file again and copy it exactly.");

        // >1 matches
        var ambiguous = await _tools.ExecuteAsync("replace_in_file",
            Args(new { path = "Program.cs", old = "var x = 1;", @new = "var x = 9;" }),
            CancellationToken.None);
        ambiguous.ShouldBe("error: 'old' text appears 2 times. Include more surrounding lines.");

        // Exact 1 match
        var replaced = await _tools.ExecuteAsync("replace_in_file",
            Args(new { path = "Program.cs", old = "var y = 2;", @new = "var y = 42;" }),
            CancellationToken.None);
        replaced.ShouldBe("ok");

        var finalContent = await _tools.ExecuteAsync("read_file",
            Args(new { path = "Program.cs" }), CancellationToken.None);
        finalContent.ShouldBe("var x = 1;\nvar y = 42;\nvar x = 1;\n");
    }

    // ---------- list_files ----------

    [Fact]
    public async Task List_files_excludes_git_appends_slash_to_directories_and_sorts_alphabetically()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        await File.WriteAllTextAsync(Path.Combine(_root, ".git", "HEAD"), "ref: refs/heads/main");
        Directory.CreateDirectory(Path.Combine(_root, "tests"));
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        await File.WriteAllTextAsync(Path.Combine(_root, "README.md"), "# Readme");
        await File.WriteAllTextAsync(Path.Combine(_root, "app.sln"), "");

        var res = await _tools.ExecuteAsync("list_files",
            Args(new { path = "." }), CancellationToken.None);

        var lines = res.Split('\n');
        lines.ShouldNotContain(".git/");
        lines.ShouldNotContain(".git");
        lines.ShouldBe(lines.OrderBy(x => x).ToArray());
        lines.ShouldContain("src/");
        lines.ShouldContain("tests/");
        lines.ShouldContain("README.md");
        lines.ShouldContain("app.sln");
    }

    [Fact]
    public async Task List_files_caps_output_at_200_entries()
    {
        for (var i = 0; i < 210; i++)
            await File.WriteAllTextAsync(Path.Combine(_root, $"file-{i:D3}.txt"), "");

        var res = await _tools.ExecuteAsync("list_files",
            Args(new { path = "." }), CancellationToken.None);

        res.Split('\n').Length.ShouldBe(200);
    }

    // ---------- run_command ----------

    // Co testuje: białą listę poleceń w run_command (odrzucanie rm, git, bash, curl oraz innej wielkości liter DOTNET).
    // Po co: ogranicza powierzchnię ataku — agent może uruchamiać wyłącznie narzędzia budowania/testów (dotnet, npm, pytest).
    [Theory]
    [InlineData("rm")]
    [InlineData("git")]
    [InlineData("bash")]
    [InlineData("curl")]
    [InlineData("DOTNET")] // case-sensitive HashSet check
    public async Task Run_command_blocks_disallowed_executables(string cmd)
    {
        var res = await _tools.ExecuteAsync("run_command",
            Args(new { command = cmd, args = new[] { "--help" } }), CancellationToken.None);

        res.ShouldBe($"error: '{cmd}' is not allowed.");
    }

    [Fact]
    public async Task Run_command_allows_dotnet_and_handles_missing_args()
    {
        // With args
        var withArgs = await _tools.ExecuteAsync("run_command",
            Args(new { command = "dotnet", args = new[] { "--version" } }), CancellationToken.None);
        withArgs.ShouldStartWith("exit code 0\n");

        // Without args property (defaults to empty arg list)
        var withoutArgs = await _tools.ExecuteAsync("run_command",
            Args(new { command = "dotnet" }), CancellationToken.None);
        withoutArgs.ShouldStartWith("exit code ");
    }

    // ---------- Argument & Unknown Tool Errors ----------

    // Co testuje: zwracanie błędów w formie tekstu dla nieznanego narzędzia lub brakujących argumentów zamiast rzucania wyjątku.
    // Po co: pozwala modelowi LLM odczytać komunikat błędu i poprawić wywołanie w kolejnym kroku pętli.
    [Fact]
    public async Task Unknown_tool_and_missing_arguments_return_error_text_without_throwing()
    {
        var unknown = await _tools.ExecuteAsync("delete_everything",
            Args(new { }), CancellationToken.None);
        unknown.ShouldBe("error: unknown tool 'delete_everything'.");

        var missingArg = await _tools.ExecuteAsync("write_file",
            Args(new { path = "a.txt" }), CancellationToken.None); // missing 'content'
        missingArg.ShouldBe("error: Missing string argument 'content'.");

        var nonObject = await _tools.ExecuteAsync("read_file",
            JsonSerializer.SerializeToElement("not-an-object"), CancellationToken.None);
        nonObject.ShouldBe("error: Missing string argument 'path'.");
    }
}