using Avalonia.Controls;
using Workbench.App.ViewModels;
using Workbench.App.Views;

namespace Workbench.App.Services;

/// <summary>Shows the quit confirmation as a dialog over the main window (WB-042).</summary>
internal sealed class AvaloniaQuitConfirmation(MainWindowHolder holder) : IQuitConfirmation
{
    public async Task<bool> ConfirmAsync(int runningSessions)
    {
        var model = new QuitConfirmationViewModel(runningSessions);
        var dialog = new QuitConfirmationWindow { DataContext = model };
        dialog.Closed += (_, _) => model.Dismiss();
        _ = model.Result.ContinueWith(_ => dialog.Close(), TaskScheduler.FromCurrentSynchronizationContext());

        if (holder.Current is Window owner && owner.IsVisible)
        {
            _ = dialog.ShowDialog(owner);
        }
        else
        {
            dialog.Show();
        }

        return await model.Result.ConfigureAwait(true);
    }
}
