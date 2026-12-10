using Avalonia.Controls;
using Avalonia.Threading;
using Meerkat.Abstractions;
using Meerkat.Abstractions.Notes;
using Meerkat.Plugins.AI.Findings;
using Meerkat.Plugins.AI.Notes;
using Meerkat.Plugins.AI.Settings;
using Meerkat.Plugins.AI.ViewModels;
using Meerkat.Plugins.AI.Views;

namespace Meerkat.Plugins.AI;

/// <summary>
/// A chat with a model of Anthropic or one that Ollama runs: as a page in the panel, and as a window
/// that a hotkey opens above whatever the user is working on.
/// </summary>
/// <remarks>
/// Meerkat finds the class because it is public and implements <see cref="IOverlayWidget"/>, and hands
/// the constructor the services of the shell it asks for. The widget reports no status: a chat watches
/// nothing, and the status bar is for what does.
/// </remarks>
public sealed class AIWidget : IOverlayWidget
{
    // The key of what Meerkat stores for the widget, so it must not change once the plugin is in use.
    public const string WidgetId = "meerkat-plugins-ai";

    private readonly IOverlayCommands _commands;
    private readonly AISettingsSource _settings;
    private readonly ChatViewModel _viewModel;
    private AIView? _view;
    private AIHeaderView? _headerView;
    private AskWindow? _askWindow;
    private readonly IMeerkatReports _reports;
    private readonly FindingWriter _findingWriter;
    private readonly IMeerkatNotes _notes;
    private readonly NoteQuestions _noteQuestions;
    private readonly List<IDisposable> _offers = [];
    private IDisposable? _failureOffer;
    private bool _isRunning;

    public AIWidget(IWidgetSettingsStore settingsStore, IWidgetSecretStore secretStore, IOverlayCommands commands, IMeerkatApp app)
    {
        _commands = commands;
        _settings = new AISettingsSource(settingsStore, secretStore);
        _reports = app.Reports;
        var reader = new ReportReader(() => _settings.Current);
        _viewModel = new ChatViewModel(_settings, _reports, notes: new NoteTaker(app.Notes, () => _settings.Current), readReport: reader.ReadAsync, library: new NoteLibrary(app.Notes, () => _settings.Current));
        _findingWriter = new FindingWriter(_settings, readReport: reader.ReadAsync);
        _notes = app.Notes;
        _noteQuestions = new NoteQuestions(_viewModel, _settings, ShowPage);
        Settings = new AIWidgetSettings(_settings);

        // The settings say whether "Why did it fail?" is offered, so the offer follows them while the widget runs.
        _settings.Changed += (_, _) => OfferFailureAction();
    }

    public string Id => WidgetId;

    public string Title => "AI";

    // A glyph of the icon font of Meerkat, which has no speech bubble: a pulse, for what is going on.
    public string Icon => "";

    public Control View => Page;

    private AIView Page => _view ??= new AIView(_viewModel, _commands.OpenSettings);

    public Control HeaderView => _headerView ??= new AIHeaderView { DataContext = _viewModel };

    public IWidgetSettings Settings { get; }

    public IReadOnlyList<WidgetHotkey> Hotkeys =>
    [
        new("ask", "Ask AI", "Ctrl+Alt+I", ShowAskWindow),
    ];

    public IReadOnlyList<WidgetAction> Actions =>
    [
        new()
        {
            Id = "ask",
            Title = "Ask AI",
            Run = (_, _) =>
            {
                ShowAskWindow();
                return Task.FromResult(WidgetActionResult.Done);
            },
        },
        .. _viewModel.HasAttention && _viewModel.WriteBriefingCommand.CanExecute(null)
            ? new WidgetAction[]
            {
                new()
                {
                    Id = "brief",
                    Title = "Write briefing",
                    Hint = _viewModel.AttentionTitle,
                    Run = (_, _) =>
                    {
                        // The briefing is read on the page, so the action ends there.
                        if (!_viewModel.Brief())
                        {
                            return Task.FromResult(WidgetActionResult.Failure("No briefing could be written", "An answer is still being written, or nothing is shared any more."));
                        }

                        _commands.ShowWidget(WidgetId);
                        return Task.FromResult(WidgetActionResult.Done);
                    },
                },
            }
            : [],
        .. _viewModel.HasMessages
            ? new WidgetAction[]
            {
                new()
                {
                    Id = "new-chat",
                    Title = "Start new chat",
                    Run = (_, _) =>
                    {
                        _viewModel.NewChatCommand.Execute(null);
                        _commands.ShowWidget(WidgetId);
                        return Task.FromResult(WidgetActionResult.Done);
                    },
                },
            }
            : [],
    ];

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // What the other widgets offer is looked at now; from here on the shell tells when it changes.
        _viewModel.RefreshReports();

        // From now on the widgets that report show a button that asks the model about what went wrong,
        // unless the settings say that it is not offered.
        _isRunning = true;
        OfferFailureAction();

        // And the menu of a note offers to summarize it and to ask about it.
        _offers.Add(_notes.NoteMenu.Add(_noteQuestions.CreateSummarize()));
        _offers.Add(_notes.NoteMenu.Add(_noteQuestions.CreateAsk()));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _isRunning = false;
        OfferFailureAction();
        foreach (var offer in _offers)
        {
            offer.Dispose();
        }

        _offers.Clear();
        _askWindow?.Close();
        _viewModel.StopCommand.Execute(null);
        return Task.CompletedTask;
    }

    private void OfferFailureAction()
    {
        var offered = _isRunning && _settings.Current.ExplainsFailures;
        if (offered && _failureOffer is null)
        {
            _failureOffer = _reports.Actions.Add(_findingWriter.CreateAction());
        }
        else if (!offered && _failureOffer is not null)
        {
            _failureOffer.Dispose();
            _failureOffer = null;
        }
    }

    private void ShowAskWindow()
    {
        if (_askWindow is not null)
        {
            _askWindow.ShowAgain();
            return;
        }

        _askWindow = new AskWindow(_viewModel, () => _commands.ShowWidget(WidgetId));
        _askWindow.Closed += (_, _) => _askWindow = null;
        _askWindow.Show();
    }

    private void ShowPage()
    {
        _commands.ShowWidget(WidgetId);

        // Once the panel shows the page: only then the input can take the cursor.
        var page = Page;
        Dispatcher.UIThread.Post(page.FocusInput, DispatcherPriority.Background);
    }
}
