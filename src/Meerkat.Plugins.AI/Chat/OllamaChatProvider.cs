using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Meerkat.Plugins.AI.Chat;

/// <summary>Answers with a model that Ollama runs, on this computer or on another one.</summary>
public sealed class OllamaChatProvider : IChatProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private readonly string _model;

    /// <param name="handler">Replaces the network in tests.</param>
    public OllamaChatProvider(Uri endpoint, string model, HttpMessageHandler? handler = null)
    {
        _endpoint = endpoint;
        _model = model;

        // A model that is not in memory yet is loaded before the first byte is answered, which takes a while.
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromMinutes(5);
    }

    public IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions: null, think: null, cancellationToken);

    public IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, string? instructions, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions, think: null, cancellationToken);

    /// <summary>
    /// Without the thinking some models of Ollama do before they answer: for a question about ten lines
    /// of a log it adds nothing but most of a minute.
    /// </summary>
    public IAsyncEnumerable<string> AnswerQuicklyAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions: null, think: false, cancellationToken);

    /// <param name="think">Null leaves it to the model, and leaves the field out for a version of Ollama that does not know it.</param>
    private async IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, string? instructions, bool? think, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var body = new ChatRequest(
            _model,
            [
                new ChatRequestMessage("system", ChatPrompt.SystemWith(instructions)),
                .. conversation.Select(turn => new ChatRequestMessage(turn.Role == ChatRole.User ? "user" : "assistant", turn.Text)),
            ],
            Stream: true,
            Think: think);
        using var request = new HttpRequestMessage(HttpMethod.Post, Address("api/chat"))
        {
            Content = JsonContent.Create(body, options: JsonOptions),
        };
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);

        // One JSON object per line, the last of them with "done".
        while (await ReadLineAsync(reader, cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            var chunk = Parse<ChatChunk>(line);
            if (!string.IsNullOrEmpty(chunk.Error))
            {
                throw new ChatException($"Ollama: {chunk.Error}");
            }

            if (!string.IsNullOrEmpty(chunk.Message?.Content))
            {
                yield return chunk.Message.Content;
            }

            if (chunk.Done)
            {
                yield break;
            }
        }
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Address("api/tags"));
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return
        [
            .. (Parse<TagsResponse>(text).Models ?? [])
                .Select(model => model.Name)
                .Where(name => !string.IsNullOrEmpty(name))
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }

    private static T Parse<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new JsonException("The answer is empty.");
        }
        catch (JsonException exception)
        {
            throw new ChatException("What answered is not Ollama, or a version this plugin does not understand.", exception);
        }
    }

    private static string? ErrorIn(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<ChatChunk>(body, JsonOptions)?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private Uri Address(string path) => new(new Uri(_endpoint.AbsoluteUri.TrimEnd('/') + "/"), path);

    private async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException)
        {
            throw new ChatException($"The connection to Ollama at {_endpoint.Authority} broke off.", exception);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new ChatException($"Ollama does not answer at {_endpoint.Authority}. Is it running?", exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ChatException($"Ollama at {_endpoint.Authority} took too long to answer.", exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new ChatException($"Ollama: {ErrorIn(text) ?? $"HTTP {(int)response.StatusCode}"}");
        }
    }

    private sealed record ChatRequest(string Model, IReadOnlyList<ChatRequestMessage> Messages, bool Stream, bool? Think = null);

    private sealed record ChatRequestMessage(string Role, string Content);

    private sealed record ChatChunk(ChatChunkMessage? Message, bool Done, string? Error);

    private sealed record ChatChunkMessage(string? Content);

    private sealed record TagsResponse(IReadOnlyList<TagsModel>? Models);

    private sealed record TagsModel(string Name);
}
