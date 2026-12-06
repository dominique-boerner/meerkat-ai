using System.Runtime.CompilerServices;
using Meerkat.Plugins.AI.Chat;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>
/// Claude Code is stood in for by the lines it writes; no process is started. Only the last tests ask
/// the real one, and only when MEERKAT_AI_LIVE is set, as that needs it installed and signed in.
/// </summary>
public class ClaudeCodeChatProviderTests
{
    private static readonly IReadOnlyList<ChatTurn> Question = [new(ChatRole.User, "Hi")];

    private readonly List<ClaudeCodeRequest> _requests = [];

    [Fact]
    public async Task Answer_is_returned_piece_by_piece_without_what_the_model_thought()
    {
        var provider = Provider(
            """{"type":"system","subtype":"init","tools":[],"model":"claude-haiku-5-5"}""",
            """{"type":"stream_event","event":{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":""}}}""",
            """{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"hm"}}}""",
            """{"type":"stream_event","event":{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Hel"}}}""",
            "not a line of the stream",
            """{"type":"stream_event","event":{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"lo"}}}""",
            """{"type":"assistant","message":{"content":[{"type":"text","text":"Hello"}]}}""",
            """{"type":"result","subtype":"success","is_error":false,"result":"Hello"}""");

        var pieces = await CollectAsync(provider.AnswerAsync(Question, CancellationToken.None));

        Assert.Equal(["Hel", "lo"], pieces);
    }

    [Fact]
    public async Task Answer_that_was_not_written_piece_by_piece_is_taken_from_the_result()
    {
        var provider = Provider("""{"type":"result","subtype":"success","is_error":false,"result":"Hello"}""");

        Assert.Equal(["Hello"], await CollectAsync(provider.AnswerAsync(Question, CancellationToken.None)));
    }

    [Fact]
    public async Task Claude_Code_is_only_asked_to_answer()
    {
        var provider = ProviderFor("sonnet");

        await CollectAsync(provider.AnswerAsync(Question, CancellationToken.None));
        await CollectAsync(provider.AnswerQuicklyAsync(Question, CancellationToken.None));

        var request = _requests[0];
        Assert.Equal(("claude", "sonnet", "Hi", false), (request.Executable, request.Model, request.Prompt, request.Quickly));
        var arguments = request.Arguments;
        Assert.Contains("--print", arguments);
        Assert.Contains("--safe-mode", arguments);
        Assert.Contains("--no-session-persistence", arguments);

        // No tools at all, and nobody who could allow one.
        Assert.Equal(string.Empty, After(arguments, "--tools"));
        Assert.Equal("none", After(arguments, "--permission-prompts"));
        Assert.Equal(ChatPrompt.System, After(arguments, "--system-prompt"));
        Assert.Equal("sonnet", After(arguments, "--model"));
        Assert.DoesNotContain("--effort", arguments);

        // The question itself is no argument: it goes in through the standard input.
        Assert.DoesNotContain("Hi", arguments);
        Assert.Equal("low", After(_requests[1].Arguments, "--effort"));
    }

    [Fact]
    public async Task What_the_model_is_told_in_addition_follows_the_system_prompt()
    {
        var provider = ProviderFor("sonnet");

        await CollectAsync(provider.AnswerAsync(Question, "You can write notes.", CancellationToken.None));

        Assert.Equal($"{ChatPrompt.System}\n\nYou can write notes.", After(_requests[0].Arguments, "--system-prompt"));

        // Still without tools: a note is asked for in the text of the answer.
        Assert.Equal(string.Empty, After(_requests[0].Arguments, "--tools"));
    }

    [Fact]
    public async Task Default_model_names_none()
    {
        var provider = ProviderFor(ClaudeCodeChatProvider.DefaultModel);

        await CollectAsync(provider.AnswerAsync(Question, CancellationToken.None));

        Assert.Null(_requests[0].Model);
        Assert.DoesNotContain("--model", _requests[0].Arguments);
    }

