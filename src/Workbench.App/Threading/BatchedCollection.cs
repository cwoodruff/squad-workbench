using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace Workbench.App.Threading;

/// <summary>
/// An <see cref="ObservableCollection{T}"/> that can add a run of items with one change
/// notification, so a batch of 500 entries makes one layout pass and not 500 (WB-030).
/// </summary>
internal sealed class BatchedCollection<T> : ObservableCollection<T>
{
    /// <summary>Appends <paramref name="items"/> and raises one <see cref="NotifyCollectionChangedAction.Add"/>.</summary>
    public void AddRange(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return;
        }

        CheckReentrancy();
        var start = Items.Count;
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, items.ToList(), start));
    }

    /// <summary>Removes the first <paramref name="count"/> items and raises one reset.</summary>
    public void TrimStart(int count)
    {
        if (count <= 0)
        {
            return;
        }

        CheckReentrancy();
        count = Math.Min(count, Items.Count);
        ((List<T>)Items).RemoveRange(0, count);

        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
