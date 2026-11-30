using System.Linq.Expressions;
using Flare.Internal;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace Flare;

/// <summary>
/// A multi-select tagging control with typeahead search. Users can search and select multiple
/// items that appear as removable tags.
/// </summary>
/// <typeparam name="TItem">The type of items to search and select.</typeparam>
public partial class FlareTagBox<TItem> : ComponentBase, IAsyncDisposable
{
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private Flare.Internal.FlareLocaleProvider Locale { get; set; } = default!;

    /// <summary>The currently selected items.</summary>
    [Parameter] public IReadOnlyList<TItem> Values { get; set; } = [];

    /// <summary>Fires when the selected items change.</summary>
    [Parameter] public EventCallback<IReadOnlyList<TItem>> ValuesChanged { get; set; }

    /// <summary>
    /// Expression identifying the bound values. Used for <see cref="EditForm"/> integration
    /// (validation CSS classes and field change notifications).
    /// </summary>
    [Parameter] public Expression<Func<IReadOnlyList<TItem>>>? ValuesExpression { get; set; }

    [CascadingParameter] private EditContext? EditContext { get; set; }

    /// <summary>
    /// Async function that returns matching items for the given search text.
    /// Either this or <see cref="Items"/> must be provided.
    /// </summary>
    [Parameter] public Func<string, CancellationToken, Task<IEnumerable<TItem>>>? SearchFunc { get; set; }

    /// <summary>
    /// Static list of items to filter client-side. Uses <see cref="TextSelector"/> for matching.
    /// </summary>
    [Parameter] public IEnumerable<TItem>? Items { get; set; }

    /// <summary>
    /// Extracts display text from an item. Required.
    /// </summary>
    [Parameter, EditorRequired] public Func<TItem, string> TextSelector { get; set; } = default!;

    /// <summary>
    /// Determines equality between items. Defaults to <see cref="EqualityComparer{T}.Default"/>.
    /// Used to prevent duplicate selections and filter already-selected items from results.
    /// </summary>
    [Parameter] public IEqualityComparer<TItem>? Comparer { get; set; }

    /// <summary>Custom template for rendering each dropdown item.</summary>
    [Parameter] public RenderFragment<TItem>? ItemTemplate { get; set; }

    /// <summary>Custom template for rendering each selected tag.</summary>
    [Parameter] public RenderFragment<TItem>? TagTemplate { get; set; }

    /// <summary>Placeholder text shown when no tags are selected.</summary>
    [Parameter] public string? Placeholder { get; set; }

    /// <summary>Text shown while searching. Defaults to "Searching…".</summary>
    [Parameter] public string? LoadingText { get; set; }

    /// <summary>Text shown when no results match. Defaults to "No results found".</summary>
    [Parameter] public string? NotFoundText { get; set; }

    /// <summary>Debounce delay in milliseconds before triggering a search. Defaults to 300.</summary>
    [Parameter] public int DebounceMs { get; set; } = 300;

    /// <summary>Minimum characters before a search is triggered. Defaults to 1.</summary>
    [Parameter] public int MinLength { get; set; } = 1;

    /// <summary>Maximum number of tags that can be selected. 0 = unlimited. Defaults to 0.</summary>
    [Parameter] public int MaxTags { get; set; }

    /// <summary>
    /// Factory that creates a new <typeparamref name="TItem"/> from free text.
    /// When set, pressing Enter or comma adds a custom tag even if it doesn't appear in search results.
    /// When <c>null</c> (default), Enter or comma selects the first matching result.
    /// </summary>
    [Parameter] public Func<string, TItem>? CreateItem { get; set; }

    /// <summary>Whether the control is disabled.</summary>
    [Parameter] public bool Disabled { get; set; }

    /// <summary>Additional CSS class(es) applied to the root container element.</summary>
    [Parameter] public string? Class { get; set; }

    /// <summary>When true, all built-in CSS classes are omitted.</summary>
    [Parameter] public bool Headless { get; set; }

