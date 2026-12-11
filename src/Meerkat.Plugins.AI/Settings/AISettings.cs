using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;

namespace Meerkat.Plugins.AI.Settings;

public enum AIProviderKind
{
    Claude,
    Ollama,

    /// <summary>Claude Code, the command line of Anthropic, with its own sign-in instead of an API key.</summary>
    ClaudeCode,
}

/// <summary>What is kept in the settings file. The API key is not among it.</summary>
public sealed class AISettings
{
    public const string DefaultOllamaEndpoint = "http://localhost:11434";

    public AIProviderKind Provider { get; set; } = AIProviderKind.Claude;

    public string ClaudeModel { get; set; } = ClaudeChatProvider.DefaultModel;

    public string OllamaEndpoint { get; set; } = DefaultOllamaEndpoint;

    /// <summary>Empty until the user chose one of the models Ollama has.</summary>
    public string OllamaModel { get; set; } = string.Empty;

    /// <summary>The model Claude Code is asked for; "default" leaves it to what Claude Code is set to.</summary>
    public string ClaudeCodeModel { get; set; } = ClaudeCodeChatProvider.DefaultModel;

    /// <summary>
    /// Whether a briefing is written as soon as something breaks. Null leaves it to the provider: by
    /// itself with Ollama, where nothing leaves the computer, and on request with Claude.
    /// </summary>
    public bool? BriefAutomatically { get; set; }

    /// <summary>
    /// Whether the model may write into the notes: when asked to note something, or where an answer is
    /// one to keep. What it wrote and where is said under the answer.
    /// </summary>
    public bool WritesNotes { get; set; } = true;

    /// <summary>
    /// Whether the model reads the notes to answer a question. Off until the user switches it on: the
    /// titles of the notes go along with a question then, and the notes the model asks for.
    /// </summary>
    public bool ReadsNotes { get; set; }

    /// <summary>The folder of the notes in which a note of its own is created; empty for the top level.</summary>
    public string NotesFolder { get; set; } = "AI";

    /// <summary>
    /// Whether what the widgets report goes along with a question. A briefing reads the reports
    /// whatever this says: it is asked for, and it is about nothing else.
    /// </summary>
    public bool SendsReports { get; set; } = true;

    /// <summary>Whether "Why did it fail?" is offered on what a widget reports as wrong.</summary>
    public bool ExplainsFailures { get; set; } = true;

    /// <summary>The settings as they are, to change one of them and store the rest as it was.</summary>
    public AISettings Copy()
    {
        var copy = (AISettings)MemberwiseClone();
        copy.LeftOutSections = [.. LeftOutSections];
        return copy;
    }

    /// <summary>
    /// The sections of reports that are not sent to the model, each as <see cref="Findings.ReportReader.Key"/>
    /// names it, such as "pipeline-failed/log". What is not named here is sent.
    /// </summary>
    public List<string> LeftOutSections { get; set; } = [];

    /// <summary>The address as a web address, or null if what is stored is none, as after an edit of the file by hand.</summary>
    public static Uri? ParseEndpoint(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri
            : null;
}

/// <summary>
/// The settings as they are stored right now, the key that belongs to them, and the provider that
/// follows from both.
/// </summary>
public sealed class AISettingsSource : IChatProviderSource
{
    private const string ApiKeySecret = AIWidget.WidgetId + ":claude-api-key";
    private const string ApiKeyVariable = "ANTHROPIC_API_KEY";

    private readonly IWidgetSettingsStore _store;
    private readonly IWidgetSecretStore _secrets;
    private readonly Func<string?> _findClaudeCode;

    /// <param name="findClaudeCode">Replaces the search for Claude Code on this computer in tests.</param>
    public AISettingsSource(IWidgetSettingsStore store, IWidgetSecretStore secrets, Func<string?>? findClaudeCode = null)
    {
        _findClaudeCode = findClaudeCode ?? ClaudeCodeChatProvider.Find;
        _store = store;
        _secrets = secrets;
        Current = store.Load<AISettings>(AIWidget.WidgetId);

        // The file was edited by hand: what was loaded before is out of date.
        store.Reloaded += (_, _) =>
        {
            Current = _store.Load<AISettings>(AIWidget.WidgetId);
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler? Changed;

    public AISettings Current { get; private set; }

    public bool HasStoredApiKey => !string.IsNullOrEmpty(_secrets.Read(ApiKeySecret));

    /// <summary>True if no key is stored but the environment brings one, as it does for other tools of Anthropic.</summary>
    public bool UsesApiKeyOfEnvironment => !HasStoredApiKey && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ApiKeyVariable));

    public string Title => Current.Provider switch
    {
        AIProviderKind.Claude => $"Claude · {Current.ClaudeModel}",
        AIProviderKind.ClaudeCode => Current.ClaudeCodeModel is "" or ClaudeCodeChatProvider.DefaultModel ? "Claude Code" : $"Claude Code · {Current.ClaudeCodeModel}",
        _ => $"Ollama · {(Current.OllamaModel.Length == 0 ? "no model" : Current.OllamaModel)}",
    };

    /// <summary>Where Claude Code is installed, or null if it is not.</summary>
    public string? ClaudeCodePath => _findClaudeCode();

    public bool BriefsAutomatically => Current.BriefAutomatically ?? Current.Provider == AIProviderKind.Ollama;

    public bool SendsReports => Current.SendsReports;

    public const string MissingClaudeCode = "Claude Code is not installed on this computer, or not on the PATH. Install it and sign in, or choose another provider in the settings.";

    public string? SetupHint => Current.Provider switch
    {
        AIProviderKind.Claude when ApiKey is null => "Enter an API key for Claude in the settings, or choose Ollama there to use a model on this computer.",
        AIProviderKind.Ollama when AISettings.ParseEndpoint(Current.OllamaEndpoint) is null => "The address of Ollama in the settings is not a web address.",
        AIProviderKind.Ollama when Current.OllamaModel.Length == 0 => "Choose one of the models of Ollama in the settings.",
        AIProviderKind.ClaudeCode when ClaudeCodePath is null => MissingClaudeCode,
        _ => null,
    };

    private string? ApiKey => _secrets.Read(ApiKeySecret) is { Length: > 0 } stored
        ? stored
        : Environment.GetEnvironmentVariable(ApiKeyVariable) is { Length: > 0 } fromEnvironment ? fromEnvironment : null;

    public IChatProvider? Create()
    {
        if (SetupHint is not null)
        {
            return null;
        }

        return Current.Provider switch
        {
            AIProviderKind.Claude => new ClaudeChatProvider(ApiKey, Current.ClaudeModel),
            AIProviderKind.ClaudeCode => new ClaudeCodeChatProvider(ClaudeCodePath!, Current.ClaudeCodeModel),
            _ => new OllamaChatProvider(AISettings.ParseEndpoint(Current.OllamaEndpoint)!, Current.OllamaModel),
        };
    }

    /// <summary>A provider for Claude with the key that is in use, to read the models of the account; null without a key.</summary>
    public IChatProvider? CreateClaude(string? newApiKey = null) =>
        (newApiKey ?? ApiKey) is { } key ? new ClaudeChatProvider(key, Current.ClaudeModel) : null;

    public void Update(AISettings settings)
    {
        Current = settings;
        _store.Save(AIWidget.WidgetId, settings);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void WriteApiKey(string apiKey)
    {
        _secrets.Write(ApiKeySecret, apiKey);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void DeleteApiKey()
    {
        _secrets.Delete(ApiKeySecret);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
