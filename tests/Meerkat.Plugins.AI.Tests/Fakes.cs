using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using Meerkat.Abstractions;
using Meerkat.Abstractions.Notes;
using Meerkat.Plugins.AI.Chat;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>Answers with what it was given, and remembers what it was asked.</summary>
internal sealed class FakeChatProvider : IChatProvider
{
    public List<IReadOnlyList<ChatTurn>> Asked { get; } = [];

    public IReadOnlyList<string> Pieces { get; set; } = ["Hello", " there"];

    /// <summary>Thrown after the pieces, as a connection that breaks off does.</summary>
    public ChatException? Failure { get; set; }

    /// <summary>While set, the answer stops after the pieces and waits to be cancelled.</summary>
    public bool WaitsAfterPieces { get; set; }

    public IReadOnlyList<string> Models { get; set; } = [];

    /// <summary>What the model was told in addition, per answer; null where nothing was.</summary>
    public List<string?> Instructions { get; } = [];

    public IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions: null, cancellationToken);

    public async IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, string? instructions, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Asked.Add(conversation);
        Instructions.Add(instructions);
        foreach (var piece in Pieces)
        {
            yield return piece;
        }

        if (WaitsAfterPieces)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (Failure is not null)
        {
            throw Failure;
        }
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken) =>
        Failure is null ? Task.FromResult(Models) : Task.FromException<IReadOnlyList<string>>(Failure);
}

internal sealed class FakeProviderSource(IChatProvider provider) : IChatProviderSource
{
    public event EventHandler? Changed;

    public string Title => "Fake · model";

    public bool BriefsAutomatically { get; set; }

    public bool SendsReports { get; set; } = true;

    public string? SetupHint { get; private set; }

    public IChatProvider? Create() => SetupHint is null ? provider : null;

    public void SetHint(string? hint)
    {
        SetupHint = hint;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class FakeSettingsStore : IWidgetSettingsStore
{
    private readonly Dictionary<string, object> _stored = [];

    public event EventHandler? Reloaded;

    public T Load<T>(string widgetId)
        where T : class, new() => _stored.TryGetValue(widgetId, out var settings) ? (T)settings : new T();

    public void Save<T>(string widgetId, T settings)
        where T : class => _stored[widgetId] = settings;

    public void RaiseReloaded() => Reloaded?.Invoke(this, EventArgs.Empty);
}

internal sealed class FakeSecretStore : IWidgetSecretStore
{
    private readonly Dictionary<string, string> _secrets = [];

    public string? Read(string key) => _secrets.GetValueOrDefault(key);

    public void Write(string key, string secret) => _secrets[key] = secret;

    public void Delete(string key) => _secrets.Remove(key);
}

/// <summary>Stands in for the network: answers every request with what the test decides.</summary>
internal sealed class FakeHttpHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string? Body)> Requests { get; } = [];

    public static HttpResponseMessage Text(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));
        return respond(request, body);
    }
}

/// <summary>Stands in for the shell: hands out what the test says the widgets share, and takes the actions offered on it.</summary>
internal sealed class FakeWidgetReports : IMeerkatReports, IContributions<WidgetReportContext>
{
    public event EventHandler? Changed;

    public List<WidgetReportSource> Sources { get; } = [];

    /// <summary>The actions that were added and not taken back.</summary>
    public List<Contribution<WidgetReportContext>> Offered { get; } = [];

    public IContributions<WidgetReportContext> Actions => this;

    /// <summary>What the plugin added to the menu of a note and did not take back.</summary>
    public FakeNotes Notes { get; } = new();

    /// <summary>The app a widget is handed, of which the reports and the notes are there.</summary>
    public IMeerkatApp App
    {
        get
        {
            var app = System.Reflection.DispatchProxy.Create<IMeerkatApp, AppProxy>();
            ((AppProxy)(object)app).Reports = this;
            ((AppProxy)(object)app).Notes = Notes;
            return app;
        }
    }