    [Fact]
    public void Conversation_goes_in_front_of_the_last_message()
    {
        IReadOnlyList<ChatTurn> conversation = [new(ChatRole.User, "One"), new(ChatRole.Assistant, "Two"), new(ChatRole.User, "Three")];

        Assert.Equal("Hi", ClaudeCodeChatProvider.ToPrompt(Question));
        Assert.Equal(
            "This is our conversation so far. Answer my last message.\n\n[Me]\nOne\n\n[You]\nTwo\n\n[Me]\nThree\n",
            ClaudeCodeChatProvider.ToPrompt(conversation));
    }

    [Theory]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Not logged in · Please run /login"}""", "Claude Code is not signed in. Start claude in a terminal and sign in there. It said: Not logged in · Please run /login")]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Usage limit reached"}""", "Claude Code could not answer: Usage limit reached")]
    [InlineData("""{"type":"result","subtype":"error_during_execution","is_error":true}""", "Claude Code could not answer: error_during_execution")]
    public async Task Failure_is_said_in_words_for_the_user(string line, string message)
    {
        var provider = Provider("""{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hel"}}}""", line);

        var exception = await Assert.ThrowsAsync<ChatException>(() => CollectAsync(provider.AnswerAsync(Question, CancellationToken.None)));

        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public async Task Models_are_the_names_Claude_Code_takes()
    {
        Assert.Equal(["default", "fable", "opus", "sonnet", "haiku"], await Provider().ListModelsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_real_Claude_Code_answers_when_asked_for()
    {
        if (Environment.GetEnvironmentVariable("MEERKAT_AI_LIVE") is not { Length: > 0 } || ClaudeCodeChatProvider.Find() is not { } path)
        {
            return;
        }

        Assert.Contains("Claude Code", await ClaudeCodeChatProvider.ReadVersionAsync(path, CancellationToken.None));
        var provider = new ClaudeCodeChatProvider(path, "haiku");
        IReadOnlyList<ChatTurn> conversation = [new(ChatRole.User, "My word is \"Erdmännchen\"."), new(ChatRole.Assistant, "Noted."), new(ChatRole.User, "Answer with my word and nothing else.")];

        var answer = string.Concat(await CollectAsync(provider.AnswerQuicklyAsync(conversation, CancellationToken.None)));

        Assert.Contains("Erdmännchen", answer);
    }

    [Theory]
    [InlineData("Write down that the release is planned for Friday.", 1)]
    [InlineData("How many days does a week have?", 0)]
    public async Task The_real_Claude_Code_writes_a_note_when_asked_to_and_none_otherwise(string question, int notes)
    {
        if (Environment.GetEnvironmentVariable("MEERKAT_AI_LIVE") is not { Length: > 0 } || ClaudeCodeChatProvider.Find() is not { } path)
        {
            return;
        }

        var provider = new ClaudeCodeChatProvider(path, "haiku");
        var instructions = ChatPrompt.Notes(new DateOnly(2026, 12, 6));

        var answer = string.Concat(await CollectAsync(provider.AnswerAsync([new(ChatRole.User, question)], instructions, CancellationToken.None)));

        var (text, requests) = Meerkat.Plugins.AI.Notes.NoteBlocks.Parse(answer);
        Assert.True(requests.Count == notes, answer);
        Assert.DoesNotContain("<note", text);
        // In whatever language the model answers: it tends to take the one of the system.
        Assert.All(requests, request => Assert.Matches("Friday|Freitag", request.Text));
    }

    private ClaudeCodeChatProvider Provider(params string[] lines) => ProviderFor("default", lines);

    private ClaudeCodeChatProvider ProviderFor(string model, params string[] lines) => new("claude", model, (request, cancellationToken) =>
    {
        _requests.Add(request);
        return LinesAsync(lines, cancellationToken);
    });

    private static string After(IReadOnlyList<string> arguments, string name) => arguments[arguments.ToList().IndexOf(name) + 1];

    private static async IAsyncEnumerable<string> LinesAsync(string[] lines, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return line;
        }
    }

    private static async Task<List<string>> CollectAsync(IAsyncEnumerable<string> pieces)
    {
        var collected = new List<string>();
        await foreach (var piece in pieces)
        {
            collected.Add(piece);
        }

        return collected;
    }
}
