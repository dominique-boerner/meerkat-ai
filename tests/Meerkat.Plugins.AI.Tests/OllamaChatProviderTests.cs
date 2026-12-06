using System.Net;
using System.Net.Http;
using System.Text.Json;
using Meerkat.Plugins.AI.Chat;

namespace Meerkat.Plugins.AI.Tests;

public class OllamaChatProviderTests
{
    private static readonly Uri Endpoint = new("http://localhost:11434");

    private static readonly IReadOnlyList<ChatTurn> Question = [new(ChatRole.User, "Hi")];

    [Fact]
    public async Task Answer_is_returned_piece_by_piece_until_done()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Text(
            """
            {"message":{"role":"assistant","content":"Hel"},"done":false}
            {"message":{"role":"assistant","content":"lo"},"done":false}

            {"message":{"role":"assistant","content":""},"done":true}
            {"message":{"role":"assistant","content":"never read"},"done":false}
            """));
        var provider = new OllamaChatProvider(Endpoint, "llama3.2", handler);

        var pieces = await CollectAsync(provider.AnswerAsync(Question, CancellationToken.None));

        Assert.Equal(["Hel", "lo"], pieces);
    }

    [Fact]
    public async Task Request_names_the_model_and_carries_the_conversation_after_the_system_prompt()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Text("""{"done":true}"""));
        var provider = new OllamaChatProvider(new Uri("http://box:1234/"), "qwen", handler);
        IReadOnlyList<ChatTurn> conversation = [new(ChatRole.User, "One"), new(ChatRole.Assistant, "Two"), new(ChatRole.User, "Three")];

        await CollectAsync(provider.AnswerAsync(conversation, CancellationToken.None));

        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://box:1234/api/chat", request.RequestUri!.AbsoluteUri);
        using var json = JsonDocument.Parse(body!);
        Assert.Equal("qwen", json.RootElement.GetProperty("model").GetString());
        Assert.True(json.RootElement.GetProperty("stream").GetBoolean());
        var messages = json.RootElement.GetProperty("messages").EnumerateArray()
            .Select(message => (Role: message.GetProperty("role").GetString(), Content: message.GetProperty("content").GetString()))
            .ToList();
        Assert.Equal("system", messages[0].Role);
        Assert.Equal([("user", "One"), ("assistant", "Two"), ("user", "Three")], messages.Skip(1));

        // Whether to think first is left to the model, and to a version of Ollama that does not know the field.
        Assert.False(json.RootElement.TryGetProperty("think", out _));
    }

    [Fact]
    public async Task Quick_answer_asks_the_model_not_to_think_first()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Text("""{"message":{"content":"Yes"},"done":true}"""));
        var provider = new OllamaChatProvider(Endpoint, "gemma4", handler);

        var pieces = await CollectAsync(provider.AnswerQuicklyAsync(Question, CancellationToken.None));

        Assert.Equal(["Yes"], pieces);
        using var json = JsonDocument.Parse(Assert.Single(handler.Requests).Body!);
        Assert.False(json.RootElement.GetProperty("think").GetBoolean());
    }

    [Fact]
    public async Task Error_in_the_stream_ends_the_answer_with_what_Ollama_said()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Text(
            """
            {"message":{"content":"Par"},"done":false}
            {"error":"out of memory"}
            """));
        var provider = new OllamaChatProvider(Endpoint, "llama3.2", handler);
        var pieces = new List<string>();

        var exception = await Assert.ThrowsAsync<ChatException>(async () =>
        {
            await foreach (var piece in provider.AnswerAsync(Question, CancellationToken.None))
            {
                pieces.Add(piece);
            }
        });

        Assert.Equal(["Par"], pieces);
        Assert.Equal("Ollama: out of memory", exception.Message);
    }

    [Fact]
    public async Task Refused_request_says_what_Ollama_said()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Text("""{"error":"model 'nope' not found"}""", HttpStatusCode.NotFound));
        var provider = new OllamaChatProvider(Endpoint, "nope", handler);

        var exception = await Assert.ThrowsAsync<ChatException>(() => CollectAsync(provider.AnswerAsync(Question, CancellationToken.None)));

        Assert.Equal("Ollama: model 'nope' not found", exception.Message);
    }

    [Fact]
    public async Task Refused_request_without_a_reason_names_the_status()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Text("<html>Bad gateway</html>", HttpStatusCode.BadGateway));
        var provider = new OllamaChatProvider(Endpoint, "llama3.2", handler);

        var exception = await Assert.ThrowsAsync<ChatException>(() => provider.ListModelsAsync(CancellationToken.None));

        Assert.Equal("Ollama: HTTP 502", exception.Message);
    }

    [Fact]
    public async Task Ollama_that_is_not_running_is_named_as_the_reason()
    {
        var handler = new FakeHttpHandler((_, _) => throw new HttpRequestException("Connection refused"));
        var provider = new OllamaChatProvider(Endpoint, "llama3.2", handler);

        var exception = await Assert.ThrowsAsync<ChatException>(() => CollectAsync(provider.AnswerAsync(Question, CancellationToken.None)));

        Assert.Equal("Ollama does not answer at localhost:11434. Is it running?", exception.Message);
    }

    [Fact]
    public async Task Something_else_at_the_address_is_not_taken_for_Ollama()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Text("<html>Welcome to nginx</html>"));
        var provider = new OllamaChatProvider(Endpoint, "llama3.2", handler);

        var exception = await Assert.ThrowsAsync<ChatException>(() => provider.ListModelsAsync(CancellationToken.None));

        Assert.StartsWith("What answered is not Ollama", exception.Message);
    }

    [Fact]
    public async Task Models_are_listed_by_name_in_order()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Text("""{"models":[{"name":"qwen2.5:7b","size":1},{"name":"Llama3.2:latest"}]}"""));
        var provider = new OllamaChatProvider(Endpoint, string.Empty, handler);

        var models = await provider.ListModelsAsync(CancellationToken.None);

        Assert.Equal(["Llama3.2:latest", "qwen2.5:7b"], models);
        Assert.Equal("http://localhost:11434/api/tags", handler.Requests[0].Request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Stopping_ends_the_answer_as_cancelled_not_as_a_failure()
    {
        using var stop = new CancellationTokenSource();
        var handler = new FakeHttpHandler((_, _) =>
        {
            stop.Cancel();
            throw new TaskCanceledException();
        });
        var provider = new OllamaChatProvider(Endpoint, "llama3.2", handler);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CollectAsync(provider.AnswerAsync(Question, stop.Token)));
    }

    private static async Task<List<string>> CollectAsync(IAsyncEnumerable<string> answer)
    {
        var pieces = new List<string>();
        await foreach (var piece in answer)
        {
            pieces.Add(piece);
        }

        return pieces;
    }
}
