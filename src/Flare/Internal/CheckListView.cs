namespace Flare.Internal;

/// <summary>
/// Loaded items, filter text and selection of a <see cref="FlareCheckList{TItem}"/>, and the
/// list it shows. That list is cached: the virtualizer asks for it on every scroll step, and
/// building it means a text match and, with <see cref="SelectedFirst"/>, a selection lookup per
/// item. Every input that changes it drops the cache.
/// </summary>
internal sealed class CheckListView<TItem>
{
    private IEqualityComparer<TItem> _comparer = EqualityComparer<TItem>.Default;
    private Func<TItem, string>? _textSelector;
    private string _filterText = "";
    private bool _filterLocally;
    private bool _selectedFirst;

    private List<TItem> _source = [];
    private List<TItem> _selected = [];
    private HashSet<TItem> _selectedSet = new(EqualityComparer<TItem>.Default);
    private List<TItem>? _filtered;

    /// <summary>Item equality. Its GetHashCode must agree with Equals: the selection is a hash set.</summary>
    public IEqualityComparer<TItem> Comparer
    {
        get => _comparer;
        set
        {
            if (ReferenceEquals(value, _comparer)) return;
            _comparer = value;
            _selectedSet = new HashSet<TItem>(_selected, value);
            _filtered = null;
        }
    }

    /// <summary>The text <see cref="FilterText"/> is matched against.</summary>
    public Func<TItem, string>? TextSelector
    {
        get => _textSelector;
        set
        {
            // A new delegate may close over new state, so only the same instance keeps the cache.
            if (ReferenceEquals(value, _textSelector)) return;
            _textSelector = value;
            _filtered = null;
        }
    }

    /// <summary>
    /// Whether <see cref="FilterText"/> is applied here. False when the loaded items are already
    /// the search result (SearchFunc) and the filter only goes to the server.
    /// </summary>
    public bool FilterLocally
    {
        get => _filterLocally;
        set
        {
            if (value == _filterLocally) return;
            _filterLocally = value;
            _filtered = null;
        }
    }

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (value == _filterText) return;
            _filterText = value;
            _filtered = null;
        }
    }

    /// <summary>Whether selected items are listed before the others.</summary>
    public bool SelectedFirst
    {
        get => _selectedFirst;
        set
        {
            if (value == _selectedFirst) return;
            _selectedFirst = value;
            _filtered = null;
        }
    }

    /// <summary>
    /// Whether a search result also lists the selected items it does not contain. Without a filter
    /// text they are always listed.
    /// </summary>
    public bool KeepSelected { get; set; } = true;

    /// <summary>Whether selected items that are not among the loaded ones are listed right now.</summary>
    public bool ListsMissingSelected => KeepSelected || _filterLocally || _filterText.Length == 0;

    /// <summary>The selected items in selection order. Toggling changes this list in place.</summary>
    public List<TItem> Selected => _selected;

    /// <summary>The items to show: filtered and, with <see cref="SelectedFirst"/>, selected ones first.</summary>
    public IReadOnlyList<TItem> Filtered => _filtered ??= BuildFiltered();

    public bool IsSelected(TItem item) => _selectedSet.Contains(item);

    public bool SelectionEquals(IEnumerable<TItem> values) => values.SequenceEqual(_selected, _comparer);

    /// <summary>Replaces the selection with a new list, so a list handed out before stays as it was.</summary>
    public void SetSelection(IEnumerable<TItem> values)
    {
        _selected = values.ToList();
        _selectedSet = new HashSet<TItem>(_selected, _comparer);
        if (_selectedFirst) _filtered = null;
    }

    /// <summary>
    /// Selects or deselects <paramref name="item"/>. Returns false when it cannot be selected
    /// because <paramref name="maxItems"/> (0 = unlimited) items are selected already.
    /// </summary>
    public bool Toggle(TItem item, int maxItems)
    {
        var index = _selectedSet.Contains(item) ? _selected.FindIndex(v => _comparer.Equals(v, item)) : -1;

        if (index >= 0)
        {
            _selected.RemoveAt(index);

            // The bound values may hold an item twice; it stays selected while one is left.
            if (_selected.FindIndex(v => _comparer.Equals(v, item)) < 0)
                _selectedSet.Remove(item);
        }
        else
        {
            if (maxItems > 0 && _selected.Count >= maxItems) return false;
            _selected.Add(item);
            _selectedSet.Add(item);
        }

        if (_selectedFirst) _filtered = null;
        return true;
    }

    /// <summary>Sets the loaded items: <c>Items</c>, or the result of <c>SearchFunc</c>.</summary>
    public void SetSource(IEnumerable<TItem> items)
    {
        _source = items.ToList();
        _filtered = null;
    }

    /// <summary>
    /// Puts selected items that are not among the loaded items in front of them, so every
    /// selected item can be seen and deselected. Does nothing unless <see cref="ListsMissingSelected"/>.
    /// </summary>
    public void PatchMissingSelected()
    {
        if (_selected.Count == 0 || !ListsMissingSelected) return;

        var loaded = new HashSet<TItem>(_source, _comparer);
        var missing = _selected.Where(v => !loaded.Contains(v)).ToList();
        if (missing.Count == 0) return;

        _source.InsertRange(0, missing);
        _filtered = null;
    }

    private List<TItem> BuildFiltered()
    {
        var items = _source;

        if (_filterLocally && _filterText.Length > 0 && _textSelector is { } selector)
        {
            var text = _filterText;
            items = items.Where(i => selector(i).Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (!_selectedFirst) return items;

        var result = new List<TItem>(items.Count);
        var unselected = new List<TItem>();
        foreach (var item in items)
            (_selectedSet.Contains(item) ? result : unselected).Add(item);
        result.AddRange(unselected);
        return result;
    }
}
