using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Meerkat.Plugins.AI.Chat;

/// <summary>What is asked of Claude Code: one run of its command line that answers and ends.</summary>
/// <param name="Model">Null leaves the model to what Claude Code is set to.</param>
/// <param name="Quickly">True for a short question whose answer somebody is waiting for.</param>
public sealed record ClaudeCodeRequest(string Executable, string? Model, string Prompt, bool Quickly)
{
    /// <summary>What Claude Code is told in addition for this answer, such as that it can write notes; null for nothing.</summary>
    public string? Instructions { get; init; }

    /// <summary>
    /// The arguments of the run. Claude Code is only asked to answer: without tools, without what the
    /// user set up for their projects (CLAUDE.md, hooks, MCP servers, plugins), and without keeping the
    /// conversation among its sessions. The prompt goes in through the standard input.
    /// </summary>
    public IReadOnlyList<string> Arguments =>
    [
        "--print",
        "--safe-mode",
        "--tools", string.Empty,
        "--permission-prompts", "none",
        "--no-session-persistence",
        "--output-format", "stream-json",
        "--verbose",
        "--include-partial-messages",
        "--system-prompt", ChatPrompt.SystemWith(Instructions),
        .. Model is null ? Array.Empty<string>() : ["--model", Model],
        .. Quickly ? ["--effort", "low"] : Array.Empty<string>(),
    ];
}

/// <summary>
/// Answers with Claude Code, the command line of Anthropic, as it is installed and signed in on this
/// computer. No API key is needed: what is asked goes through the sign-in of Claude Code and counts
/// towards its plan.
/// </summary>
public sealed class ClaudeCodeChatProvider : IChatProvider
{
    /// <summary>Stands for the model Claude Code is set to; no model is named to it then.</summary>
    public const string DefaultModel = "default";

    /// <summary>The names Claude Code takes for the latest model of a kind.</summary>
    public static readonly IReadOnlyList<string> KnownModels = [DefaultModel, "fable", "opus", "sonnet", "haiku"];

    private const string ApiKeyVariable = "ANTHROPIC_API_KEY";

    private readonly string _executable;
    private readonly string? _model;
    private readonly Func<ClaudeCodeRequest, CancellationToken, IAsyncEnumerable<string>> _run;

    /// <param name="run">Replaces the process in tests: returns the lines Claude Code writes.</param>
    public ClaudeCodeChatProvider(string executable, string model, Func<ClaudeCodeRequest, CancellationToken, IAsyncEnumerable<string>>? run = null)
    {
        _executable = executable;
        _model = model.Length == 0 || model == DefaultModel ? null : model;
        _run = run ?? RunAsync;
    }

