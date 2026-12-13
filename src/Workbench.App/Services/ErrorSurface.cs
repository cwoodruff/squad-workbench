using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workbench.App.Services;

/// <summary>
/// The non-fatal error banner at the top of the main window. It shows the latest problem the
/// app recovered from and stays until the user dismisses it. Use it from the UI thread only;
/// <see cref="GlobalExceptionHandler"/> marshals reports from other threads.
/// </summary>
internal sealed partial class ErrorSurface : ObservableObject
{
    /// <summary>How many problems were reported since the banner was last dismissed.</summary>
    [ObservableProperty]
    public partial int Count { get; private set; }

    /// <summary>The message shown, or null when there is nothing to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Message { get; private set; }

    public bool HasError => Message is not null;

    /// <summary>Shows <paramref name="message"/>, replacing any message already shown.</summary>
    public void Report(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        Message = message;
        Count++;
    }

    [RelayCommand]
    private void Dismiss()
    {
        Message = null;
        Count = 0;
    }
}
