using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Settings;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>
/// These tests take the key of the environment away for the process, so that a developer who has one
/// gets the same results as the build server. Nothing here reaches the network.
/// </summary>
public class AISettingsTests
{
    private const string SecretKey = "meerkat-plugins-ai:claude-api-key";

    private readonly FakeSettingsStore _store = new();
    private readonly FakeSecretStore _secrets = new();

    // Where Claude Code is installed, as far as these tests are concerned: nowhere, unless one says so.
    private string? _claudeCode;

    public AISettingsTests() => Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);

    [Fact]
    public void Claude_without_a_key_is_not_set_up()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);

        Assert.NotNull(source.SetupHint);
        Assert.Null(source.Create());
        Assert.Equal("Claude · claude-opus-5-5", source.Title);
    }

    [Fact]
    public void Claude_with_a_stored_key_answers()
    {
        _secrets.Write(SecretKey, "sk-ant-test");
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);

        Assert.Null(source.SetupHint);
        Assert.True(source.HasStoredApiKey);
        Assert.IsType<ClaudeChatProvider>(source.Create());
    }

    [Fact]
    public void Claude_takes_the_key_of_the_environment_when_none_is_stored()
    {
        Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "sk-ant-from-environment");
        try
        {
            var source = new AISettingsSource(_store, _secrets, () => _claudeCode);

            Assert.Null(source.SetupHint);
            Assert.True(source.UsesApiKeyOfEnvironment);
            Assert.False(source.HasStoredApiKey);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);
        }
    }

    [Theory]
    [InlineData("http://localhost:11434", "", "Choose one of the models of Ollama in the settings.")]
    [InlineData("localhost", "llama3.2", "The address of Ollama in the settings is not a web address.")]
    [InlineData("ftp://box", "llama3.2", "The address of Ollama in the settings is not a web address.")]
    public void Ollama_says_what_is_missing(string endpoint, string model, string hint)
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        source.Update(new AISettings { Provider = AIProviderKind.Ollama, OllamaEndpoint = endpoint, OllamaModel = model });

        Assert.Equal(hint, source.SetupHint);
        Assert.Null(source.Create());
    }

    [Fact]
    public void Ollama_with_a_model_answers_and_needs_no_key()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        source.Update(new AISettings { Provider = AIProviderKind.Ollama, OllamaModel = "llama3.2" });

        Assert.Null(source.SetupHint);
        Assert.IsType<OllamaChatProvider>(source.Create());
        Assert.Equal("Ollama · llama3.2", source.Title);
    }

    [Fact]
    public void Every_change_is_stored_and_announced()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var changes = 0;
        source.Changed += (_, _) => changes++;

        source.Update(new AISettings { ClaudeModel = "claude-haiku-5-5" });
        source.WriteApiKey("sk-ant-test");
        source.DeleteApiKey();

        Assert.Equal(3, changes);
        Assert.Equal("claude-haiku-5-5", _store.Load<AISettings>(AIWidget.WidgetId).ClaudeModel);
        Assert.Null(_secrets.Read(SecretKey));
    }

    [Fact]
    public void Settings_file_edited_by_hand_is_read_again()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var changes = 0;
        source.Changed += (_, _) => changes++;

        _store.Save(AIWidget.WidgetId, new AISettings { Provider = AIProviderKind.Ollama, OllamaModel = "qwen" });
        _store.RaiseReloaded();

        Assert.Equal(1, changes);
        Assert.Equal("Ollama · qwen", source.Title);
    }

    [Fact]
    public async Task Page_offers_the_models_of_Ollama_and_keeps_the_stored_one_in_the_list()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        source.Update(new AISettings { Provider = AIProviderKind.Ollama, OllamaModel = "gone:latest" });
        var ollama = new FakeChatProvider { Models = ["llama3.2", "qwen"] };

        var page = new AISettingsPageViewModel(source, _ => ollama);
        await page.Initialization;

        Assert.Equal(["gone:latest", "llama3.2", "qwen"], page.OllamaModels);
        Assert.Equal("gone:latest", page.OllamaModel);
        Assert.Equal("Connected · 2 models", page.OllamaStatus);
        Assert.False(page.OllamaFailed);
        Assert.True(page.IsOllama);

        // Reading the list is not a change of the user and must not store anything.
        Assert.Equal("gone:latest", source.Current.OllamaModel);
    }

    [Fact]
    public void Claude_Code_needs_no_key_but_has_to_be_installed()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        source.Update(new AISettings { Provider = AIProviderKind.ClaudeCode });

        Assert.Equal(AISettingsSource.MissingClaudeCode, source.SetupHint);
        Assert.Null(source.Create());
        Assert.Equal("Claude Code", source.Title);
        Assert.False(source.BriefsAutomatically);

        _claudeCode = "/usr/bin/claude";
        source.Update(new AISettings { Provider = AIProviderKind.ClaudeCode, ClaudeCodeModel = "sonnet" });

        Assert.Null(source.SetupHint);
        Assert.IsType<ClaudeCodeChatProvider>(source.Create());
        Assert.Equal("Claude Code · sonnet", source.Title);
    }

    [Fact]
    public async Task Page_says_whether_Claude_Code_was_found_and_stores_its_model()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var asked = new List<string>();
        var fails = false;
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider(), readClaudeCodeVersion: (path, _) =>
        {
            asked.Add(path);
            return fails ? Task.FromException<string>(new ChatException("Claude Code did not answer.")) : Task.FromResult("2.1.337 (Claude Code)");
        });
        await page.Initialization;

        Assert.True(page.ClaudeCodeFailed);
        Assert.StartsWith("Not found.", page.ClaudeCodeStatus);
        Assert.Empty(asked);
        Assert.Equal(["default", "fable", "opus", "sonnet", "haiku"], page.ClaudeCodeModels);
        Assert.Equal("default", page.ClaudeCodeModel);

        // It was installed while the page was open.
        _claudeCode = "/usr/bin/claude";
        await page.CheckClaudeCodeCommand.ExecuteAsync(null);

        Assert.False(page.ClaudeCodeFailed);
        Assert.Equal("Found · 2.1.337 (Claude Code). Answers go through its sign-in, not through an API key.", page.ClaudeCodeStatus);
        Assert.Equal(["/usr/bin/claude"], asked);

        page.IsClaudeCode = true;
        page.ClaudeCodeModel = "opus";
        var stored = _store.Load<AISettings>(AIWidget.WidgetId);
        Assert.Equal((AIProviderKind.ClaudeCode, "opus"), (stored.Provider, stored.ClaudeCodeModel));
        Assert.False(page.IsClaude);

        fails = true;
        await page.CheckClaudeCodeCommand.ExecuteAsync(null);
        Assert.True(page.ClaudeCodeFailed);
        Assert.Equal("Claude Code did not answer.", page.ClaudeCodeStatus);
    }

    [Fact]
    public void Options_switch_one_function_at_a_time_and_leave_the_rest_as_it_is()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        source.Update(new AISettings { ClaudeModel = "claude-sonnet-5-5" });
        var settings = new AIWidgetSettings(source);
        var changes = 0;
        settings.Changed += (_, _) => changes++;
        var options = settings.Options;

        Assert.Equal(
            ["Send what the widgets report with a question", "Write a briefing", "Offer \"Why did it fail?\"", "Read notes", "Write notes", "Folder for its notes"],
            options.Where(option => !option.IsAdvanced).Select(option => option.Title));

        var reports = Assert.IsType<WidgetToggleOption>(options[0]);
        Assert.True(reports.Get());
        reports.Set(false);
        Assert.False(source.SendsReports);

        var why = Assert.IsType<WidgetToggleOption>(options[2]);
        Assert.True(why.Get());
        why.Set(false);

        var stored = _store.Load<AISettings>(AIWidget.WidgetId);
        Assert.False(stored.SendsReports);
        Assert.False(stored.ExplainsFailures);
        Assert.True(stored.WritesNotes);

        // Nothing of the notes is read until the user says so.
        var reads = Assert.IsType<WidgetToggleOption>(options[3]);
        Assert.False(reads.Get());
        Assert.False(stored.ReadsNotes);
        Assert.Equal("claude-sonnet-5-5", stored.ClaudeModel);

        // Whoever shows the page hears of it, to read the options again.
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Options_say_where_notes_go_while_notes_are_written()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var options = new AIWidgetSettings(source).Options;
        var writes = Assert.IsType<WidgetToggleOption>(options[4]);
        var folder = Assert.IsType<WidgetTextOption>(options[5]);
        Assert.True(writes.Get());
        Assert.Equal("AI", folder.Get());
        Assert.True(folder.IsAvailable!());

        Assert.Null(folder.Set(" /Work/Answers/ "));
        Assert.Equal("Work/Answers", _store.Load<AISettings>(AIWidget.WidgetId).NotesFolder);

        writes.Set(false);
        Assert.False(_store.Load<AISettings>(AIWidget.WidgetId).WritesNotes);
        Assert.False(folder.IsAvailable!());
        Assert.Equal("Work/Answers", folder.Get());
    }

    [Fact]
    public void Briefing_follows_the_provider_until_it_was_chosen()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var briefing = Assert.IsType<WidgetChoiceOption>(new AIWidgetSettings(source).Options[1]);
        Assert.Equal(AIWidgetSettings.BriefOnRequest, briefing.Get());

        // With Ollama nothing leaves the computer, so there a briefing is written by itself.
        source.Update(new AISettings { Provider = AIProviderKind.Ollama });
        Assert.Equal(AIWidgetSettings.BriefAutomatically, briefing.Get());
        Assert.Null(_store.Load<AISettings>(AIWidget.WidgetId).BriefAutomatically);

        briefing.Set(AIWidgetSettings.BriefOnRequest);
        Assert.False(_store.Load<AISettings>(AIWidget.WidgetId).BriefAutomatically);
        Assert.Equal(AIProviderKind.Ollama, source.Current.Provider);
    }

    [Fact]
    public async Task Section_leaves_what_the_options_set_as_it_is()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        source.Update(new AISettings { WritesNotes = false, NotesFolder = "Work", SendsReports = false, BriefAutomatically = true });
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider());
        await page.Initialization;

        page.ClaudeModel = "claude-sonnet-5-5";

        var stored = _store.Load<AISettings>(AIWidget.WidgetId);
        Assert.Equal("claude-sonnet-5-5", stored.ClaudeModel);
        Assert.False(stored.WritesNotes);
        Assert.Equal("Work", stored.NotesFolder);
        Assert.False(stored.SendsReports);
        Assert.True(stored.BriefAutomatically);
    }

    [Fact]
    public async Task Page_stores_a_choice_at_once()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider { Models = ["llama3.2"] });
        await page.Initialization;

        page.IsOllama = true;
        page.OllamaModel = "llama3.2";
        page.ClaudeModel = "claude-sonnet-5-5";

        var stored = _store.Load<AISettings>(AIWidget.WidgetId);
        Assert.Equal(AIProviderKind.Ollama, stored.Provider);
        Assert.Equal("llama3.2", stored.OllamaModel);
        Assert.Equal("claude-sonnet-5-5", stored.ClaudeModel);
    }

    [Fact]
    public async Task Page_does_not_store_an_address_that_is_none()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider());
        await page.Initialization;

        page.OllamaEndpoint = "not an address";

        Assert.True(page.OllamaFailed);
        Assert.StartsWith("Not stored", page.OllamaStatus);
        Assert.Equal(AISettings.DefaultOllamaEndpoint, source.Current.OllamaEndpoint);

        page.OllamaEndpoint = " http://box:11434 ";
        await page.LoadOllamaModelsCommand.ExecuteAsync(null);

        Assert.False(page.OllamaFailed);
        Assert.Equal("http://box:11434", source.Current.OllamaEndpoint);
    }

    [Fact]
    public async Task Page_says_why_Ollama_could_not_be_asked()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var ollama = new FakeChatProvider { Failure = new ChatException("Ollama does not answer at localhost:11434. Is it running?") };

        var page = new AISettingsPageViewModel(source, _ => ollama);
        await page.Initialization;

        Assert.True(page.OllamaFailed);
        Assert.Equal("Ollama does not answer at localhost:11434. Is it running?", page.OllamaStatus);
        Assert.Empty(page.OllamaModels);
    }

    [Fact]
    public async Task Page_stores_a_typed_key_once_Claude_accepted_it()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var typed = new List<string?>();
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider(), key =>
        {
            typed.Add(key);
            return key is null ? null : new FakeChatProvider { Models = ["claude-opus-5-5", "claude-new-9"] };
        });
        await page.Initialization;
        var cleared = 0;
        page.KeyStored += (_, _) => cleared++;

        page.ApiKey = " sk-ant-typed ";
        await page.CheckApiKeyCommand.ExecuteAsync(null);

        Assert.Equal("sk-ant-typed", _secrets.Read(SecretKey));
        Assert.True(page.HasStoredApiKey);
        Assert.Equal(string.Empty, page.ApiKey);
        Assert.True(page.ShowStoredKeyPlaceholder);
        Assert.Equal(1, cleared);
        Assert.False(page.ClaudeFailed);
        Assert.Equal(["claude-opus-5-5", "claude-new-9"], page.ClaudeModels);
        Assert.Equal("claude-opus-5-5", page.ClaudeModel);
        Assert.Equal([null, "sk-ant-typed"], typed);
    }

    [Fact]
    public async Task Page_does_not_store_a_key_Claude_refuses()
    {
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var page = new AISettingsPageViewModel(
            source,
            _ => new FakeChatProvider(),
            key => key is null ? null : new FakeChatProvider { Failure = new ChatException("Claude does not accept the API key.") });
        await page.Initialization;

        page.ApiKey = "sk-ant-wrong";
        await page.CheckApiKeyCommand.ExecuteAsync(null);

        Assert.Null(_secrets.Read(SecretKey));
        Assert.False(page.HasStoredApiKey);
        Assert.True(page.ClaudeFailed);
        Assert.Equal("Not stored: Claude does not accept the API key.", page.ClaudeStatus);
        Assert.Equal("sk-ant-wrong", page.ApiKey);
    }

    [Fact]
    public async Task Page_removes_the_stored_key()
    {
        _secrets.Write(SecretKey, "sk-ant-test");
        var source = new AISettingsSource(_store, _secrets, () => _claudeCode);
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider(), _ => new FakeChatProvider { Models = ["claude-opus-5-5"] });
        await page.Initialization;
        Assert.True(page.HasStoredApiKey);

        page.RemoveApiKeyCommand.Execute(null);

        Assert.False(page.HasStoredApiKey);
        Assert.Null(_secrets.Read(SecretKey));
        Assert.NotNull(source.SetupHint);
    }
}
