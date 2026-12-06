using System.Collections.ObjectModel;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Views;

namespace Meerkat.Plugins.AI.Settings;

public sealed class AISettingsPage(AISettingsSource source) : IWidgetSettingsPage
{
    public Control CreateView() => new AISettingsView { DataContext = new AISettingsPageViewModel(source) };
}

/// <summary>
/// The page has no save button: a choice is stored when it is made, the address when it is a web
/// address, and the key once Claude accepted it.
/// </summary>
public sealed partial class AISettingsPageViewModel : ObservableObject
{
    private readonly AISettingsSource _source;
    private readonly Func<Uri, IChatProvider> _createOllama;
    private readonly Func<string?, IChatProvider?> _createClaude;
    private readonly Func<string, CancellationToken, Task<string>> _readClaudeCodeVersion;
    private bool _isLoading = true;

    // False as long as the user left it to the provider whether a briefing is written by itself.
    private bool _briefingChosen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClaude))]
    [NotifyPropertyChangedFor(nameof(IsOllama))]
    [NotifyPropertyChangedFor(nameof(IsClaudeCode))]
    private AIProviderKind _provider;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBriefOnRequest))]
    [NotifyPropertyChangedFor(nameof(IsBriefAutomatic))]
    [NotifyPropertyChangedFor(nameof(BriefingHint))]
    private bool _briefAutomatically;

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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotesHint))]
    private bool _writesNotes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotesHint))]
    private string _notesFolder;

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
        _briefingChosen = current.BriefAutomatically is not null;
        _briefAutomatically = source.BriefsAutomatically;
        _ollamaEndpoint = current.OllamaEndpoint;
        _writesNotes = current.WritesNotes;
        _notesFolder = current.NotesFolder;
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

    public bool IsBriefOnRequest
    {
        get => !BriefAutomatically;
        set
        {
            if (value)
            {
                ChooseBriefing(automatically: false);
            }
        }
    }

    public bool IsBriefAutomatic
    {
        get => BriefAutomatically;
        set
        {
            if (value)
            {
                ChooseBriefing(automatically: true);
            }
        }
    }

    public string BriefingHint => BriefAutomatically
        ? "A briefing is written as soon as a widget reports that something is wrong. What the widgets share is sent to the model without asking."
        : "A briefing is written when you ask for one. What the widgets share goes along with every question you ask, and with nothing else.";

    public string NotesHint => WritesNotes
        ? $"When you ask it to write something down, or ask for an assessment worth keeping, the model writes a note: a line into the scratchpad, or a note of its own {(NotesFolder.Trim().Length == 0 ? "at the top level of your notes" : $"in the folder \"{NotesFolder.Trim()}\"")}. Under the answer you read where it went. Needs the Notes widget."
        : "The model is not told about your notes and writes none.";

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

    partial void OnProviderChanged(AIProviderKind value)
    {
        // Left to the provider, the briefing follows it: by itself where nothing leaves the computer.
        if (!_briefingChosen)
        {
            BriefAutomatically = value == AIProviderKind.Ollama;
        }

        Store();
    }

    partial void OnBriefAutomaticallyChanged(bool value) => Store();

    private void ChooseBriefing(bool automatically)
    {
        _briefingChosen = true;
        if (BriefAutomatically == automatically)
        {
            Store();
        }
        else
        {
            BriefAutomatically = automatically;
        }
    }

    partial void OnWritesNotesChanged(bool value) => Store();

    partial void OnNotesFolderChanged(string value) => Store();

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

        var stored = _source.Current;
        _source.Update(new AISettings
        {
            Provider = Provider,
            ClaudeModel = ClaudeModel ?? stored.ClaudeModel,

            // An address that is none is not stored; the one stored last stays in place until it is right.
            OllamaEndpoint = AISettings.ParseEndpoint(OllamaEndpoint) is null ? stored.OllamaEndpoint : OllamaEndpoint.Trim(),
            OllamaModel = OllamaModel ?? string.Empty,
            ClaudeCodeModel = ClaudeCodeModel ?? stored.ClaudeCodeModel,
            BriefAutomatically = _briefingChosen ? BriefAutomatically : null,
            WritesNotes = WritesNotes,
            NotesFolder = NotesFolder.Trim(),
        });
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
