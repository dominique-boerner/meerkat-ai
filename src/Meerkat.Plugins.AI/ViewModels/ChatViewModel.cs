using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Notes;

namespace Meerkat.Plugins.AI.ViewModels;

/// <summary>One entry of the conversation as the page shows it.</summary>
public sealed partial class MessageViewModel(ChatRole role, string text) : ObservableObject
{
    [ObservableProperty]
    private string _text = text;

    /// <summary>Why the answer ended early, or null if it did not.</summary>
    [ObservableProperty]
    private string? _error;

    /// <summary>True from the question until the first word of the answer.</summary>
    [ObservableProperty]
    private bool _isWaiting;

    /// <summary>A line above a briefing: when it was written and from what. Null for an ordinary answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBriefing))]
    private string? _caption;

    /// <summary>What the widgets reported and the model was sent for a briefing, word for word; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SentSummary))]
    private string? _sentText;

    /// <summary>Which notes were read for this answer, and where the model wrote one or why it could not, a line each; null if it did neither.</summary>
    [ObservableProperty]
    private string? _noted;

    public ChatRole Role { get; } = role;

    public bool IsUser => Role == ChatRole.User;

    public bool IsBriefing => Caption is not null;

    public string SentSummary => SentText is null ? string.Empty : $"What was sent · {SentText.Length} characters";

    /// <summary>True for the request behind a briefing, which is part of the conversation but not shown as a question.</summary>
    public bool IsHidden { get; init; }

    /// <summary>What the model is told for this entry, where that is more than what the page shows.</summary>
    public string? ModelText { get; set; }

    /// <summary>False for a question that got no answer and for that missing answer: the model is not told about either.</summary>
    public bool IsPartOfConversation { get; set; } = true;
}

/// <summary>A widget whose reports can be read, or could be if the user allowed it.</summary>
public sealed record SourceViewModel(string Title, bool IsShared, WidgetSeverity Severity)
{
    public string Text => IsShared ? Title : $"{Title} · not shared";
}

/// <summary>Something that goes along with the next question, such as a note the user asked about.</summary>
/// <param name="Title">What it is, for the line above the input: the title of the note.</param>
/// <param name="Text">What the model is sent, word for word.</param>
public sealed record ChatAttachment(string Title, string Text);

/// <summary>
/// The briefing and the conversation that follows it. The page in the panel and the window of the
/// hotkey show the same one, so that what was asked in passing can be followed up in the panel.
/// </summary>
public sealed partial class ChatViewModel : ObservableObject
{
    /// <summary>More than this would be more than anybody reads, and more than a small model takes in.</summary>
    private const int MaxReportsRead = 8;

    private readonly IChatProviderSource _providers;
    private readonly IMeerkatReports? _reports;
    private readonly TimeProvider _time;
    private readonly NoteTaker? _notes;
    private readonly NoteLibrary? _library;
    private readonly Func<WidgetReport, CancellationToken, Task<string>> _readReport;
    private CancellationTokenSource? _answering;
    private string _briefedFor = string.Empty;

    // What the widgets reported when the conversation was last told about it; null while it was not.
    private string? _reportsTold;

