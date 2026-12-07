using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>
/// A bound list that follows a target list with as few changes as it can: a mark moves one row
/// between the groups, so the list raises one remove or insert and the panel keeps every other
/// container. A whole new list (a new route, the filter switched) is one reset, however long.
/// </summary>
public sealed class RowCollection<T> : ObservableCollection<T> where T : class
{
    private static readonly PropertyChangedEventArgs CountChanged = new(nameof(Count));
    private static readonly PropertyChangedEventArgs IndexerChanged = new("Item[]");
    private static readonly NotifyCollectionChangedEventArgs ResetChanged = new(NotifyCollectionChangedAction.Reset);

    /// <summary>Replaces the content with one Reset.</summary>
    public void ResetTo(IReadOnlyList<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        for (var i = 0; i < items.Count; i++)
            Items.Add(items[i]);
        OnPropertyChanged(CountChanged);
        OnPropertyChanged(IndexerChanged);
        OnCollectionChanged(ResetChanged);
    }

    /// <summary>Makes the content equal to <paramref name="items"/> by removing, moving and inserting only what differs.</summary>
    public void SyncTo(IReadOnlyList<T> items)
    {
        if (Count == 0 || items.Count == 0)
        {
            if (Count != 0 || items.Count != 0)
                ResetTo(items);
            return;
        }

        var keep = new HashSet<T>(items.Count, ReferenceEqualityComparer.Instance);
        for (var i = 0; i < items.Count; i++)
            keep.Add(items[i]);

        for (var i = Count - 1; i >= 0; i--)
            if (!keep.Contains(this[i]))
                RemoveAt(i);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (i < Count && ReferenceEquals(this[i], item))
                continue;

            var from = IndexOf(item, i + 1);
            if (from >= 0)
                Move(from, i);
            else
                Insert(i, item);
        }
    }

    private int IndexOf(T item, int start)
    {
        for (var i = start; i < Count; i++)
            if (ReferenceEquals(this[i], item))
                return i;
        return -1;
    }
}
