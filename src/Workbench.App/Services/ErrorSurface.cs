using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Workbench.App.Services;

/// <summary>How the banner presents a message.</summary>
internal enum BannerSeverity
{
    /// <summary>Something failed. Shown with the critical brushes and announced assertively.</summary>
    Error,

    /// <summary>Information, such as a feature that is not set up yet. Shown with the informational brushes.</summary>
    Info,
}

/// <summary>
/// The banner at the top of the main window. It shows the latest problem the app recovered
/// from, or a piece of information, and stays until the user dismisses it. Use it from the UI
/// thread only; <see cref="GlobalExceptionHandler"/> marshals reports from other threads.
/// </summary>
internal sealed partial class ErrorSurface : ObservableObject
{
    /// <summary>How many messages were shown since the banner was last dismissed.</summary>
    [ObservableProperty]
    public partial int Count { get; private set; }

    /// <summary>The message shown, or null when there is nothing to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Message { get; private set; }

    /// <summary>The severity of <see cref="Message"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInformational))]
    public partial BannerSeverity Severity { get; private set; }

    public bool HasError => Message is not null;

    /// <summary>True when the message shown is <see cref="BannerSeverity.Info"/>; the view styles the banner by it.</summary>
    public bool IsInformational => Severity == BannerSeverity.Info;

    /// <summary>Shows an error, replacing any message already shown.</summary>
    public void Report(string message) => Show(message, BannerSeverity.Error);

    /// <summary>Shows information, replacing any message already shown.</summary>
    public void Inform(string message) => Show(message, BannerSeverity.Info);

    private void Show(string message, BannerSeverity severity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        Severity = severity;
        Message = message;
        Count++;
    }

    [RelayCommand]
    private void Dismiss()
    {
        Message = null;
        Severity = BannerSeverity.Error;
        Count = 0;
    }
}