    /// <summary>Additional HTML attributes splatted onto the root element.</summary>
    [Parameter(CaptureUnmatchedValues = true)] public Dictionary<string, object>? InputAttributes { get; set; }

    private ElementReference _root;
    private ElementReference _input;
    private IJSObjectReference? _module;
    private DotNetObjectReference<FlareTagBox<TItem>>? _dotnetRef;
    private string? _jsId;

    private List<TItem> _values = [];
    private string _text = "";
    private List<TItem> _items = [];
    private int _highlightedIndex = -1;
    private bool _isOpen;
    private bool _loading;
    private bool _searched;
    private bool _disposed;
    private CancellationTokenSource? _searchCts;

    private readonly string _listboxId = $"flare-tb-list-{Guid.NewGuid():N}";
    private FieldIdentifier? _fieldIdentifier;

    private IEqualityComparer<TItem> ItemComparer => Comparer ?? EqualityComparer<TItem>.Default;

    private bool IsDisabled => Disabled || (MaxTags > 0 && _values.Count >= MaxTags);

    protected override void OnParametersSet()
    {
        if (!Values.SequenceEqual(_values, ItemComparer))
            _values = Values.ToList();

        _fieldIdentifier = EditContext is not null && ValuesExpression is not null
            ? FieldIdentifier.Create(ValuesExpression)
            : null;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !_disposed)
        {
            try
            {
                _module = await JS.GetFlareTypeaheadModuleAsync();
                _dotnetRef = DotNetObjectReference.Create(this);
                _jsId = await _module.InvokeAsync<string?>("init", _dotnetRef, _root);
            }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
        }
    }

    private async Task HandleInput(ChangeEventArgs e)
    {
        _text = e.Value?.ToString() ?? "";
        _highlightedIndex = -1;

        if (_text.Length < MinLength)
        {
            _isOpen = false;
            _items = [];
            _searched = false;
            return;
        }

        _isOpen = true;
        await SearchAsync(_text);
    }

    private async Task SearchAsync(string query)
    {
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;

        try
        {
            // Only debounce for async SearchFunc; sync Items filtering is instant
            if (DebounceMs > 0 && SearchFunc is not null)
            {
                _loading = false;
                _searched = false;
                await Task.Delay(DebounceMs, token);
            }

            IEnumerable<TItem> results;

            if (SearchFunc is not null)
            {
                _loading = true;
                StateHasChanged();
                results = await SearchFunc(query, token);
            }
            else if (Items is not null)
            {
                var q = query.ToLowerInvariant();
                results = Items.Where(item => GetText(item).Contains(q, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                results = [];
            }

            if (token.IsCancellationRequested) return;

            // Filter out already-selected items
            var comparer = ItemComparer;
            _items = results.Where(r => !_values.Any(v => comparer.Equals(v, r))).ToList();
            _searched = true;
            _loading = false;
            _highlightedIndex = -1;
            StateHasChanged();
        }
        catch (TaskCanceledException) { }
        catch
        {
            _items = [];
            _loading = false;
            _searched = true;
            StateHasChanged();
        }
    }

    private async Task HandleKeyDown(KeyboardEventArgs e)
    {
        switch (e.Key)
        {
            case "ArrowDown":
                if (!_isOpen && _text.Length >= MinLength)
                {
                    _isOpen = true;
                    await SearchAsync(_text);
                }
                else if (_items.Count > 0)
                {
                    _highlightedIndex = (_highlightedIndex + 1) % _items.Count;
                    ScrollToHighlighted();
                }
                break;

            case "ArrowUp":
                if (_items.Count > 0)
                {
                    _highlightedIndex = _highlightedIndex <= 0 ? _items.Count - 1 : _highlightedIndex - 1;
                    ScrollToHighlighted();
                }
                break;

            case "Enter":
            case ",":
                await CommitCurrentInput();
                break;

            case "Escape":
                CloseDropdown();
                break;

            case "Backspace":
                if (string.IsNullOrEmpty(_text) && _values.Count > 0)
                {
                    await RemoveTag(_values[^1]);
                }
                break;

            case "Tab":
                if (_highlightedIndex >= 0 && _highlightedIndex < _items.Count)
                {
                    await SelectItem(_items[_highlightedIndex]);
                }
                else
                {
                    CloseDropdown();
                }
                break;
        }
    }

    private async Task CommitCurrentInput()
    {
        // Results are only selectable while the dropdown shows them — after
        // Escape the list is stale and invisible.
        if (_isOpen)
        {
            // If an item is highlighted, select it
            if (_highlightedIndex >= 0 && _highlightedIndex < _items.Count)
            {
                await SelectItem(_items[_highlightedIndex]);
                return;
            }

            // If there are search results, select the first one
            if (_items.Count > 0)
            {
                await SelectItem(_items[0]);
                return;
            }
        }

        // If CreateItem is provided and there's text, create a custom tag
        if (CreateItem is not null && !string.IsNullOrWhiteSpace(_text))
        {
            var trimmed = _text.Trim();
            var newItem = CreateItem(trimmed);

            // Skip duplicates
            var comparer = ItemComparer;
            if (_values.Any(v => comparer.Equals(v, newItem)))
            {
                CloseDropdown();
                await ClearInputAsync();
                return;
            }

            await SelectItem(newItem);
        }
    }

    private void OpenIfSearchable()
    {
        if (_text.Length >= MinLength && !_isOpen)
        {
            _isOpen = true;
            _ = SearchAsync(_text);
        }
    }

    private void HandleBlur()
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(150);
            if (!_disposed)
                await InvokeAsync(DropUnfinishedTextAsync);
        });
    }

    // Unfinished text is dropped when focus leaves the box. The input is not bound to _text
    // (see setText in flare-typeahead.js), so it has to be cleared too: otherwise it keeps
    // showing the old text while Backspace, seeing no text, removes the last tag.
    private async Task DropUnfinishedTextAsync()
    {
        if (_disposed) return;

        if (_module is not null)
        {
            try
            {
                // "focused": focus came straight back (e.g. a click on the box), keep everything.
                // "window": only the window lost focus, keep the text for the user's return.
                var outcome = await _module.InvokeAsync<string>("dropUnfinishedText", _root);
                if (outcome == "focused") return;
                if (outcome == "cleared") _text = "";
            }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
        }

        CloseDropdown();
        StateHasChanged();
    }

    // Clears _text together with the input, which is not bound to it.
    private async Task ClearInputAsync()
    {
        _text = "";

        try
        {
            if (_module is not null)
                await _module.InvokeVoidAsync("setText", _root, "");
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
    }

    private async Task HandleTagKeyDown(KeyboardEventArgs e, TItem item)
    {
        if (Disabled) return;

        // The tag is a button whose action is "remove": Enter and Space activate it,
        // Delete and Backspace are kept as the familiar shortcuts.
        if (e.Key is "Delete" or "Backspace" or "Enter" or " ")
        {
            await RemoveTag(item);
            // The focused tag is gone from the DOM — move focus to the input instead of losing it.
            FocusInput();
        }
    }

    private async Task SelectItem(TItem item)
    {
        _values.Add(item);
        _text = "";

        // Remove the selected item from the visible list so the dropdown
        // stays open with the remaining options.
        var comparer = ItemComparer;
        var removedIndex = _items.FindIndex(r => comparer.Equals(r, item));
        _items = _items.Where(r => !comparer.Equals(r, item)).ToList();
        _highlightedIndex = _items.Count == 0 ? -1 : Math.Min(removedIndex, _items.Count - 1);

        if (_items.Count == 0)
            CloseDropdown();

        await NotifyChanged();

        try
        {
            if (_module is not null)
            {
                await _module.InvokeVoidAsync("setText", _root, "");
                await _module.InvokeVoidAsync("focusInput", _root);
            }
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
    }

    private async Task RemoveTag(TItem item)
    {
        var comparer = ItemComparer;
        var idx = _values.FindIndex(v => comparer.Equals(v, item));
        if (idx >= 0)
        {
            _values.RemoveAt(idx);
            await NotifyChanged();
        }
    }

    private async Task NotifyChanged()
    {
        await ValuesChanged.InvokeAsync(_values.AsReadOnly());
        if (_fieldIdentifier is { } fi)
            EditContext!.NotifyFieldChanged(fi);
    }

    private void FocusInput()
    {
        if (_module is null || Disabled) return;
        _ = Task.Run(async () =>
        {
            try { await _module.InvokeVoidAsync("focusInput", _root); }
            catch { }
        });
    }

    private void CloseDropdown()
    {
        _isOpen = false;
        _highlightedIndex = -1;
    }

    private void ScrollToHighlighted()
    {
        if (_module is null || _highlightedIndex < 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(10);
                var selector = $"#{OptionId(_highlightedIndex)}";
                await using var el = await JS.InvokeAsync<IJSObjectReference?>("document.querySelector", selector);
                if (el is not null)
                    await _module.InvokeVoidAsync("scrollIntoView", el);
            }
            catch { }
        });
    }

    [JSInvokable]
    public void OnClickOutside()
    {
        // Only closes the dropdown. Unfinished text is dropped on blur, which follows a click
        // outside; clearing just _text here left the input showing it (Backspace then removed
        // the last tag), and Escape, which also lands here, should keep the text anyway.
        InvokeAsync(() =>
        {
            if (!_isOpen) return;
            CloseDropdown();
            StateHasChanged();
        });
    }

    // Splits the localized "Press Enter to create {0}" text around its placeholder so the
    // typed value can be rendered emphasised in between.
    private (string Before, string After) CreateHint()
    {
        var format = Locale.Ui("createFormat");
        var i = format.IndexOf("{0}", StringComparison.Ordinal);
        return i < 0 ? (format + " ", "") : (format[..i], format[(i + 3)..]);
    }

    private string GetText(TItem item) => TextSelector(item);

    private string? CurrentPlaceholder() =>
        _values.Count == 0 ? Placeholder : null;

    private string? ActiveDescendant() =>
        _highlightedIndex >= 0 ? OptionId(_highlightedIndex) : null;

    private string OptionId(int index) => $"{_listboxId}-opt-{index}";

    private string? RootClass()
    {
        var validation = _fieldIdentifier is { } fi ? EditContext!.FieldCssClass(fi) : null;

        if (Headless)
            return Join(Class, validation);

        var root = Disabled ? "flare-tagbox flare-tagbox-disabled" : "flare-tagbox";
        return Join(root, Class, validation);

        static string? Join(params string?[] parts)
        {
            var result = string.Join(' ', parts.Where(p => !string.IsNullOrEmpty(p)));
            return result.Length > 0 ? result : null;
        }
    }
    private string? InputClass() => Headless ? null : "flare-tagbox-input";
    private string? ListboxClass() => Headless ? null : "flare-tagbox-dropdown";

    private string? OptionClass(int index) => Headless ? null :
        index == _highlightedIndex ? "flare-tagbox-option flare-tagbox-option-active" : "flare-tagbox-option";

    private Dictionary<string, object>? Attributes
    {
        get
        {
            if (InputAttributes is null) return null;
            var attrs = new Dictionary<string, object>(InputAttributes);
            attrs.Remove("class");
            attrs.Remove("disabled");
            attrs.Remove("placeholder");
            return attrs.Count > 0 ? attrs : null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _searchCts?.Cancel();
        _searchCts?.Dispose();

        if (_module is not null && _jsId is not null)
        {
            try { await _module.InvokeVoidAsync("dispose", _jsId); }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
        }

        _dotnetRef?.Dispose();
    }
}