    public IReadOnlyList<WidgetReportSource> All() => [.. Sources];

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public IDisposable Add(Contribution<WidgetReportContext> contribution)
    {
        Offered.Add(contribution);
        return new Withdrawal(() => Offered.Remove(contribution));
    }

    public IReadOnlyList<WidgetReportAction> ActionsFor(string widgetId, string reportId) => throw new NotSupportedException();

    private sealed class Withdrawal(Action withdraw) : IDisposable
    {
        public void Dispose() => withdraw();
    }

    /// <summary>Answers for the parts of the app the tests use, whatever else Meerkat adds to it later.</summary>
    public class AppProxy : System.Reflection.DispatchProxy
    {
        public IMeerkatReports? Reports { get; set; }

        public IMeerkatNotes? Notes { get; set; }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name switch
            {
                "get_Reports" => Reports,
                "get_Notes" => Notes,
                _ => throw new NotSupportedException(targetMethod?.Name),
            };
    }

    public static WidgetReport Report(string id, string title, WidgetSeverity severity, string text, DateTimeOffset? since = null) => new()
    {
        Id = id,
        Kind = severity == WidgetSeverity.Ok ? "pipelines" : "pipeline-failed",
        Title = title,
        Severity = severity,
        Since = since,
        Read = _ => Task.FromResult(text),
    };
}

/// <summary>Stands in for the Notes widget: takes the entries offered for the menu of a note, and what is to be written.</summary>
internal sealed class FakeNotes : IMeerkatNotes, IContributions<NoteContext>
{
    public List<Contribution<NoteContext>> Offered { get; } = [];

    public IContributions<NoteContext> NoteMenu => this;

    public IDisposable Add(Contribution<NoteContext> contribution)
    {
        Offered.Add(contribution);
        return new Withdrawal(() => Offered.Remove(contribution));
    }

    public IReadOnlyList<NoteMenuEntry> NoteMenuFor(NoteContext note) => throw new NotSupportedException();

    /// <summary>False as while the Notes widget is not running.</summary>
    public bool CanWrite { get; set; }

    /// <summary>False as while the Notes widget is not running, or in a Meerkat that does not let plugins read.</summary>
    public bool CanRead { get; set; }

    /// <summary>The notes there are, as the Notes widget would list them.</summary>
    public List<NoteSummary> Listed { get; } = [];

    /// <summary>What was searched for, in the order it was.</summary>
    public List<string> Searched { get; } = [];

    /// <summary>What a search finds, whatever is searched for.</summary>
    public List<NoteMatch> Matches { get; } = [];

    public IReadOnlyList<NoteSummary> ListNotes() => [.. Listed];

    public IReadOnlyList<NoteMatch> SearchNotes(string text)
    {
        Searched.Add(text);
        return [.. Matches];
    }

    /// <summary>While set, nothing is written and this is the reason given.</summary>
    public string? Failure { get; set; }

    public List<string> QuickNotes { get; } = [];

    public List<(string Title, string Markdown, string Folder)> Created { get; } = [];

    public NoteWriteResult AddQuickNote(string text)
    {
        if (Failure is not null)
        {
            return NoteWriteResult.Failed(Failure);
        }

        QuickNotes.Add(text);
        return NoteWriteResult.Written(new NoteContext("scratchpad", string.Empty, System.IO.Path.Combine("Notes", "scratchpad.md")));
    }

    public NoteWriteResult CreateNote(string title, string markdown, string folder = "")
    {
        if (Failure is not null)
        {
            return NoteWriteResult.Failed(Failure);
        }

        Created.Add((title, markdown, folder));
        return NoteWriteResult.Written(new NoteContext(title, folder, System.IO.Path.Combine("Notes", folder, $"{title}.md")));
    }

    private sealed class Withdrawal(Action withdraw) : IDisposable
    {
        public void Dispose() => withdraw();
    }
}

/// <summary>A folder of its own for a test, which goes with it.</summary>
internal sealed class TemporaryDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("meerkat-ai-").FullName;

    public string Write(string name, string text)
    {
        var path = System.IO.Path.Combine(Path, name);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
