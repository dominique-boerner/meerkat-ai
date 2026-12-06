using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Meerkat.Plugins.AI.Settings;

namespace Meerkat.Plugins.AI.Views;

public partial class AISettingsView : UserControl
{
    public AISettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (ViewModel is { } viewModel)
            {
                // The key was stored: the dots take its place again.
                viewModel.KeyStored += (_, _) => KeyBox.Clear();
            }
        };
    }

    private AISettingsPageViewModel? ViewModel => DataContext as AISettingsPageViewModel;

    // The key is handed over here and not bound: it is never read back into the field.
    private void OnKeyChanged(object? sender, TextChangedEventArgs e)
    {
        if (ViewModel is { } viewModel)
        {
            viewModel.ApiKey = KeyBox.Text ?? string.Empty;
        }
    }

    // A key is complete when the field is left or Enter is pressed, not with every character.
    private void OnKeyLostFocus(object? sender, RoutedEventArgs e) => ViewModel?.CheckApiKeyCommand.Execute(null);

    private void OnKeyKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ViewModel?.CheckApiKeyCommand.Execute(null);
        }
    }
}
