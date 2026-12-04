using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Codec.Helpers;

public sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    /// <summary>Most single removes and inserts SyncTo applies in place before it resets instead.</summary>
    internal const int MaxInPlaceChanges = 8;

    // Brings the collection to the given order with single removes and inserts, so an item that
    // stays keeps its container (and with it, a list's selection) instead of a Reset rebuilding
    // every one. A large diff falls back to ReplaceAll (one Reset). Never uses Move.
    // The change list is worked out on a plain copy first and abandoned once it passes the limit,
    // so the cost stays O(n) however different the target is.
    public void SyncTo(IReadOnlyList<T> target)
    {
        List<T> working = new(Items);
        List<(bool Insert, int Index, T Item)> changes = new();
        HashSet<T> wanted = new(target);

        for (int index = working.Count - 1; index >= 0; index--)
        {
            if (wanted.Contains(working[index]))
                continue;

            if (changes.Count >= MaxInPlaceChanges)
            {
                ReplaceAll(target);
                return;
            }

            changes.Add((false, index, working[index]));
            working.RemoveAt(index);
        }

        EqualityComparer<T> comparer = EqualityComparer<T>.Default;
        for (int index = 0; index < target.Count; index++)
        {
            if (index < working.Count && comparer.Equals(working[index], target[index]))
                continue;

            int current = working.IndexOf(target[index]);
            int needed = current >= 0 ? 2 : 1;
            if (changes.Count + needed > MaxInPlaceChanges)
            {
                ReplaceAll(target);
                return;
            }

            if (current >= 0)
            {
                changes.Add((false, current, working[current]));
                working.RemoveAt(current);
            }

            changes.Add((true, index, target[index]));
            working.Insert(index, target[index]);
        }

        foreach ((bool insert, int index, T item) in changes)
        {
            if (insert)
                Insert(index, item);
            else
                RemoveAt(index);
        }
    }

    public void ReplaceAll(IEnumerable<T> items)
    {
        IReadOnlyList<T> replacement = items as IReadOnlyList<T> ?? new List<T>(items);
        if (Items.Count == replacement.Count)
        {
            bool unchanged = true;
            for (int index = 0; index < replacement.Count; index++)
            {
                if (!EqualityComparer<T>.Default.Equals(Items[index], replacement[index]))
                {
                    unchanged = false;
                    break;
                }
            }

            if (unchanged)
                return;
        }

        Items.Clear();
        foreach (T item in replacement)
            Items.Add(item);

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
