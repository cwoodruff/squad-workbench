namespace Workbench.App.Services;

/// <summary>The explicit quit flow (WB-042, FR-11). Use it on the UI thread.</summary>
internal interface IQuitFlow
{
    /// <summary>
    /// Quits: at once when no session is running, otherwise after the user confirms, stopping every
    /// session first. Never throws. Completes when the quit was started or declined.
    /// </summary>
    public Task RequestQuitAsync();
}

/// <summary>Asks the user to confirm quitting while sessions run.</summary>
internal interface IQuitConfirmation
{
    /// <summary>True when the user chose to quit and stop <paramref name="runningSessions"/> sessions.</summary>
    public Task<bool> ConfirmAsync(int runningSessions);
}
