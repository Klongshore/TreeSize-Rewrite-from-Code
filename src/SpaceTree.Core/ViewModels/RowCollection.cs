using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// The visible rows. Besides the usual one-notification-per-row changes it can insert or remove a block of rows with a single
/// Reset notification, which a grid handles far faster than thousands of single-row notifications (WPF collection views reject
/// multi-item Add/Remove notifications, so Reset is the batched form).
/// </summary>
public sealed class RowCollection : ObservableCollection<RowViewModel>
{
    /// <summary>Blocks of at least this many rows are changed with one Reset notification; smaller ones keep per-row notifications.</summary>
    public const int BatchThreshold = 256;

    /// <summary>Inserts <paramref name="rows"/> at <paramref name="index"/>, in order.</summary>
    /// <returns>True when a single Reset was raised, which clears a grid's selection: the caller restores it.</returns>
    public bool InsertRange(int index, IReadOnlyList<RowViewModel> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count < BatchThreshold)
        {
            foreach (var row in rows)
            {
                Insert(index++, row);
            }

            return false;
        }

        CheckReentrancy();
        ((List<RowViewModel>)Items).InsertRange(index, rows);
        RaiseReset();
        return true;
    }

    /// <summary>Removes <paramref name="count"/> rows starting at <paramref name="index"/>.</summary>
    /// <returns>True when a single Reset was raised, which clears a grid's selection: the caller restores it.</returns>
    public bool RemoveRange(int index, int count)
    {
        if (count < BatchThreshold)
        {
            for (var i = index + count - 1; i >= index; i--)
            {
                RemoveAt(i);
            }

            return false;
        }

        CheckReentrancy();
        ((List<RowViewModel>)Items).RemoveRange(index, count);
        RaiseReset();
        return true;
    }

    private void RaiseReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
