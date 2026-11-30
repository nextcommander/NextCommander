using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The rows of the full view's grid: one object for the panel's life whose contents are swapped with a Reset. A new
/// ItemsSource made the DataGrid build its visible rows anew (about 250 ms with every listing, however small the
/// folder); a Reset of the same source keeps them.
/// </summary>
public sealed class RowList : IList, IReadOnlyList<FileItemViewModel>, INotifyCollectionChanged, INotifyPropertyChanged
{
    private static readonly NotifyCollectionChangedEventArgs s_reset = new(NotifyCollectionChangedAction.Reset);
    private static readonly PropertyChangedEventArgs s_count = new(nameof(Count));
    private static readonly PropertyChangedEventArgs s_indexer = new("Item[]");

    private IReadOnlyList<FileItemViewModel> _rows = [];

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Shows other rows (the panel's new list).</summary>
    public void Show(IReadOnlyList<FileItemViewModel> rows)
    {
        _rows = rows;
        CollectionChanged?.Invoke(this, s_reset);
        PropertyChanged?.Invoke(this, s_count);
        PropertyChanged?.Invoke(this, s_indexer);
    }

    public int Count => _rows.Count;

    public FileItemViewModel this[int index] => _rows[index];

    object? IList.this[int index]
    {
        get => _rows[index];
        set => throw new NotSupportedException();
    }

    public bool IsReadOnly => true;

    public bool IsFixedSize => true;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    public IEnumerator<FileItemViewModel> GetEnumerator() => _rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _rows.GetEnumerator();

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public int IndexOf(object? value)
    {
        if (value is not FileItemViewModel row)
        {
            return -1;
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            if (ReferenceEquals(_rows[i], row))
            {
                return i;
            }
        }
        return -1;
    }

    public void CopyTo(Array array, int index)
    {
        foreach (var row in _rows)
        {
            array.SetValue(row, index++);
        }
    }

    int IList.Add(object? value) => throw new NotSupportedException();

    void IList.Clear() => throw new NotSupportedException();

    void IList.Insert(int index, object? value) => throw new NotSupportedException();

    void IList.Remove(object? value) => throw new NotSupportedException();

    void IList.RemoveAt(int index) => throw new NotSupportedException();
}
