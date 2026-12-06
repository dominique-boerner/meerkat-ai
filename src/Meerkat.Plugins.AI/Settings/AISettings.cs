using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;

namespace Meerkat.Plugins.AI.Settings;

public enum AIProviderKind
{
    Claude,
    Ollama,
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

    /// <summary>
    /// Whether a briefing is written as soon as something breaks. Null leaves it to the provider: by
    /// itself with Ollama, where nothing leaves the computer, and on request with Claude.
    /// </summary>
    public bool? BriefAutomatically { get; set; }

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

    public AISettingsSource(IWidgetSettingsStore store, IWidgetSecretStore secrets)
    {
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

    public string Title => Current.Provider == AIProviderKind.Claude
        ? $"Claude · {Current.ClaudeModel}"
        : $"Ollama · {(Current.OllamaModel.Length == 0 ? "no model" : Current.OllamaModel)}";

    public bool BriefsAutomatically => Current.BriefAutomatically ?? Current.Provider == AIProviderKind.Ollama;

    public string? SetupHint => Current.Provider switch
    {
        AIProviderKind.Claude when ApiKey is null => "Enter an API key for Claude in the settings, or choose Ollama there to use a model on this computer.",
        AIProviderKind.Ollama when AISettings.ParseEndpoint(Current.OllamaEndpoint) is null => "The address of Ollama in the settings is not a web address.",
        AIProviderKind.Ollama when Current.OllamaModel.Length == 0 => "Choose one of the models of Ollama in the settings.",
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

        return Current.Provider == AIProviderKind.Claude
            ? new ClaudeChatProvider(ApiKey, Current.ClaudeModel)
            : new OllamaChatProvider(AISettings.ParseEndpoint(Current.OllamaEndpoint)!, Current.OllamaModel);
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