    public IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions: null, quickly: false, cancellationToken);

    public IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, string? instructions, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions, quickly: false, cancellationToken);

    public IAsyncEnumerable<string> AnswerQuicklyAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
        AnswerAsync(conversation, instructions: null, quickly: true, cancellationToken);

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken) => Task.FromResult(KnownModels);

    /// <summary>
    /// Finds Claude Code where a shell would: in the folders of PATH, and where its installer puts it.
    /// Null if it is not installed.
    /// </summary>
    public static string? Find()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "claude.exe" } : ["claude"];
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
        foreach (var folder in folders)
        {
            foreach (var name in names)
            {
                try
                {
                    var path = Path.Combine(folder, name);
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }
                catch (ArgumentException)
                {
                    // An entry of PATH that is no path is skipped, as a shell does.
                }
            }
        }

        return null;
    }

    /// <summary>What Claude Code says its version is, such as "2.1.337 (Claude Code)".</summary>
    /// <exception cref="ChatException">It could not be started or did not answer.</exception>
    public static async Task<string> ReadVersionAsync(string executable, CancellationToken cancellationToken)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable, "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new ChatException("Claude Code could not be started.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                var version = (await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false)).Trim();
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                return version.Length > 0 && process.ExitCode == 0
                    ? version.Split('\n')[0].Trim()
                    : throw new ChatException("Claude Code did not say which version it is.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Kill(process);
                throw new ChatException("Claude Code did not answer.");
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new ChatException($"Claude Code could not be started: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// The conversation as the one prompt a run takes. A single question is asked as it is; what was
    /// said before goes in front of the last one, as Claude Code keeps nothing between two runs.
    /// </summary>
    public static string ToPrompt(IReadOnlyList<ChatTurn> conversation)
    {
        if (conversation.Count == 1)
        {
            return conversation[0].Text;
        }

        var prompt = new StringBuilder("This is our conversation so far. Answer my last message.\n");
        foreach (var turn in conversation)
        {
            prompt.Append('\n').Append(turn.Role == ChatRole.User ? "[Me]\n" : "[You]\n").Append(turn.Text).Append('\n');
        }

        return prompt.ToString();
    }

    private async IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, string? instructions, bool quickly, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var request = new ClaudeCodeRequest(_executable, _model, ToPrompt(conversation), quickly) { Instructions = instructions };
        var answered = false;
        await foreach (var line in _run(request, cancellationToken).ConfigureAwait(false))
        {
            if (Read(line) is not { } read)
            {
                continue;
            }

            if (read.Failure is not null)
            {
                throw new ChatException(read.Failure);
            }

            // The result repeats the whole answer; it is only what is said if nothing was written piece by piece.
            if (read.Text is { Length: > 0 } text && !(read.IsResult && answered))
            {
                answered = true;
                yield return text;
            }
        }
    }

    /// <summary>
    /// What one line of the output means for the answer: a piece of it, its end, or nothing, as for the
    /// lines about the session and for what the model thought before it wrote.
    /// </summary>
    internal static (string? Text, string? Failure, bool IsResult)? Read(string line)
    {
        if (line.Length == 0 || line[0] != '{')
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            switch (Text(root, "type"))
            {
                case "stream_event"
                    when root.TryGetProperty("event", out var streamEvent)
                         && Text(streamEvent, "type") == "content_block_delta"
                         && streamEvent.TryGetProperty("delta", out var delta)
                         && Text(delta, "type") == "text_delta":
                    return (Text(delta, "text"), null, false);
                case "result":
                    var result = Text(root, "result");
                    return root.TryGetProperty("is_error", out var isError) && isError.ValueKind == JsonValueKind.True
                        ? (null, Explain(result ?? Text(root, "subtype")), true)
                        : (result, null, true);
                default:
                    return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Explain(string? said)
    {
        if (string.IsNullOrWhiteSpace(said))
        {
            return "Claude Code ended without an answer.";
        }

        return said.Contains("/login", StringComparison.OrdinalIgnoreCase) || said.Contains("log in", StringComparison.OrdinalIgnoreCase)
            ? $"Claude Code is not signed in. Start claude in a terminal and sign in there. It said: {said.Trim()}"
            : $"Claude Code could not answer: {said.Trim()}";
    }

    private static async IAsyncEnumerable<string> RunAsync(ClaudeCodeRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(request.Executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,

            // Not in a project of the user: nothing there is to be read for a question from Meerkat.
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var argument in request.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // With a key in the environment Claude Code would bill the API instead of using its sign-in.
        start.Environment.Remove(ApiKeyVariable);

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new ChatException("Claude Code could not be started.");
        }
        catch (Win32Exception exception)
        {
            throw new ChatException($"Claude Code could not be started: {exception.Message}", exception);
        }

        using (process)
        using (cancellationToken.Register(() => Kill(process)))
        {
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                await process.StandardInput.WriteAsync(request.Prompt.AsMemory(), cancellationToken).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // It ended before it read the question; why is said below.
            }

            var wroteAnything = false;
            while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                wroteAnything |= line.Length > 0;
                yield return line;
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0 && !wroteAnything)
            {
                var said = (await errors.ConfigureAwait(false)).Trim();
                throw new ChatException(Explain(said.Length == 0 ? $"exit code {process.ExitCode}" : said));
            }
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // It ended by itself in the meantime.
        }
    }
}
