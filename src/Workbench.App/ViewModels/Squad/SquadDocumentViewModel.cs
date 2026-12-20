using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Workbench.App.Threading;
using Workbench.Core.Approvals;
using Workbench.Core.SquadContext;

namespace Workbench.App.ViewModels.Squad;

/// <summary>
/// One Squad document on the Squad tab (WB-056, FR-14): read once, the first time it is asked for,
/// and shown as escaped plain-text lines (SEC-10). Every outcome of the provider has its own notice:
/// found (with the cut notice when truncated), absent, refused, stored on the state backend (#54)
/// and linked team (#55).
/// </summary>
/// <remarks>Call members on the UI thread only; the read runs off it and its result is posted back.</remarks>
internal sealed partial class SquadDocumentViewModel : ObservableObject
{
    internal const string ReadingText = "Reading the document…";
    internal const string AbsentText = "This document does not exist.";
    internal const string EmptyText = "This document is empty.";
    internal const string FailedText = "The document could not be read.";
    internal const string RefusedPrefix = "Not shown: ";
    internal const string StoredOnBackendPrefix = "Not shown: this document is kept on the state backend ";

    private readonly Func<CancellationToken, Task<SquadDocumentResult>> _read;
    private readonly IUiDispatcher _ui;
    private readonly CancellationToken _ct;
    private Task? _load;

    public SquadDocumentViewModel(string title, Func<CancellationToken, Task<SquadDocumentResult>> read, IUiDispatcher ui, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(ui);
        Title = title;
        _read = read;
        _ui = ui;
        _ct = ct;
    }

    /// <summary>What the document is, in the app's words (for a member document, with the escaped member name).</summary>
    public string Title { get; }

    /// <summary>Bound to the document's tab: true while the user has it open. The owner reads it to decide when to load.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>The document's lines, escaped; empty until it has been read, and for any outcome other than found.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLines))]
    public partial IReadOnlyList<SquadDocumentLine> Lines { get; private set; } = [];

    /// <summary>True when there are lines to show.</summary>
    public bool HasLines => Lines.Count > 0;

    /// <summary>App text about the document: reading, absent, refused, on the backend, linked, cut. Null when the lines say it all.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>True once a read has been started.</summary>
    public bool IsRequested => _load is not null;

    /// <summary>The read, for tests: it completes once the result has been posted to the UI thread.</summary>
    internal Task Load => _load ?? Task.CompletedTask;

    /// <summary>Starts the read the first time it is called; later calls do nothing.</summary>
    public void EnsureLoaded()
    {
        UiThread.Assert(_ui);
        if (_load is not null)
        {
            return;
        }

        Notice = ReadingText;
        _load = LoadAsync();
    }

    private async Task LoadAsync()
    {
        SquadDocumentResult? result = null;
        IReadOnlyList<SquadDocumentLine> lines = [];
        try
        {
            result = await Task.Run(() => _read(_ct), _ct).ConfigureAwait(false);
            if (result is SquadDocumentResult.Found { Content.Length: > 0 } found)
            {
                lines = SquadText.Lines(found.Content);
            }
        }
        catch (OperationCanceledException) when (_ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            // Fail closed: any other failure shows a plain notice and no text, never a stuck "Reading".
            result = null;
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            Lines = lines;
            Notice = NoticeFor(result);
            done.SetResult();
        });
        await done.Task.ConfigureAwait(false);
    }

    /// <summary>The notice for a result; null when found and shown whole.</summary>
    internal static string? NoticeFor(SquadDocumentResult? result) => result switch
    {
        SquadDocumentResult.Found { Truncated: true } => string.Format(
            CultureInfo.CurrentCulture,
            "Only the first {0:N0} KB of this document is shown.",
            ISquadDocumentProvider.MaxBytes / 1024),
        SquadDocumentResult.Found found => found.Content.Length == 0 ? EmptyText : null,
        SquadDocumentResult.Absent => AbsentText,
        SquadDocumentResult.Refused refused => RefusedPrefix + ApprovalText.MakeVisible(refused.Message),
        SquadDocumentResult.StoredOnBackend stored =>
            StoredOnBackendPrefix + "\u201C" + ApprovalText.MakeVisible(stored.BackendName) + "\u201D, and the copy in the working tree may be stale. "
            + ApprovalText.MakeVisible(stored.Explanation),
        SquadDocumentResult.LinkedTeam linked => ApprovalText.MakeVisible(linked.Explanation),
        _ => FailedText,
    };
}
