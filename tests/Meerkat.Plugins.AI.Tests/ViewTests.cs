using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Notes;
using Meerkat.Plugins.AI.Settings;
using Meerkat.Plugins.AI.ViewModels;
using Meerkat.Plugins.AI.Views;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>
/// Shows the views with the theme of Meerkat, in a window no display shows. A resource that does not
/// exist or a binding that does not resolve would otherwise only show when Meerkat suspends the widget.
/// </summary>
public class ViewTests
{
    [Fact]
    public Task Page_shows_the_conversation() => Headless.Run(async () =>
    {
        var viewModel = new ChatViewModel(new FakeProviderSource(new FakeChatProvider()));
        viewModel.Ask("What is up?");
        await viewModel.Answer;

        var window = Headless.Show(new AIView(viewModel, () => { }));

        Assert.Contains("What is up?", Texts(window));
        Assert.Contains("Hello there", Texts(window));
        window.Close();
    });

    [Fact]
    public Task Page_sends_what_was_typed_with_Enter_and_keeps_Shift_Enter_for_a_new_line() => Headless.Run(async () =>
    {
        var provider = new FakeChatProvider();
        var viewModel = new ChatViewModel(new FakeProviderSource(provider));
        var view = new AIView(viewModel, () => { });
        var window = Headless.Show(view);

        view.FocusInput();
        window.Type("first");
        window.Press(Key.Enter, RawInputModifiers.Shift);
        Assert.Empty(provider.Asked);

        window.Type("second");
        window.Press(Key.Enter);
        await viewModel.Answer;
        Headless.Settle();

        Assert.Equal($"first{Environment.NewLine}second", Assert.Single(Assert.Single(provider.Asked)).Text.ReplaceLineEndings());
        Assert.Equal(string.Empty, viewModel.Input);
        window.Close();
    });

    [Fact]
    public Task Page_offers_the_settings_until_a_model_can_be_asked() => Headless.Run(() =>
    {
        var source = new FakeProviderSource(new FakeChatProvider());
        source.SetHint("Enter an API key.");
        var opened = 0;
        var window = Headless.Show(new AIView(new ChatViewModel(source), () => opened++));

        var button = window.ButtonWith("Open settings");
        window.Click(button);
        Assert.Equal(1, opened);

        source.SetHint(null);
        Headless.Settle();
        Assert.False(button.IsEffectivelyVisible);
        window.Close();
    });

    [Fact]
    public Task Page_says_what_the_next_question_takes_along_and_lets_it_go() => Headless.Run(() =>
    {
        var reports = new FakeWidgetReports();
        reports.Sources.Add(new WidgetReportSource("git", "Git", "Pipelines", true, []));
        var viewModel = new ChatViewModel(new FakeProviderSource(new FakeChatProvider()), reports);
        viewModel.RefreshReports();
        var window = Headless.Show(new AIView(viewModel, () => { }));

        // What the widgets report goes along by itself, so there is nothing to switch on; no note is attached yet.
        Assert.DoesNotContain(window.All<ToggleButton>(), toggle => toggle.Content as string == "With reports");
        Assert.DoesNotContain(Texts(window), text => text.StartsWith("Note ", StringComparison.Ordinal));

        Assert.True(viewModel.Attach(new ChatAttachment("Release plan", "Ship on Friday.")));
        Headless.Settle();
        Assert.Contains("Note \"Release plan\" · 15 characters · goes to Fake · model with the next question", Texts(window));
        Assert.Contains("Ask about the note …", Texts(window));

        window.Click(Headless.WithTip(window, "Do not send the note"));
        Assert.Null(viewModel.Attachment);
        Assert.DoesNotContain(Texts(window), text => text.StartsWith("Note ", StringComparison.Ordinal));
        window.Close();
    });

