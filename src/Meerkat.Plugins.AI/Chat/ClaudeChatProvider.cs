using System.Runtime.CompilerServices;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace Meerkat.Plugins.AI.Chat;

/// <summary>Answers with a model of Anthropic, over the Claude API.</summary>
public sealed class ClaudeChatProvider : IChatProvider
{
    public const string DefaultModel = "claude-opus-5-5";

    /// <summary>What is offered before the list of the account could be read.</summary>
    public static readonly IReadOnlyList<string> KnownModels =
    [
        "claude-opus-5-5",
        "claude-sonnet-5-5",
        "claude-haiku-5-5",
        "claude-fable-5-2",
    ];

    private const string FallbackBeta = "server-side-fallback-2026-07-01";

    /// <summary>
    /// The models whose safety classifiers may decline a harmless question, and for which the API can
    /// hand the request to another model instead of ending without an answer.
    /// </summary>
    private static readonly HashSet<string> ModelsWithFallback = new(StringComparer.Ordinal)
    {
        "claude-fable-5-2",
        "claude-fable-5-1",
        "claude-opus-5-5",
        "claude-opus-5",
        "claude-sonnet-5-5",
    };

    private readonly AnthropicClient _client;
    private readonly string _model;

    /// <param name="apiKey">Null leaves the key to the environment, where the SDK looks for ANTHROPIC_API_KEY.</param>
    public ClaudeChatProvider(string? apiKey, string model)
    {
        _client = apiKey is null ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey };
        _model = model;
    }

    public IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions: null, cancellationToken);

    public async IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, string? instructions, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var withFallback = ModelsWithFallback.Contains(_model);
        var parameters = new MessageCreateParams
        {
            Model = _model,
            MaxTokens = 64000,
            System = ChatPrompt.SystemWith(instructions),
            Messages = [.. conversation.Select(ToParam)],
            Betas = withFallback ? [FallbackBeta] : null,
            Fallbacks = withFallback ? (BetaFallbacksParam)new Default() : null,
        };

        var events = _client.Beta.Messages.CreateStreaming(parameters, cancellationToken: cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (events.ConfigureAwait(false))
        {
            while (true)
            {
                // A yield is not allowed where exceptions are caught, so the stream is advanced by hand.
                try
                {
                    if (!await events.MoveNextAsync().ConfigureAwait(false))
                    {
                        yield break;
                    }
                }
                catch (Exception exception) when (Translate(exception) is { } translated)
                {
                    throw translated;
                }

                var streamEvent = events.Current;
                if (streamEvent.TryPickContentBlockDelta(out var blockDelta) && blockDelta.Delta.TryPickText(out var text))
                {
                    yield return text.Text;
                }
                else if (streamEvent.TryPickDelta(out var messageDelta) && messageDelta.Delta.StopReason == BetaStopReason.Refusal)
                {
                    throw new ChatException("Claude declined to answer this. Ask in other words, or choose another model in the settings.");
                }
            }
        }
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var page = await _client.Models.List(cancellationToken: cancellationToken).ConfigureAwait(false);
            return [.. page.Items.Select(model => model.ID)];
        }
        catch (Exception exception) when (Translate(exception) is { } translated)
        {
            throw translated;
        }
    }

    private static BetaMessageParam ToParam(ChatTurn turn) => turn.Role == ChatRole.User
        ? new BetaUserMessageParam { Content = turn.Text }
        : new BetaAssistantMessageParam { Content = turn.Text };

    /// <summary>Says what went wrong in words the user can act on; null for what is not a failure of the API.</summary>
    private ChatException? Translate(Exception exception) => exception switch
    {
        AnthropicUnauthorizedException => new ChatException("Claude does not accept the API key. Enter a valid one in the settings.", exception),
        AnthropicForbiddenException => new ChatException($"The API key may not use {_model}.", exception),
        AnthropicNotFoundException => new ChatException($"Claude does not know the model {_model}. Choose another one in the settings.", exception),
        AnthropicRateLimitException => new ChatException("Claude is asked too often right now. Try again in a moment.", exception),
        Anthropic5xxException => new ChatException("Claude has trouble on its side. Try again in a moment.", exception),
        AnthropicApiException api => new ChatException($"Claude refused the request: {api.Message}", exception),
        AnthropicIOException or System.Net.Http.HttpRequestException => new ChatException("Claude cannot be reached. Is there a connection to the internet?", exception),
        _ => null,
    };
}
