using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Views;

public partial class AIView : UserControl
{
    private readonly Action _openSettings;
    private bool _followsAnswer = true;

    /// <summary>Only for the XAML loader and previewer, which want a constructor without parameters.</summary>
    public AIView()
        : this(new ChatViewModel(new NoProviders()), () => { })
    {
    }

    public AIView(ChatViewModel viewModel, Action openSettings)
    {
        _openSettings = openSettings;
        DataContext = viewModel;
        InitializeComponent();

        // Before the text box makes a new line of the key.
        Input.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Puts the cursor into the input, for a question that was announced elsewhere.</summary>
    public void FocusInput() => Input.Focus();

    private void OnOpenSettings(object? sender, RoutedEventArgs e) => _openSettings();

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        // Enter sends, as in every chat; with Shift it is the new line the text box makes of it.
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            if (DataContext is ChatViewModel viewModel && viewModel.SendCommand.CanExecute(null))
            {
                viewModel.SendCommand.Execute(null);
            }
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y == 0)
        {
            // The user scrolled: follow the answer only as long as they stay at its end.
            _followsAnswer = Scroll.Offset.Y >= Scroll.ScrollBarMaximum.Y - 1;
        }
        else if (_followsAnswer)
        {
            Scroll.ScrollToEnd();
        }
    }

    private sealed class NoProviders : IChatProviderSource
    {
        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public string Title => string.Empty;

        public bool BriefsAutomatically => false;

        public string? SetupHint => null;

        public IChatProvider? Create() => null;
    }
}
