using System.Diagnostics;

namespace Workbench.App.Threading;

/// <summary>
/// The one way work reaches the UI thread (WB-030, spec 2.8, NFR-04). Runtime events arrive on
/// background threads; view models never touch a thread themselves, they are only ever called on
/// the UI thread, and this is the seam that makes that checkable.
/// </summary>
internal interface IUiDispatcher
{
    /// <summary>True when the caller is on the UI thread.</summary>
    public bool CheckAccess();

    /// <summary>Runs <paramref name="action"/> on the UI thread later, in the order posted. Never runs it inline.</summary>
    public void Post(Action action);
}

/// <summary>The UI-thread assertion view model code uses (WB-030).</summary>
internal static class UiThread
{
    /// <summary>
    /// Fails when the caller is not on the UI thread. Compiled into debug builds only, so a
    /// release build pays nothing; <see cref="Require"/> is the always-on form.
    /// </summary>
    [Conditional("DEBUG")]
    public static void Assert(IUiDispatcher dispatcher) => Require(dispatcher);

    /// <summary>Throws <see cref="InvalidOperationException"/> when the caller is not on the UI thread.</summary>
    public static void Require(IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (!dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("A view model member was called off the UI thread; marshal it through IUiDispatcher.");
        }
    }
}
