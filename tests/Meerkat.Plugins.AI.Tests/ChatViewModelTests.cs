using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Tests;

public class ChatViewModelTests
{
    private readonly FakeChatProvider _provider = new();
    private readonly FakeProviderSource _source;
    private readonly ChatViewModel _viewModel;

    public ChatViewModelTests()
    {
        _source = new FakeProviderSource(_provider);
        _viewModel = new ChatViewModel(_source);
    }

    [Fact]
    public async Task Question_and_answer_appear_in_the_conversation()
    {
        Assert.True(_viewModel.Ask("  What is up?  "));
        await _viewModel.Answer;

        Assert.Collection(
            _viewModel.Messages,
            asked =>
            {
                Assert.True(asked.IsUser);
                Assert.Equal("What is up?", asked.Text);
            },
            answer =>
            {
                Assert.False(answer.IsUser);
                Assert.Equal("Hello there", answer.Text);
                Assert.Null(answer.Error);
                Assert.False(answer.IsWaiting);
            });
        Assert.Same(_viewModel.Messages[1], _viewModel.LastAnswer);
        Assert.False(_viewModel.IsAnswering);
    }

    [Fact]
    public async Task Model_is_asked_the_whole_conversation_without_the_answer_it_is_about_to_write()
    {
        _viewModel.Ask("First");
        await _viewModel.Answer;
        _viewModel.Ask("Second");
        await _viewModel.Answer;

        Assert.Equal([new ChatTurn(ChatRole.User, "First")], _provider.Asked[0]);
        Assert.Equal(
            [new ChatTurn(ChatRole.User, "First"), new ChatTurn(ChatRole.Assistant, "Hello there"), new ChatTurn(ChatRole.User, "Second")],
            _provider.Asked[1]);
    }

    [Fact]
    public async Task Send_takes_the_input_and_empties_it()
    {
        _viewModel.Input = "From the page";
        Assert.True(_viewModel.SendCommand.CanExecute(null));

        _viewModel.SendCommand.Execute(null);
        await _viewModel.Answer;

        Assert.Equal(string.Empty, _viewModel.Input);
        Assert.Equal("From the page", _viewModel.Messages[0].Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    public void Nothing_is_asked_without_text(string input)
    {
        _viewModel.Input = input;

        Assert.False(_viewModel.SendCommand.CanExecute(null));
        Assert.False(_viewModel.Ask(input));
        Assert.Empty(_viewModel.Messages);
    }

    [Fact]
    public async Task Failure_is_shown_with_the_answer_and_both_are_kept_from_the_model()
    {
        _provider.Pieces = [];
        _provider.Failure = new ChatException("Ollama does not answer.");
        _viewModel.Ask("Lost");
        await _viewModel.Answer;

        Assert.Equal("Ollama does not answer.", _viewModel.Messages[1].Error);
        Assert.Equal(string.Empty, _viewModel.Messages[1].Text);

        _provider.Failure = null;
        _provider.Pieces = ["Fine"];
        _viewModel.Ask("Again");
        await _viewModel.Answer;

        // Two questions in a row would be refused, so the one without an answer is left out.
        Assert.Equal([new ChatTurn(ChatRole.User, "Again")], _provider.Asked[1]);
    }

    [Fact]
    public async Task Answer_that_broke_off_keeps_what_was_written_and_stays_part_of_the_conversation()
    {
        _provider.Pieces = ["Half an"];
        _provider.Failure = new ChatException("The connection broke off.");
        _viewModel.Ask("Tell me");
        await _viewModel.Answer;

        Assert.Equal("Half an", _viewModel.Messages[1].Text);
        Assert.Equal("The connection broke off.", _viewModel.Messages[1].Error);

        _provider.Failure = null;
        _viewModel.Ask("Go on");
        await _viewModel.Answer;

        Assert.Equal(3, _provider.Asked[1].Count);
        Assert.Equal(new ChatTurn(ChatRole.Assistant, "Half an"), _provider.Asked[1][1]);
    }

    [Fact]
    public async Task Stop_ends_the_answer_and_keeps_what_was_written()
    {
        _provider.WaitsAfterPieces = true;
        _viewModel.Ask("Long story");
        Assert.True(_viewModel.IsAnswering);
        Assert.True(_viewModel.StopCommand.CanExecute(null));

        // A second question has to wait for the first answer.
        Assert.False(_viewModel.Ask("Impatient"));

        _viewModel.StopCommand.Execute(null);
        await _viewModel.Answer;

        Assert.False(_viewModel.IsAnswering);
        Assert.Equal("Hello there", _viewModel.Messages[1].Text);
        Assert.Null(_viewModel.Messages[1].Error);
        Assert.Equal(2, _viewModel.Messages.Count);
    }

    [Fact]
    public async Task Stop_before_the_first_word_says_so()
    {
        _provider.Pieces = [];
        _provider.WaitsAfterPieces = true;
        _viewModel.Ask("Never mind");

        _viewModel.StopCommand.Execute(null);
        await _viewModel.Answer;

        Assert.Equal("Stopped.", _viewModel.Messages[1].Error);
        Assert.False(_viewModel.Messages[1].IsWaiting);
    }

    [Fact]
    public async Task Without_a_model_the_answer_says_what_is_missing()
    {
        _source.SetHint("Enter an API key.");
        Assert.False(_viewModel.IsSetUp);

        _viewModel.Ask("Anybody there?");
        await _viewModel.Answer;

        Assert.Equal("Enter an API key.", _viewModel.Messages[1].Error);
        Assert.Empty(_provider.Asked);
    }

    [Fact]
    public void Change_of_the_settings_reaches_the_page()
    {
        var changed = new List<string?>();
        _viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _source.SetHint("Choose a model.");

        Assert.Contains(nameof(ChatViewModel.SetupHint), changed);
        Assert.Contains(nameof(ChatViewModel.IsSetUp), changed);
        Assert.Contains(nameof(ChatViewModel.ProviderTitle), changed);
        Assert.Equal("Choose a model.", _viewModel.SetupHint);
    }

    [Fact]
    public async Task New_chat_forgets_the_conversation()
    {
        Assert.False(_viewModel.NewChatCommand.CanExecute(null));
        _viewModel.Ask("Old");
        await _viewModel.Answer;
        Assert.True(_viewModel.NewChatCommand.CanExecute(null));

        _viewModel.NewChatCommand.Execute(null);

        Assert.Empty(_viewModel.Messages);
        Assert.Null(_viewModel.LastAnswer);
        Assert.False(_viewModel.HasMessages);

        _viewModel.Ask("New");
        await _viewModel.Answer;
        Assert.Equal([new ChatTurn(ChatRole.User, "New")], _provider.Asked[1]);
    }
}
