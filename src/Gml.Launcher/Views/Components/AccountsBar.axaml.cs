using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Gml.Launcher.ViewModels.Components;

namespace Gml.Launcher.Views.Components;

public partial class AccountsBar : UserControl
{
    public AccountsBar()
    {
        AvaloniaXamlLoader.Load(this);
    }

    // another window may have taken or left an account since the list was drawn
    private void OnFlyoutOpening(object? sender, EventArgs e)
    {
        if (DataContext is AccountsViewModel viewModel)
            _ = viewModel.Refresh();
    }

    private void OnPicked(object? sender, RoutedEventArgs e)
    {
        // after the command of the button has run
        Dispatcher.UIThread.Post(() => this.FindControl<Button>("OpenButton")?.Flyout?.Hide());
    }
}
