using System.Collections.ObjectModel;
using System.ComponentModel;
using Workbench.App.Approvals;
using Workbench.App.Services;

namespace Workbench.App.ViewModels;

/// <summary>
/// The Needs you page (spec 2.11, FR-09, WB-040): every pending approval as a card and every
/// session awaiting input with a jump to it, across all sessions, oldest first.
/// </summary>
internal sealed class NeedsYouViewModel : PageViewModel, IDisposable
{
    private readonly NeedsYouFeed _feed;

    public NeedsYouViewModel(NeedsYouFeed feed)
        : base(AppPage.NeedsYou, "Needs you", "Nothing needs you right now.")
    {
        ArgumentNullException.ThrowIfNull(feed);
        _feed = feed;
        _feed.PropertyChanged += OnFeedChanged;
    }

    /// <summary>The approval cards and awaiting-input rows, oldest first.</summary>
    public ReadOnlyObservableCollection<NeedsYouEntryViewModel> Entries => _feed.Entries;

    /// <summary>True while the empty state is shown.</summary>
    public bool IsEmpty => _feed.IsEmpty;

    /// <summary>What the last decision did; read aloud by screen readers when it changes.</summary>
    public string? LastOutcome => _feed.LastOutcome;

    public void Dispose() => _feed.PropertyChanged -= OnFeedChanged;

    private void OnFeedChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(e);
}
