using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Views;

/// <summary>
/// A single input line that appears above whatever the user is working on, takes a question and shows
/// the answer below it. The conversation is the one of the page, so it can be followed up there.
/// </summary>
public partial class AskWindow : Window
{
    private readonly ChatViewModel _viewModel;
    private readonly Action _openInPanel;
    private bool _followsAnswer = true;
    private bool _isClosing;

    /// <summary>Only for the XAML loader and previewer, which want a constructor without parameters.</summary>
    public AskWindow()
        : this((ChatViewModel)new AIView().DataContext!, () => { })
    {
    }

    public AskWindow(ChatViewModel viewModel, Action openInPanel)
    {
        _viewModel = viewModel;
        _openInPanel = openInPanel;
        DataContext = viewModel;
        InitializeComponent();
        UpdatePlaceholder();
        Input.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
        Opened += (_, _) => ShowAgain();
        Closing += (_, _) => _isClosing = true;

        // The window belongs to the moment it was called up; left behind it would only cover the screen.
        // An answer that is still being written is completed on the page. The menu of the input and of
        // the answer does not count as leaving it.
        Deactivated += (_, _) =>
        {
            if (Input.ContextFlyout is not { IsOpen: true } && AnswerText.ContextFlyout is not { IsOpen: true })
            {
                CloseOnce();
            }
        };
    }

    /// <summary>Brings a window that is already open back to the front.</summary>
    public void ShowAgain()
    {
        Activate();
        Input.Focus();
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseOnce();
        }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            Ask();
            CloseOnce();
            _openInPanel();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Ask();
        }
    }

    private void OnInputChanged(object? sender, TextChangedEventArgs e) => UpdatePlaceholder();

    private void UpdatePlaceholder()
    {
        Placeholder.IsVisible = string.IsNullOrEmpty(Input.Text);

        // Without a question, Enter asks what is going on, as long as there is something to say about it.
        Placeholder.Text = _viewModel.HasAttention && _viewModel.WriteBriefingCommand.CanExecute(null)
            ? $"{_viewModel.AttentionTitle} · Enter for a briefing, or ask"
            : "Ask something …";
    }

    private void Ask()
    {
        // An empty line asks for the briefing; a question is a question.
        var asked = string.IsNullOrWhiteSpace(Input.Text) ? _viewModel.Brief() : _viewModel.Ask(Input.Text);
        if (asked)
        {
            Input.Clear();
            _followsAnswer = true;
            AnswerArea.IsVisible = true;
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y == 0)
        {
            _followsAnswer = Scroll.Offset.Y >= Scroll.ScrollBarMaximum.Y - 1;
        }
        else if (_followsAnswer)
        {
            Scroll.ScrollToEnd();
        }
    }

    private void CloseOnce()
    {
        if (!_isClosing)
        {
            _isClosing = true;
            Close();
        }
    }
}
