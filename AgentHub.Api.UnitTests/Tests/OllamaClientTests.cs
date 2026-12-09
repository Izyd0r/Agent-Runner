using System.Net;
using System.Text;
using System.Text.Json;
using AgentHub.Api.Services;
using Shouldly;

namespace AgentHub.Api.UnitTests;

/// <summary>
/// Testy jednostkowe klienta <see cref="OllamaClient"/> komunikującego się z lokalnym serwerem Ollama (/api/chat, /api/tags).
/// Cel: sprawdzenie poprawnego formatu żądań (model, temperatura, okno kontekstu num_ctx=16384, definicje narzędzi),
/// parsowania odpowiedzi tekstowych i wywołań tool_calls, zliczania tokenów oraz sortowania i fallbacku listy modeli.
/// </summary>
public sealed class OllamaClientTests
{
    private sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            RequestBodies.Add(request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken));

            return await responder(request, cancellationToken);
        }
    }

    private static OllamaClient CreateClient(RecordingHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434") });

    // ---------- ChatAsync: Plain Text & Request Payload ----------

    // Co testuje: poprawność payloadu wysyłanego do /api/chat (stream=false, num_ctx=16384, tools) oraz odczyt tokenów.
    // Po co: gwarantuje prawidłową komunikację z lokalnym serwerem Ollama i poprawne raportowanie statystyk tokenów.
    [Fact]
    public async Task ChatAsync_sends_expected_payload_and_parses_plain_text_and_token_counts()
    {
        const string responseJson = """
        {
          "message": {
            "role": "assistant",
            "content": "All tests pass."
          },
          "prompt_eval_count": 312,
          "eval_count": 48
        }
        """;

        var handler = new RecordingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);
        var messages = new List<ChatMessage>
        {
            new("system", "You are a coding assistant."),
            new("user", "Run the test suite.")
        };

        var result = await client.ChatAsync(
            model: "qwen2.5-coder:14b",
            temperature: 0.25,
            messages: messages,
            tools: AgentTools.Definitions);

        result.Message.Role.ShouldBe("assistant");
        result.Message.Content.ShouldBe("All tests pass.");
        result.Message.ToolCalls.ShouldBeNull();
        result.PromptTokens.ShouldBe(312);
        result.OutputTokens.ShouldBe(48);

        handler.Requests.Count.ShouldBe(1);
        handler.Requests[0].Method.ShouldBe(HttpMethod.Post);
        handler.Requests[0].RequestUri!.PathAndQuery.ShouldBe("/api/chat");

        using var sent = JsonDocument.Parse(handler.RequestBodies[0]!);
        var root = sent.RootElement;
        root.GetProperty("model").GetString().ShouldBe("qwen2.5-coder:14b");
        root.GetProperty("stream").GetBoolean().ShouldBeFalse();
        root.GetProperty("keep_alive").GetString().ShouldBe("30m");
        root.GetProperty("options").GetProperty("temperature").GetDouble().ShouldBe(0.25);
        root.GetProperty("options").GetProperty("num_ctx").GetInt32().ShouldBe(16384);
        root.GetProperty("messages").GetArrayLength().ShouldBe(2);
        root.GetProperty("tools").GetArrayLength().ShouldBe(AgentTools.Definitions.Length);
    }

    // ---------- ChatAsync: tool_calls ----------

    // Co testuje: deserializację tablicy tool_calls (nazwa funkcji i argumenty JSON) z odpowiedzi modelu.
    // Po co: umożliwia AgentRunnerowi wykonywanie kolejnych wywołań narzędzi w pętli agentowej.
    [Fact]
    public async Task ChatAsync_parses_tool_calls_with_function_name_and_arguments()
    {
        const string responseJson = """
        {
          "message": {
            "role": "assistant",
            "content": "",
            "tool_calls": [
              {
                "function": {
                  "name": "read_file",
                  "arguments": {
                    "path": "src/Program.cs"
                  }
                }
              }
            ]
          },
          "prompt_eval_count": 150,
          "eval_count": 25
        }
        """;

        var handler = new RecordingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);

        var result = await client.ChatAsync(
            model: "qwen2.5-coder:7b",
            temperature: 0.1,
            messages: [new("user", "Inspect Program.cs")],
            tools: AgentTools.Definitions);

        result.Message.Role.ShouldBe("assistant");
        result.Message.ToolCalls.ShouldNotBeNull();
        result.Message.ToolCalls.Count.ShouldBe(1);
        result.Message.ToolCalls[0].Function.Name.ShouldBe("read_file");
        result.Message.ToolCalls[0].Function.Arguments.GetProperty("path").GetString()
            .ShouldBe("src/Program.cs");
    }

    // ---------- ChatAsync: Missing Token Counts ----------

    // Co testuje: przyjęcie wartości 0 dla prompt_eval_count / eval_count, gdy Ollama ich nie zwróci.
    // Po co: zapobiega błędom NullReference/deserializacji przy starszych lub niestandardowych odpowiedziach modeli.
    [Fact]
    public async Task ChatAsync_defaults_token_counts_to_zero_when_omitted()
    {
        const string responseJson = """
        {
          "message": {
            "role": "assistant",
            "content": "Done."
          }
        }
        """;

        var handler = new RecordingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);

        var result = await client.ChatAsync(
            model: "llama3.2",
            temperature: 0.5,
            messages: [new("user", "Hi")],
            tools: []);

        result.Message.Content.ShouldBe("Done.");
        result.PromptTokens.ShouldBe(0);
        result.OutputTokens.ShouldBe(0);
    }

    // ---------- ChatAsync: Non-2xx Errors ----------

    // Co testuje: rzucanie wyjątku z kodem błędu (np. 404 brak modelu, 500 awaria runnera) dla odpowiedzi nie-2xx.
    // Po co: pozwala AgentRunnerowi zapisać czytelny błąd w logach i zakończyć zadanie statusem Failed.
    [Theory]
    [InlineData(HttpStatusCode.NotFound, 404, """{"error":"model 'missing:latest' not found"}""")]
    [InlineData(HttpStatusCode.InternalServerError, 500, """{"error":"runner process terminated"}""")]
    public async Task ChatAsync_throws_InvalidOperationException_on_non_2xx_response(
        HttpStatusCode status, int expectedCode, string errorBody)
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(status)
            {
                Content = new StringContent(errorBody, Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);

        var ex = await Should.ThrowAsync<InvalidOperationException>(() =>
            client.ChatAsync(
                model: "missing:latest",
                temperature: 0.2,
                messages: [new("user", "Hello")],
                tools: []));

        ex.Message.ShouldContain($"Ollama returned {expectedCode}:");
        ex.Message.ShouldContain(errorBody);
    }

    // ---------- ListModelsAsync ----------

    // Co testuje: pobieranie listy modeli z /api/tags, sortowanie alfabetyczne i obsługę braku pola details.
    // Po co: zasila selektor modeli w zakładce AgentsTab na frontendzie bez wywalania się na lokalnych modelach bez metadanych.
    [Fact]
    public async Task ListModelsAsync_parses_details_handles_missing_details_and_sorts_by_name()
    {
        const string tagsJson = """
        {
          "models": [
            {
              "name": "qwen2.5-coder:14b",
              "size": 8988124069,
              "details": {
                "parameter_size": "14.8B",
                "quantization_level": "Q4_K_M"
              }
            },
            {
              "name": "custom-local-model:latest",
              "size": 1024000
            }
          ]
        }
        """;

        var handler = new RecordingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(tagsJson, Encoding.UTF8, "application/json")
            }));

        var client = CreateClient(handler);

        var models = await client.ListModelsAsync();

        handler.Requests.Count.ShouldBe(1);
        handler.Requests[0].Method.ShouldBe(HttpMethod.Get);
        handler.Requests[0].RequestUri!.PathAndQuery.ShouldBe("/api/tags");

        models.Count.ShouldBe(2);
        models[0].Name.ShouldBe("custom-local-model:latest");
        models[0].SizeBytes.ShouldBe(1024000);
        models[0].ParameterSize.ShouldBeNull();
        models[0].Quantization.ShouldBeNull();

        models[1].Name.ShouldBe("qwen2.5-coder:14b");
        models[1].SizeBytes.ShouldBe(8988124069);
        models[1].ParameterSize.ShouldBe("14.8B");
        models[1].Quantization.ShouldBe("Q4_K_M");
    }
}