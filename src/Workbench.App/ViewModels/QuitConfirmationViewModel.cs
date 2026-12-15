using System.Globalization;
using CommunityToolkit.Mvvm.Input;

namespace Workbench.App.ViewModels;

/// <summary>
/// The quit confirmation (WB-042): what quitting will do, and Quit or Cancel. Neither answer is
/// the default; Escape cancels. <see cref="Result"/> completes with the answer.
/// </summary>
internal sealed partial class QuitConfirmationViewModel
{
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public QuitConfirmationViewModel(int runningSessions) =>
        Message = runningSessions == 1
            ? "1 session is still running. Quitting stops it and ends its process."
            : string.Create(CultureInfo.InvariantCulture, $"{runningSessions} sessions are still running. Quitting stops them and ends their processes.");

    public string Title { get; } = "Quit Squad Workbench?";

    public string Message { get; }

    public string QuitText { get; } = "Quit and stop sessions";

    public string CancelText { get; } = "Cancel";

    /// <summary>Completes true for Quit, false for Cancel or a closed dialog.</summary>
    public Task<bool> Result => _result.Task;

    /// <summary>Answers false if nothing was chosen (the dialog was closed).</summary>
    public void Dismiss() => _result.TrySetResult(false);

    [RelayCommand]
    private void Quit() => _result.TrySetResult(true);

    [RelayCommand]
    private void Cancel() => _result.TrySetResult(false);
}
