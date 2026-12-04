using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Codec.Helpers;

public sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    // Brings the collection to the given order with single removes and inserts, so an item that
    // stays keeps its container (and with it, a list's selection) instead of a Reset rebuilding
    // every one. Never uses Move.
    public void SyncTo(IReadOnlyList<T> target)
    {
        HashSet<T> wanted = new(target);
        for (int index = Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(Items[index]))
                RemoveAt(index);
        }

        for (int index = 0; index < target.Count; index++)
        {
            if (index < Count && EqualityComparer<T>.Default.Equals(Items[index], target[index]))
                continue;

            int current = IndexOf(target[index]);
            if (current >= 0)
                RemoveAt(current);
            Insert(index, target[index]);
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
