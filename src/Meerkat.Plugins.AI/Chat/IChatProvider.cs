namespace Meerkat.Plugins.AI.Chat;

/// <summary>A model that answers a conversation, wherever it runs.</summary>
public interface IChatProvider
{
    /// <summary>
    /// Answers the last turn of the conversation and returns the answer piece by piece, as it is written.
    /// </summary>
    /// <exception cref="ChatException">The answer could not be given; the message says why, for the user.</exception>
    IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions: null, cancellationToken);

    /// <summary>Answers like the above, with something the model is told for this answer on top of <see cref="ChatPrompt.System"/>.</summary>
    /// <param name="instructions">What the model is told in addition, such as that it can write notes; null for nothing.</param>
    IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, string? instructions, CancellationToken cancellationToken);

    /// <summary>
    /// Answers like <see cref="AnswerAsync"/>, but straight away where the model would otherwise think it
    /// through first: for a short question whose answer somebody is waiting for.
    /// </summary>
    IAsyncEnumerable<string> AnswerQuicklyAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, cancellationToken);

    /// <summary>The models that can be chosen, by the name they are asked for.</summary>
    /// <exception cref="ChatException">The provider could not be reached or refused the request.</exception>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken);
}

/// <summary>A failure whose message is written for the user and shown as it is.</summary>
public sealed class ChatException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>Creates the provider the user chose, and says what is missing while there is none.</summary>
public interface IChatProviderSource
{
    /// <summary>Raised when another provider, model or key was chosen.</summary>
    event EventHandler? Changed;

    /// <summary>Who answers, for a line above the conversation: "Claude · claude-opus-5-5".</summary>
    string Title { get; }

    /// <summary>True if a briefing is to be written as soon as something breaks, without being asked for.</summary>
    bool BriefsAutomatically { get; }

    /// <summary>True if what the widgets report goes along with a question; a briefing reads it either way.</summary>
    bool SendsReports => true;

    /// <summary>What the user has to do before anything can be asked, or null if nothing is missing.</summary>
    string? SetupHint { get; }

    /// <summary>The provider as it is set up right now, or null while <see cref="SetupHint"/> says what is missing.</summary>
    IChatProvider? Create();
}
