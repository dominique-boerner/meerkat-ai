using System.Collections.ObjectModel;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Findings;
using Meerkat.Plugins.AI.Views;

namespace Meerkat.Plugins.AI.Settings;

/// <summary>
/// What can be set about the plugin. Who answers is a sign-in and lists of models that are read while
/// the page is open, which the plugin draws itself in the section above the options; what the plugin
/// may do, one function at a time, are options Meerkat draws.
/// </summary>
public sealed class AIWidgetSettings : IWidgetSettings
{
    public const string BriefOnRequest = "request";

    public const string BriefAutomatically = "automatic";

    private readonly AISettingsSource _source;

    public AIWidgetSettings(AISettingsSource source)
    {
        _source = source;

        // The section may have changed what an option shows: the briefing follows the provider until it was chosen.
        source.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    public string Description => "Which model explains failures, and what it may see.";

    public string OptionsTitle => "What it may do";

    public IReadOnlyList<WidgetOption> Options
    {
        get
        {
            var defaults = new AISettings();
            return
            [
                new WidgetToggleOption
                {
                    Title = "Send what the widgets report with a question",
                    Hint = "A question about the state of things needs it: \"Why is main red?\". Off, a question goes alone, and only a briefing reads what the widgets report.",
                    Default = defaults.SendsReports,
                    Get = () => _source.Current.SendsReports,
                    Set = value => Store(settings => settings.SendsReports = value),
                },
                new WidgetChoiceOption
                {
                    Title = "Write a briefing",
                    Hint = "A briefing says what is wrong, why, and what to do first. Written by itself, what the widgets report is sent to the model without a question.",
                    Choices = [new(BriefOnRequest, "On request"), new(BriefAutomatically, "When something breaks")],
                    Default = BriefOnRequest,
                    Get = () => _source.BriefsAutomatically ? BriefAutomatically : BriefOnRequest,
                    Set = value => Store(settings => settings.BriefAutomatically = value == BriefAutomatically),
                },
                new WidgetToggleOption
                {
                    Title = "Offer \"Why did it fail?\"",
                    Hint = "On what a widget reports as wrong, such as in the menu of a failed pipeline in Git. The report is sent to the model once you choose it.",
                    Default = defaults.ExplainsFailures,
                    Get = () => _source.Current.ExplainsFailures,
                    Set = value => Store(settings => settings.ExplainsFailures = value),
                },
                new WidgetToggleOption
                {
                    Title = "Read notes",
                    Hint = "To answer from what you wrote down: \"What did we decide about the release?\". The names of your notes go along with a question, and the notes the model then asks for, at most five. Under the answer you read which. Needs the Notes widget.",
                    Default = defaults.ReadsNotes,
                    Get = () => _source.Current.ReadsNotes,
                    Set = value => Store(settings => settings.ReadsNotes = value),
                },
                new WidgetToggleOption
                {
                    Title = "Write notes",
                    Hint = "When you ask it to write something down, or for an assessment worth keeping: a line in the scratchpad, or a note of its own. Under the answer you read where it went. Needs the Notes widget.",
                    Default = defaults.WritesNotes,
                    Get = () => _source.Current.WritesNotes,
                    Set = value => Store(settings => settings.WritesNotes = value),
                },
                new WidgetTextOption
                {
                    Title = "Folder for its notes",
                    Hint = "Where a note of its own is created, with \"/\" between folders. Empty for the top level of your notes.",
                    Default = defaults.NotesFolder,
                    Placeholder = "Top level",
                    IsAvailable = () => _source.Current.WritesNotes,
                    Get = () => _source.Current.NotesFolder,
                    Set = text =>
                    {
                        Store(settings => settings.NotesFolder = text.Trim().Trim('/').Trim());
                        return null;
                    },
                },
                .. FailedPipelineSections.Select(SectionOption),
            ];
        }
    }

    /// <summary>
    /// The parts of what the Git widget reports about a failed pipeline, which can be kept back one by
    /// one; how it went and for which commit is always sent. The ids are those of the Git widget.
    /// </summary>
    public static IReadOnlyList<(string Id, string Title, string Hint)> FailedPipelineSections { get; } =
    [
        ("stages", "Failed pipeline: send its stages", "Which stages there are and how each of them went."),
        ("jobs", "Failed pipeline: send the jobs that failed", "Their names, the reason GitLab or GitHub gives, and why a log could not be read."),
        ("log", "Failed pipeline: send the end of the logs", "The last lines of the log of each job that failed. A log can hold what a job printed by mistake, such as a token."),
        ("log-errors", "Failed pipeline: send the errors further up in the logs", "The lines before the end of a log that speak of an error. Without them a cause that is followed by cleanup is not seen."),
    ];

    /// <summary>The kind of report the Git widget writes for a pipeline or a workflow run that failed.</summary>
    public const string FailedPipelineKind = "pipeline-failed";

    private WidgetToggleOption SectionOption((string Id, string Title, string Hint) section)
    {
        var key = ReportReader.Key(FailedPipelineKind, section.Id);
        return new WidgetToggleOption
        {
            Title = section.Title,
            Hint = section.Hint,
            IsAdvanced = true,
            Default = true,
            Get = () => !_source.Current.LeftOutSections.Contains(key, StringComparer.OrdinalIgnoreCase),
            Set = value => Store(settings =>
            {
                settings.LeftOutSections.RemoveAll(entry => string.Equals(entry, key, StringComparison.OrdinalIgnoreCase));
                if (!value)
                {
                    settings.LeftOutSections.Add(key);
                }
            }),
        };
    }

    /// <summary>Who answers: the provider, its sign-in and its model.</summary>
    public Control CreateSection() => new AISettingsView { DataContext = new AISettingsPageViewModel(_source) };

    private void Store(Action<AISettings> change)
    {
        var settings = _source.Current.Copy();
        change(settings);
        _source.Update(settings);
    }
}

/// <summary>
/// The section of the settings that says who answers. It has no save button: a choice is stored when
/// it is made, the address when it is a web address, and the key once Claude accepted it.
/// </summary>
public sealed partial class AISettingsPageViewModel : ObservableObject
{
    private readonly AISettingsSource _source;
    private readonly Func<Uri, IChatProvider> _createOllama;
    private readonly Func<string?, IChatProvider?> _createClaude;
    private readonly Func<string, CancellationToken, Task<string>> _readClaudeCodeVersion;
    private bool _isLoading = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClaude))]
    [NotifyPropertyChangedFor(nameof(IsOllama))]
    [NotifyPropertyChangedFor(nameof(IsClaudeCode))]
    private AIProviderKind _provider;

    /// <summary>A newly entered key; empty keeps the stored one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStoredKeyPlaceholder))]
    private string _apiKey = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStoredKeyPlaceholder))]
    private bool _hasStoredApiKey;

    [ObservableProperty]
    private string _claudeStatus = string.Empty;

    [ObservableProperty]
    private bool _claudeFailed;

    [ObservableProperty]
    private string? _claudeModel;

    [ObservableProperty]
    private string? _claudeCodeModel;

    [ObservableProperty]
    private string _claudeCodeStatus = string.Empty;

    [ObservableProperty]
    private bool _claudeCodeFailed;

    [ObservableProperty]
    private string _ollamaEndpoint;

    [ObservableProperty]
    private string _ollamaStatus = string.Empty;

    [ObservableProperty]
    private bool _ollamaFailed;

    [ObservableProperty]
    private string? _ollamaModel;

    /// <param name="createOllama">Replaces Ollama in tests.</param>
    /// <param name="createClaude">Replaces Claude in tests. Is handed a newly typed key, or null for the one in use.</param>
    /// <param name="readClaudeCodeVersion">Replaces the start of Claude Code in tests. Is handed where it is installed.</param>
    public AISettingsPageViewModel(
        AISettingsSource source,
        Func<Uri, IChatProvider>? createOllama = null,
        Func<string?, IChatProvider?>? createClaude = null,
        Func<string, CancellationToken, Task<string>>? readClaudeCodeVersion = null)
    {
        _readClaudeCodeVersion = readClaudeCodeVersion ?? ClaudeCodeChatProvider.ReadVersionAsync;
        _source = source;
        _createOllama = createOllama ?? (endpoint => new OllamaChatProvider(endpoint, string.Empty));
        _createClaude = createClaude ?? source.CreateClaude;

        var current = source.Current;
        _provider = current.Provider;
        _ollamaEndpoint = current.OllamaEndpoint;
        _hasStoredApiKey = source.HasStoredApiKey;
        Offer(ClaudeModels, ClaudeChatProvider.KnownModels, current.ClaudeModel);
        _claudeModel = current.ClaudeModel;
        Offer(OllamaModels, [], current.OllamaModel);
        _ollamaModel = current.OllamaModel.Length == 0 ? null : current.OllamaModel;
        Offer(ClaudeCodeModels, ClaudeCodeChatProvider.KnownModels, current.ClaudeCodeModel);
        _claudeCodeModel = current.ClaudeCodeModel.Length == 0 ? ClaudeCodeChatProvider.DefaultModel : current.ClaudeCodeModel;
        _claudeStatus = source.UsesApiKeyOfEnvironment ? "Uses the key of the environment variable ANTHROPIC_API_KEY." : string.Empty;
        _isLoading = false;

        // What can be chosen is read right away, so the lists are complete without asking for them.
        Initialization = Task.WhenAll(LoadClaudeModelsAsync(newApiKey: null), LoadOllamaModelsAsync(), CheckClaudeCodeAsync());
    }

    /// <summary>Raised when a typed key was stored, for the view to empty the field it cannot be bound to.</summary>
    public event EventHandler? KeyStored;

    /// <summary>Completes when the lists of models were read, or could not be.</summary>
    public Task Initialization { get; }

    public ObservableCollection<string> ClaudeModels { get; } = [];

    public ObservableCollection<string> OllamaModels { get; } = [];

    public ObservableCollection<string> ClaudeCodeModels { get; } = [];

    public bool IsClaudeCode
    {
        get => Provider == AIProviderKind.ClaudeCode;
        set
        {
            if (value)
            {
                Provider = AIProviderKind.ClaudeCode;
            }
        }
    }

    public bool IsClaude
    {
        get => Provider == AIProviderKind.Claude;
        set
        {
            if (value)
            {
                Provider = AIProviderKind.Claude;
            }
        }
    }

    public bool IsOllama
    {
        get => Provider == AIProviderKind.Ollama;
        set
        {
            if (value)
            {
                Provider = AIProviderKind.Ollama;
            }
        }
    }

    /// <summary>The key itself is never read back into the page; dots stand in for it.</summary>
    public bool ShowStoredKeyPlaceholder => HasStoredApiKey && ApiKey.Length == 0;

    /// <summary>Stores the key that was typed, if Claude accepts it. Called when the field is left.</summary>
    [RelayCommand]
    private Task CheckApiKeyAsync() => ApiKey.Trim().Length == 0 ? Task.CompletedTask : LoadClaudeModelsAsync(ApiKey.Trim());

    [RelayCommand]
    private void RemoveApiKey()
    {
        _source.DeleteApiKey();
        HasStoredApiKey = false;
        ClaudeFailed = false;
        ClaudeStatus = _source.UsesApiKeyOfEnvironment ? "Uses the key of the environment variable ANTHROPIC_API_KEY." : string.Empty;
    }

    /// <summary>Looks for Claude Code and asks it for its version: also again, once it was installed while the page was open.</summary>
    [RelayCommand]
    private async Task CheckClaudeCodeAsync()
    {
        if (_source.ClaudeCodePath is not { } path)
        {
            ClaudeCodeFailed = true;
            ClaudeCodeStatus = "Not found. Install Claude Code and sign in with it once; it has to be on the PATH.";
            return;
        }

        try
        {
            var version = await _readClaudeCodeVersion(path, CancellationToken.None);
            ClaudeCodeFailed = false;
            ClaudeCodeStatus = $"Found · {version}. Answers go through its sign-in, not through an API key.";
        }
        catch (ChatException exception)
        {
            ClaudeCodeFailed = true;
            ClaudeCodeStatus = exception.Message;
        }
    }

    /// <summary>Reads the models again, for a model that was pulled while the page was open.</summary>
    [RelayCommand]
    private Task LoadOllamaModelsAsync()
    {
        if (AISettings.ParseEndpoint(OllamaEndpoint) is not { } endpoint)
        {
            OllamaFailed = true;
            OllamaStatus = "Not stored: this is not a web address, such as http://localhost:11434.";
            return Task.CompletedTask;
        }

        return LoadOllamaModelsAsync(endpoint);
    }

    // Left to the provider, the briefing follows it: by itself where nothing leaves the computer.
    // That is what the settings say as long as the user chose neither, so nothing is stored for it here.
    partial void OnProviderChanged(AIProviderKind value) => Store();

    partial void OnClaudeModelChanged(string? value) => Store();

    partial void OnOllamaModelChanged(string? value) => Store();

    partial void OnClaudeCodeModelChanged(string? value) => Store();

    partial void OnOllamaEndpointChanged(string value)
    {
        if (_isLoading)
        {
            return;
        }

        // A model of another Ollama is not one of this, so the list is read again for a new address.
        _ = LoadOllamaModelsAsync();
        Store();
    }

    private static void Offer(ObservableCollection<string> offered, IEnumerable<string> models, string? chosen)
    {
        offered.Clear();
        foreach (var model in models)
        {
            offered.Add(model);
        }

        // What is stored stays in the list even if it is not offered right now, as while Ollama is not running.
        if (!string.IsNullOrEmpty(chosen) && !offered.Contains(chosen))
        {
            offered.Insert(0, chosen);
        }
    }

    private void Store()
    {
        if (_isLoading)
        {
            return;
        }

        // What the options of the page set is none of the section's business and stays as it is stored.
        var stored = _source.Current;
        var settings = stored.Copy();
        settings.Provider = Provider;
        settings.ClaudeModel = ClaudeModel ?? stored.ClaudeModel;

        // An address that is none is not stored; the one stored last stays in place until it is right.
        settings.OllamaEndpoint = AISettings.ParseEndpoint(OllamaEndpoint) is null ? stored.OllamaEndpoint : OllamaEndpoint.Trim();
        settings.OllamaModel = OllamaModel ?? string.Empty;
        settings.ClaudeCodeModel = ClaudeCodeModel ?? stored.ClaudeCodeModel;
        _source.Update(settings);
    }

    private async Task LoadClaudeModelsAsync(string? newApiKey)
    {
        if (_createClaude(newApiKey) is not { } claude)
        {
            return;
        }

        try
        {
            var models = await claude.ListModelsAsync(CancellationToken.None);
            if (newApiKey is not null)
            {
                _source.WriteApiKey(newApiKey);
                HasStoredApiKey = true;
                ApiKey = string.Empty;
                KeyStored?.Invoke(this, EventArgs.Empty);
            }

            var chosen = ClaudeModel;
            _isLoading = true;
            Offer(ClaudeModels, models.Count == 0 ? ClaudeChatProvider.KnownModels : models, chosen);
            ClaudeModel = chosen;
            _isLoading = false;
            ClaudeFailed = false;
            ClaudeStatus = newApiKey is not null || _source.HasStoredApiKey
                ? "Connected. The key is stored in the keyring of your system."
                : "Connected with the key of the environment variable ANTHROPIC_API_KEY.";
        }
        catch (ChatException exception)
        {
            ClaudeFailed = true;
            ClaudeStatus = newApiKey is null ? exception.Message : $"Not stored: {exception.Message}";
        }
    }

    private async Task LoadOllamaModelsAsync(Uri endpoint)
    {
        try
        {
            var models = await _createOllama(endpoint).ListModelsAsync(CancellationToken.None);

            // An answer for an address that was edited in the meantime is of no use any more.
            if (AISettings.ParseEndpoint(OllamaEndpoint) != endpoint)
            {
                return;
            }

            var chosen = OllamaModel;
            _isLoading = true;
            Offer(OllamaModels, models, chosen);
            OllamaModel = chosen;
            _isLoading = false;
            OllamaFailed = false;
            OllamaStatus = models.Count switch
            {
                0 => "Ollama answers but has no model yet. Pull one, for example with: ollama pull llama3.2",
                1 => "Connected · 1 model",
                _ => $"Connected · {models.Count} models",
            };
        }
        catch (ChatException exception)
        {
            if (AISettings.ParseEndpoint(OllamaEndpoint) == endpoint)
            {
                OllamaFailed = true;
                OllamaStatus = exception.Message;
            }
        }
    }
}
