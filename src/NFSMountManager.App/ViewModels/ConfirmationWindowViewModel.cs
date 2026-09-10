using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NFSMountManager.App.ViewModels;

public sealed partial class ConfirmationWindowViewModel(string message, string confirmButtonText) : ObservableObject
{
    public string Message { get; } = message;

    public string ConfirmButtonText { get; } = confirmButtonText;

    public event EventHandler<bool>? RequestClose;

    [RelayCommand]
    private void Confirm() => RequestClose?.Invoke(this, true);

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
