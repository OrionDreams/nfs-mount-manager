using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using NFSMountManager.App.ViewModels;
using NFSMountManager.App.Views;

namespace NFSMountManager.App.Services;

public interface IConfirmationService
{
    Task<bool> ConfirmAsync(string title, string message, string confirmButtonText = "Delete");
}

public sealed class ConfirmationService : IConfirmationService
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText = "Delete")
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop
            || desktop.MainWindow is not { } owner)
            return false;

        var viewModel = new ConfirmationWindowViewModel(message, confirmButtonText);
        var dialog = new ConfirmationWindow
        {
            Title = title,
            DataContext = viewModel
        };
        viewModel.RequestClose += (_, result) => dialog.Close(result);

        return await dialog.ShowDialog<bool>(owner);
    }
}
