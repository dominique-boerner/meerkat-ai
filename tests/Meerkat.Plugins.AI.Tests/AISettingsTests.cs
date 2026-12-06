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

    public AISettingsTests() => Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);

    [Fact]
    public void Claude_without_a_key_is_not_set_up()
    {
        var source = new AISettingsSource(_store, _secrets);

        Assert.NotNull(source.SetupHint);
        Assert.Null(source.Create());
        Assert.Equal("Claude · claude-opus-5-5", source.Title);
    }

    [Fact]
    public void Claude_with_a_stored_key_answers()
    {
        _secrets.Write(SecretKey, "sk-ant-test");
        var source = new AISettingsSource(_store, _secrets);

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
            var source = new AISettingsSource(_store, _secrets);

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
        var source = new AISettingsSource(_store, _secrets);
        source.Update(new AISettings { Provider = AIProviderKind.Ollama, OllamaEndpoint = endpoint, OllamaModel = model });

        Assert.Equal(hint, source.SetupHint);
        Assert.Null(source.Create());
    }

    [Fact]
    public void Ollama_with_a_model_answers_and_needs_no_key()
    {
        var source = new AISettingsSource(_store, _secrets);
        source.Update(new AISettings { Provider = AIProviderKind.Ollama, OllamaModel = "llama3.2" });

        Assert.Null(source.SetupHint);
        Assert.IsType<OllamaChatProvider>(source.Create());
        Assert.Equal("Ollama · llama3.2", source.Title);
    }

    [Fact]
    public void Every_change_is_stored_and_announced()
    {
        var source = new AISettingsSource(_store, _secrets);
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
        var source = new AISettingsSource(_store, _secrets);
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
        var source = new AISettingsSource(_store, _secrets);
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
    public async Task Page_stores_a_choice_at_once()
    {
        var source = new AISettingsSource(_store, _secrets);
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
        var source = new AISettingsSource(_store, _secrets);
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
        var source = new AISettingsSource(_store, _secrets);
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
        var source = new AISettingsSource(_store, _secrets);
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
        var source = new AISettingsSource(_store, _secrets);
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
        var source = new AISettingsSource(_store, _secrets);
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider(), _ => new FakeChatProvider { Models = ["claude-opus-5-5"] });
        await page.Initialization;
        Assert.True(page.HasStoredApiKey);

        page.RemoveApiKeyCommand.Execute(null);

        Assert.False(page.HasStoredApiKey);
        Assert.Null(_secrets.Read(SecretKey));
        Assert.NotNull(source.SetupHint);
    }
}