    // The list of the notes as the conversation was last told it; null while it was not.
    private string? _notesTold;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _input = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(WriteBriefingCommand))]
    [NotifyPropertyChangedFor(nameof(ShowsOffer))]
    private bool _isAnswering;

    /// <summary>The answer that is being written or was written last, for the window of the hotkey.</summary>
    [ObservableProperty]
    private MessageViewModel? _lastAnswer;

    /// <summary>What goes along with the next question; null if nothing does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAttachment))]
    [NotifyPropertyChangedFor(nameof(AttachmentText))]
    [NotifyPropertyChangedFor(nameof(InputHint))]
    [NotifyCanExecuteChangedFor(nameof(RemoveAttachmentCommand))]
    private ChatAttachment? _attachment;

    /// <param name="reports">What other widgets share; null where Meerkat offers none, which leaves a plain chat.</param>
    /// <param name="notes">Writes what the model asks to be noted; null where it is not to write notes at all.</param>
    /// <param name="library">Reads the notes the model asks for; null where it is not to read notes at all.</param>
    /// <param name="readReport">Reads a report for the model; left out, the report is read as a whole.</param>
    public ChatViewModel(IChatProviderSource providers, IMeerkatReports? reports = null, TimeProvider? time = null, NoteTaker? notes = null, Func<WidgetReport, CancellationToken, Task<string>>? readReport = null, NoteLibrary? library = null)
    {
        _library = library;
        _readReport = readReport ?? ((report, cancellationToken) => report.Read(cancellationToken));
        _notes = notes;
        _providers = providers;
        _reports = reports;
        _time = time ?? TimeProvider.System;
        providers.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(ProviderTitle));
            OnPropertyChanged(nameof(SetupHint));
            OnPropertyChanged(nameof(IsSetUp));
            OnPropertyChanged(nameof(OfferFinePrint));
            OnPropertyChanged(nameof(AttachmentText));
            WriteBriefingCommand.NotifyCanExecuteChanged();
        };
        if (reports is not null)
        {
            reports.Changed += (_, _) => RefreshReports();
        }
    }

    public ObservableCollection<MessageViewModel> Messages { get; } = [];

    /// <summary>The widgets that have something to share, allowed or not.</summary>
    public ObservableCollection<SourceViewModel> Sources { get; } = [];

    /// <summary>What is wrong right now, a line each: "Git: Failed pipeline · shop · main · #11".</summary>
    public ObservableCollection<string> Attention { get; } = [];

    public string ProviderTitle => _providers.Title;

    public string? SetupHint => _providers.SetupHint;

    public bool IsSetUp => SetupHint is null;

    public bool HasMessages => Messages.Count > 0;

    public bool HasAttention => Attention.Count > 0;

    public string AttentionTitle => Attention.Count == 1 ? "1 thing needs attention" : $"{Attention.Count} things need attention";

    public bool HasAttachment => Attachment is not null;

    public string AttachmentText => Attachment is { } attachment
        ? $"Note \"{attachment.Title}\" · {attachment.Text.Length} characters · goes to {ProviderTitle} with the next question"
        : string.Empty;

    public string InputHint => HasAttachment ? "Ask about the note …" : "Ask something …  (Shift+Enter for a new line)";

    /// <summary>True while something is wrong and nothing was said about it yet: the page offers a briefing then.</summary>
    public bool ShowsOffer => HasAttention && !HasMessages && !IsAnswering;

    /// <summary>True while the page has nothing to show but that all is quiet.</summary>
    public bool ShowsQuiet => !HasAttention && !HasMessages;

    public string QuietTitle => Sources.Any(source => source.IsShared) ? "Nothing to report" : "Nothing to read yet";

    public string QuietText
    {
        get
        {
            if (_reports is null)
            {
                return "Ask a question below, or from anywhere with the hotkey of the widget.";
            }

            if (Sources.Count == 0)
            {
                return "No widget offers anything to read. Ask a question below.";
            }

            var shared = Sources.Count(source => source.IsShared);
            return shared == 0
                ? "No widget shares what it reports. Switch on \"Share with other widgets\" in the settings of a widget, such as Git, to get a briefing when something breaks."
                : $"{(shared == 1 ? "1 widget is" : $"{shared} widgets are")} quiet. No model was asked, and nothing was sent anywhere.";
        }
    }

    /// <summary>Says before a briefing what will be read and where it goes.</summary>
    public string OfferFinePrint
    {
        get
        {
            var read = string.Join(", ", Sources.Where(source => source.IsShared).Select(source => source.Title));
            var unshared = Sources.Where(source => !source.IsShared).Select(source => source.Title).ToList();
            var text = $"Reads {read} and sends it to {ProviderTitle}.";
            return unshared.Count == 0 ? text : $"{text} Not shared: {string.Join(", ", unshared)}.";
        }
    }

    /// <summary>Completes when the answer to the question asked last is complete, failed or was stopped.</summary>
    public Task Answer { get; private set; } = Task.CompletedTask;

    /// <summary>Looks at what the widgets offer. Called when the widget starts, and whenever that changes.</summary>
    public void RefreshReports()
    {
        if (_reports is null)
        {
            return;
        }

        var sources = _reports.All();
        Sources.Clear();
        Attention.Clear();
        foreach (var source in sources)
        {
            var worst = source.Reports.Count == 0 ? WidgetSeverity.Ok : source.Reports.Max(report => report.Severity);
            Sources.Add(new SourceViewModel(source.WidgetTitle, source.IsShared, worst));
            foreach (var report in source.Reports.Where(report => report.Severity != WidgetSeverity.Ok))
            {
                Attention.Add($"{source.WidgetTitle}: {report.Title}");
            }
        }

        NotifyStateChanged();

        // By itself only for what was not briefed yet: the same failures are not explained twice.
        var wrong = string.Join('\n', sources.SelectMany(source => source.Reports
            .Where(report => report.Severity != WidgetSeverity.Ok)
            .Select(report => $"{source.WidgetId}/{report.Id}")));
        if (wrong.Length == 0)
        {
            _briefedFor = string.Empty;
        }
        else if (_providers.BriefsAutomatically && wrong != _briefedFor && IsSetUp && !IsAnswering)
        {
            Brief();
        }
    }

    /// <summary>Asks the question and returns at once; the answer arrives in <see cref="Messages"/>.</summary>
    /// <returns>False if nothing was asked: there is no text, or an answer is still being written.</returns>
    public bool Ask(string question)
    {
        question = question.Trim();
        if (question.Length == 0 || IsAnswering)
        {
            return false;
        }

        // What goes along is taken now and only once: it stays in the conversation from here on.
        var attachment = Attachment;

        // What the widgets report goes along without being asked for: a question about the state of
        // things is of no use without it. Again in the same conversation only once it changed. Not
        // where the user set the plugin to ask without them.
        var sources = _providers.SendsReports ? _reports?.All() : null;
        var told = _reportsTold;
        var state = sources is null ? null : StateOf(sources);
        if (state is null || state == told)
        {
            sources = null;
        }

        // The list of the notes goes along the same way: once, and again once it changed. Only their
        // names; a note itself is read when the model asks for it.
        var toldNotes = _notesTold;
        var listing = _library is { IsOffered: true } library ? library.List() : null;
        if (listing == toldNotes)
        {
            listing = null;
        }

        Attachment = null;

        var asked = new MessageViewModel(ChatRole.User, question);
        var answer = new MessageViewModel(ChatRole.Assistant, string.Empty) { IsWaiting = true };
        Begin(asked, answer);
        Func<CancellationToken, Task>? read = attachment is null && sources is null && listing is null
            ? null
            : async cancellationToken =>
            {
                var sent = new StringBuilder();
                if (sources is not null)
                {
                    sent.Append(ChatPrompt.ReportsIntro).Append(await ReadAsync(sources, cancellationToken)).Append("\n\n");
                    _reportsTold = state;
                }

                if (attachment is not null)
                {
                    sent.Append(ChatPrompt.NoteIntro(attachment.Title)).Append(attachment.Text).Append("\n\n");
                }

                if (listing is not null)
                {
                    sent.Append(ChatPrompt.NotesListIntro).Append(listing).Append("\n\n");
                    _notesTold = listing;
                }

                asked.SentText = sent.ToString().TrimEnd();
                asked.ModelText = $"{asked.SentText}\n\n{ChatPrompt.QuestionIntro}{question}";
            };
        Answer = AnswerAsync(asked, answer, read, _answering!.Token, unanswered: () =>
        {
            // The question got no answer, so what went along is offered again instead of being lost.
            // Not after a new chat was begun meanwhile: it starts with nothing.
            if (!Messages.Contains(asked))
            {
                return;
            }

            Attachment ??= attachment;
            if (sources is not null)
            {
                _reportsTold = told;
            }

            if (listing is not null)
            {
                _notesTold = toldNotes;
            }
        });
        return true;
    }

    /// <summary>
    /// Begins a new conversation about something, which the next question takes along.
    /// </summary>
    /// <returns>False if an answer is still being written: its conversation is not thrown away for this.</returns>
    public bool Attach(ChatAttachment attachment)
    {
        if (IsAnswering)
        {
            return false;
        }

        Messages.Clear();
        _reportsTold = null;
        _notesTold = null;
        LastAnswer = null;
        Attachment = attachment;
        NotifyStateChanged();
        return true;
    }

    /// <summary>
    /// Reads what the widgets share and has the model say what is going on. It starts a new conversation,
    /// in which the briefing can be followed up.
    /// </summary>
    /// <returns>False if no briefing was begun: nothing is shared, or an answer is still being written.</returns>
    public bool Brief()
    {
        if (_reports is null || IsAnswering)
        {
            return false;
        }

        var sources = _reports.All();
        if (!sources.Any(source => source.IsShared && source.Reports.Count > 0))
        {
            return false;
        }

        _briefedFor = string.Join('\n', sources.SelectMany(source => source.Reports
            .Where(report => report.Severity != WidgetSeverity.Ok)
            .Select(report => $"{source.WidgetId}/{report.Id}")));

        var names = string.Join(", ", sources.Where(source => source.IsShared && source.Reports.Count > 0).Select(source => source.WidgetTitle));
        var asked = new MessageViewModel(ChatRole.User, "What is going on?") { IsHidden = true };
        var answer = new MessageViewModel(ChatRole.Assistant, string.Empty) { IsWaiting = true, Caption = $"Briefing · reading {names} …" };
        Messages.Clear();
        _notesTold = null;
        Begin(asked, answer);
        Answer = AnswerAsync(asked, answer, read: async cancellationToken =>
        {
            var sent = await ReadAsync(sources, cancellationToken);
            asked.ModelText = ChatPrompt.BriefingRequest + sent;
            _reportsTold = StateOf(sources);
            answer.SentText = sent;
            answer.Caption = $"Briefing · {_time.GetLocalNow().ToString("HH:mm", CultureInfo.InvariantCulture)} · from {names}";
        }, _answering!.Token);
        return true;
    }

    /// <summary>
    /// What the widgets that share report right now, as far as it can be told without reading a
    /// report: which reports, how bad, and since when. Null if there is nothing to send.
    /// </summary>
    private static string? StateOf(IReadOnlyList<WidgetReportSource> sources)
    {
        var reports = sources
            .Where(source => source.IsShared)
            .SelectMany(source => source.Reports.Select(report => $"{source.WidgetId}/{report.Id}/{report.Severity}/{report.Since:O}"))
            .ToList();
        return reports.Count == 0 ? null : string.Join('\n', reports);
    }

    private async Task<string> ReadAsync(IReadOnlyList<WidgetReportSource> sources, CancellationToken cancellationToken)
    {
        // What is wrong first, and of that what is worst: if not everything fits, the rest matters least.
        var chosen = sources
            .Where(source => source.IsShared)
            .SelectMany(source => source.Reports.Select(report => (Source: source, Report: report)))
            .OrderByDescending(entry => entry.Report.Severity)
            .Take(MaxReportsRead)
            .ToList();

        var text = new StringBuilder();
        foreach (var (source, report) in chosen)
        {
            text.Append(CultureInfo.InvariantCulture, $"[{source.WidgetTitle}] {report.Title}");
            if (report.Severity != WidgetSeverity.Ok)
            {
                text.Append(CultureInfo.InvariantCulture, $" · {report.Severity.ToString().ToLowerInvariant()}");
            }

            if (report.Since is { } since)
            {
                text.Append(CultureInfo.InvariantCulture, $" · since {since.ToLocalTime():yyyy-MM-dd HH:mm}");
            }

            text.AppendLine();
            string body;
            try
            {
                body = await _readReport(report, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One report that cannot be read must not cost the briefing about the others.
                body = $"(This report could not be read: {exception.Message})";
            }

            foreach (var line in body.ReplaceLineEndings("\n").Split('\n'))
            {
                text.Append("  ").AppendLine(line);
            }

            text.AppendLine();
        }

        var total = sources.Where(source => source.IsShared).Sum(source => source.Reports.Count);
        if (total > chosen.Count)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{total - chosen.Count} further reports were left out.").AppendLine();
        }

        // Said so that silence about a widget is not taken for good news.
        var unshared = sources.Where(source => !source.IsShared).Select(source => source.WidgetTitle).ToList();
        if (unshared.Count > 0)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Not shared, so nothing is known about: {string.Join(", ", unshared)}.");
        }

        return text.ToString().TrimEnd().ReplaceLineEndings("\n");
    }

    private void Begin(MessageViewModel asked, MessageViewModel answer)
    {
        Messages.Add(asked);
        Messages.Add(answer);
        LastAnswer = answer;
        _answering = new CancellationTokenSource();
        IsAnswering = true;
        NotifyStateChanged();
    }

    private void NotifyStateChanged()
    {
        OnPropertyChanged(nameof(HasMessages));
        OnPropertyChanged(nameof(HasAttention));
        OnPropertyChanged(nameof(AttentionTitle));
        OnPropertyChanged(nameof(ShowsOffer));
        OnPropertyChanged(nameof(ShowsQuiet));
        OnPropertyChanged(nameof(QuietTitle));
        OnPropertyChanged(nameof(QuietText));
        OnPropertyChanged(nameof(OfferFinePrint));
        NewChatCommand.NotifyCanExecuteChanged();
        WriteBriefingCommand.NotifyCanExecuteChanged();
    }

    private bool CanSend() => !IsAnswering && !string.IsNullOrWhiteSpace(Input);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private void Send()
    {
        if (Ask(Input))
        {
            Input = string.Empty;
        }
    }

    private bool CanBrief() => !IsAnswering && Sources.Any(source => source.IsShared);

    [RelayCommand(CanExecute = nameof(CanBrief))]
    private void WriteBriefing() => Brief();

    [RelayCommand(CanExecute = nameof(IsAnswering))]
    private void Stop() => _answering?.Cancel();

    [RelayCommand(CanExecute = nameof(HasAttachment))]
    private void RemoveAttachment() => Attachment = null;

    [RelayCommand(CanExecute = nameof(HasMessages))]
    private void NewChat()
    {
        _answering?.Cancel();
        Messages.Clear();
        _reportsTold = null;
        _notesTold = null;
        LastAnswer = null;
        NotifyStateChanged();
    }

    /// <param name="read">Fetches what the question is about before the model is asked; null for a plain question.</param>
    /// <param name="unanswered">Called if the question got no answer at all, to put back what it took along.</param>
    private async Task AnswerAsync(MessageViewModel asked, MessageViewModel answer, Func<CancellationToken, Task>? read, CancellationToken cancellationToken, Action? unanswered = null)
    {
        try
        {
            var provider = _providers.Create() ?? throw new ChatException(_providers.SetupHint ?? "No model is set up.");
            if (read is not null)
            {
                await read(cancellationToken);
            }

            // Asked now and for this answer: the Notes widget may have been stopped since the last one.
            var notes = _notes is { IsOffered: true } ? _notes : null;

            // A briefing is about what the widgets report, so the notes are not read for it.
            var library = !asked.IsHidden && _library is { IsOffered: true } ? _library : null;
            var writing = notes is null ? null : ChatPrompt.Notes(DateOnly.FromDateTime(_time.GetLocalNow().DateTime));

            var written = await WriteAsync(library is null ? writing : writing is null ? ChatPrompt.ReadingNotes : $"{ChatPrompt.ReadingNotes}\n\n{writing}");
            string? consulted = null;
            if (library is not null && ReadBlocks.Parse(written) is { Count: > 0 } wanted)
            {
                // The model asked for notes instead of answering: it gets them in front of the question,
                // and is asked once more. That time it is not offered to read, so it answers.
                answer.Text = string.Empty;
                answer.IsWaiting = true;
                var fromNotes = await library.ReadAsync(wanted, cancellationToken);
                consulted = fromNotes.Summary;
                asked.SentText = asked.SentText is null ? fromNotes.Text : $"{asked.SentText}\n\n{fromNotes.Text}";
                asked.ModelText = $"{asked.SentText}\n\n{ChatPrompt.QuestionIntro}{asked.Text}";
                written = await WriteAsync(writing);
            }

            // Told about neither, the model wrote no block: its answer is shown as it is.
            if (notes is null && library is null)
            {
                answer.Text = written;
                return;
            }

            // Only once the answer is complete: an answer that was stopped or broke off writes nothing.
            var (text, requests) = notes is null ? (written, []) : NoteBlocks.Parse(written);
            answer.Text = ReadBlocks.Visible(text, stillWritten: false);
            answer.Noted = consulted;
            if (notes is not null && requests.Count > 0)
            {
                // The model is told its own answer as it wrote it, so that it knows what it noted.
                answer.ModelText = written;
                answer.Noted = string.Join('\n', new[] { consulted }.Concat(requests.Select(notes.Write)).Where(line => line is not null));
            }

            async Task<string> WriteAsync(string? instructions)
            {
                // The empty answer that waits for its text is not part of what the model is asked.
                IReadOnlyList<ChatTurn> conversation =
                [
                    .. Messages
                        .Where(message => message.IsPartOfConversation && message != answer && (message.ModelText ?? message.Text).Length > 0)
                        .Select(message => new ChatTurn(message.Role, message.ModelText ?? message.Text)),
                ];

                var pieces = instructions is null
                    ? provider.AnswerAsync(conversation, cancellationToken)
                    : provider.AnswerAsync(conversation, instructions, cancellationToken);
                var whole = new StringBuilder();
                await foreach (var piece in pieces)
                {
                    // A block is not shown, so the page goes on waiting while nothing else arrived.
                    whole.Append(piece);
                    answer.Text = notes is null && library is null ? whole.ToString()
                        : ReadBlocks.Visible(notes is null ? whole.ToString() : NoteBlocks.Visible(whole.ToString()));
                    answer.IsWaiting = answer.Text.Length == 0;
                }

                return whole.ToString();
            }
        }
        catch (OperationCanceledException)
        {
            if (answer.Text.Length == 0)
            {
                answer.Error = "Stopped.";
            }
        }
        catch (ChatException exception)
        {
            answer.Error = exception.Message;
        }
        finally
        {
            answer.IsWaiting = false;
            if (answer.Text.Length == 0 && answer.Noted is null)
            {
                // Two questions in a row are not a conversation a model accepts, so both are left out.
                asked.IsPartOfConversation = false;
                answer.IsPartOfConversation = false;
                unanswered?.Invoke();
            }

            _answering?.Dispose();
            _answering = null;
            IsAnswering = false;
            NotifyStateChanged();
        }
    }
}
