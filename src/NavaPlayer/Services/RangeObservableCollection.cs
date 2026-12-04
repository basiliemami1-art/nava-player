using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace NavaPlayer.Services;

public sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceWith(IEnumerable<T> entries)
    {
        var snapshot = entries.ToList();
        CheckReentrancy(); Items.Clear(); foreach (var entry in snapshot) Items.Add(entry);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