    [Fact]
    public Task Page_shows_on_request_what_went_along_with_a_question() => Headless.Run(async () =>
    {
        var viewModel = new ChatViewModel(new FakeProviderSource(new FakeChatProvider()));
        viewModel.Attach(new ChatAttachment("Release plan", "Ship on Friday."));
        viewModel.Ask("When?");
        await viewModel.Answer;
        var window = Headless.Show(new AIView(viewModel, () => { }));

        Assert.DoesNotContain(Texts(window), text => text.Contains("Ship on Friday.", StringComparison.Ordinal));
        window.Click(window.All<ToggleButton>().Single(toggle => toggle.IsEffectivelyVisible && toggle.Content is string content && content.StartsWith("What was sent", StringComparison.Ordinal)));

        Assert.Contains(Texts(window), text => text.Contains("Ship on Friday.", StringComparison.Ordinal));
        window.Close();
    });

    [Fact]
    public Task Header_and_settings_load() => Headless.Run(async () =>
    {
        var viewModel = new ChatViewModel(new FakeProviderSource(new FakeChatProvider()));
        var header = Headless.Show(new AIHeaderView { DataContext = viewModel });
        Assert.Contains("Fake · model", Texts(header));
        header.Close();

        var source = new AISettingsSource(new FakeSettingsStore(), new FakeSecretStore(), () => null);
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider { Models = ["llama3.2"] }, _ => null);
        await page.Initialization;
        var settings = Headless.Show(new AISettingsView { DataContext = page }, width: 640);
        Assert.Contains("Connected · 1 model", Texts(settings));

        Assert.Contains(Texts(settings), text => text.StartsWith("Not found.", StringComparison.Ordinal));
        Assert.Equal(["Claude", "Claude Code", "Ollama"], settings.All<RadioButton>().Where(chip => chip.GroupName == "AIProvider").Select(chip => chip.Content as string));

        // One of them, as the chips say.
        var ollama = settings.All<RadioButton>().Single(chip => chip.Content as string == "Ollama");
        settings.Click(ollama);
        Assert.Equal(AIProviderKind.Ollama, source.Current.Provider);
        settings.Close();
    });

    [Fact]
    public Task Settings_store_a_key_once_Claude_accepted_it_and_empty_the_field() => Headless.Run(async () =>
    {
        var secrets = new FakeSecretStore();
        var source = new AISettingsSource(new FakeSettingsStore(), secrets, () => null);
        var page = new AISettingsPageViewModel(source, _ => new FakeChatProvider(), key => key is null ? null : new FakeChatProvider { Models = ["claude-opus-5-5"] });
        await page.Initialization;
        var window = Headless.Show(new AISettingsView { DataContext = page }, width: 640);

        var keyBox = window.All<TextBox>().Single(box => box.Name == "KeyBox");
        keyBox.Focus();
        window.Type("sk-test");
        Assert.Equal("sk-test", page.ApiKey);

        window.Press(Key.Enter);
        Headless.Settle();

        Assert.True(source.HasStoredApiKey);
        Assert.True(string.IsNullOrEmpty(keyBox.Text));
        Assert.Contains("Connected. The key is stored in the keyring of your system.", Texts(window));
        window.Close();
    });

    [Fact]
    public Task Window_of_the_hotkey_asks_and_shows_the_answer() => Headless.Run(async () =>
    {
        var provider = new FakeChatProvider();
        var viewModel = new ChatViewModel(new FakeProviderSource(provider));
        var window = new AskWindow(viewModel, () => { });
        window.Show();
        Headless.Settle();
        Assert.Contains("Fake · model", Texts(window));
        Assert.Contains("Ask something …", Texts(window));

        window.Type("What is up?");
        window.Press(Key.Enter);
        await viewModel.Answer;
        Headless.Settle();

        Assert.Equal("What is up?", Assert.Single(Assert.Single(provider.Asked)).Text);
        Assert.Contains("Hello there", Texts(window));

        window.Press(Key.Escape);
        Assert.False(window.IsVisible);
    });

    [Fact]
    public Task Window_of_the_hotkey_says_where_a_note_went_and_does_not_show_its_block() => Headless.Run(async () =>
    {
        var provider = new FakeChatProvider { Pieces = ["Not yet: one pipeline is red.\n\n<note title=\"Release status\">\n", "Not releasable.\n</note>"] };
        var notes = new FakeNotes { CanWrite = true };
        var viewModel = new ChatViewModel(new FakeProviderSource(provider), notes: new NoteTaker(notes, () => new AISettings()));
        var window = new AskWindow(viewModel, () => { });
        window.Show();
        Headless.Settle();

        window.Type("Can we release? Write it down.");
        window.Press(Key.Enter);
        await viewModel.Answer;
        Headless.Settle();

        var texts = Texts(window);
        Assert.Contains("Not yet: one pipeline is red.", texts);
        Assert.Contains("Noted in AI/Release status.md", texts);
        Assert.DoesNotContain(texts, text => text.Contains("<note", StringComparison.Ordinal));
        window.Close();
    });

    [Fact]
    public Task Window_of_the_hotkey_hands_over_to_the_panel_with_Ctrl_Enter() => Headless.Run(async () =>
    {
        var viewModel = new ChatViewModel(new FakeProviderSource(new FakeChatProvider()));
        var opened = 0;
        var window = new AskWindow(viewModel, () => opened++);
        window.Show();
        Headless.Settle();

        window.Type("What is up?");
        window.Press(Key.Enter, RawInputModifiers.Control);
        await viewModel.Answer;

        Assert.Equal(1, opened);
        Assert.False(window.IsVisible);
        Assert.Equal("Hello there", viewModel.LastAnswer?.Text);
    });

    [Fact]
    public Task Widget_is_built_from_the_services_of_the_shell() => Headless.Run(async () =>
    {
        var shell = new FakeWidgetReports();
        var widget = new AIWidget(new FakeSettingsStore(), new FakeSecretStore(), new NoCommands(), shell.App);

        Assert.Equal("meerkat-plugins-ai", widget.Id);
        Assert.Same(widget.View, widget.View);
        Assert.NotNull(widget.HeaderView);
        Assert.NotNull(widget.Settings.CreateSection());
        Assert.Equal(10, widget.Settings.Options.Count);
        Assert.Null(((IOverlayWidget)widget).Status);
        Assert.Equal("Ctrl+Alt+I", Assert.Single(widget.Hotkeys).DefaultGesture);

        // A new chat is only offered once there is one to leave behind.
        Assert.Equal(["ask"], widget.Actions.Select(action => action.Id));

        // What it adds to Meerkat is there while it runs, and gone with it.
        await widget.StartAsync(CancellationToken.None);
        Assert.Equal(["why"], shell.Offered.Select(offer => offer.Id));
        Assert.Equal(["summarize", "ask"], shell.Notes.Offered.Select(offer => offer.Id));

        // "Why did it fail?" is offered for as long as the settings say so.
        var why = widget.Settings.Options.OfType<WidgetToggleOption>().Single(option => option.Title.Contains("Why did it fail?", StringComparison.Ordinal));
        why.Set(false);
        Assert.Empty(shell.Offered);
        why.Set(true);
        Assert.Equal(["why"], shell.Offered.Select(offer => offer.Id));

        await widget.StopAsync(CancellationToken.None);
        Assert.Empty(shell.Offered);
        Assert.Empty(shell.Notes.Offered);
    });

    /// <summary>What can be read in the window right now.</summary>
    private static IReadOnlyList<string> Texts(Window window) =>
        [.. window.Visible<TextBlock>().Select(text => text.Text ?? string.Empty)];

    private sealed class NoCommands : IOverlayCommands
    {
        public void OpenSettings()
        {
        }

        public void OpenUrl(Uri url)
        {
        }
    }
}
