using Flare.Internal;
using Xunit;

namespace Flare.Tests;

public class CheckListViewTests
{
    private static readonly string[] Services = ["api-gateway", "auth-service", "billing", "cdn", "search-api"];

    private static CheckListView<string> View(bool selectedFirst = false, Func<string, string>? textSelector = null)
    {
        var view = new CheckListView<string>
        {
            TextSelector = textSelector ?? (s => s),
            FilterLocally = true,
            SelectedFirst = selectedFirst,
        };
        view.SetSource(Services);
        return view;
    }

    // ── Filtering ────────────────────────────────────────────────────

    [Fact]
    public void Without_filter_all_items_are_listed() =>
        Assert.Equal(Services, View().Filtered);

    [Fact]
    public void Filter_matches_anywhere_and_ignores_case()
    {
        var view = View();
        view.FilterText = "API";
        Assert.Equal(["api-gateway", "search-api"], view.Filtered);
    }

    [Fact]
    public void Filter_is_left_to_the_server_when_not_filtering_locally()
    {
        var view = View();
        view.FilterLocally = false;
        view.FilterText = "api";
        Assert.Equal(Services, view.Filtered);
    }

    [Fact]
    public void Selected_first_keeps_the_order_within_both_groups()
    {
        var view = View(selectedFirst: true);
        view.SetSelection(["search-api", "auth-service"]);
        Assert.Equal(["auth-service", "search-api", "api-gateway", "billing", "cdn"], view.Filtered);
    }

    [Fact]
    public void Selected_first_applies_to_the_filtered_items()
    {
        var view = View(selectedFirst: true);
        view.SetSelection(["search-api", "billing"]);
        view.FilterText = "api";
        Assert.Equal(["search-api", "api-gateway"], view.Filtered);
    }

    // ── Caching ──────────────────────────────────────────────────────

    [Fact]
    public void The_list_is_built_once_however_often_it_is_read()
    {
        var calls = 0;
        var view = View(textSelector: s => { calls++; return s; });
        view.FilterText = "a";

        _ = view.Filtered;
        _ = view.Filtered;
        _ = view.Filtered;

        Assert.Equal(Services.Length, calls);
    }

    [Fact]
    public void A_new_filter_text_rebuilds_the_list()
    {
        var view = View();
        view.FilterText = "api";
        _ = view.Filtered;
        view.FilterText = "cdn";
        Assert.Equal(["cdn"], view.Filtered);
    }

    [Fact]
    public void Setting_the_same_inputs_again_keeps_the_cached_list()
    {
        Func<string, string> selector = s => s;
        var view = View(selectedFirst: true, textSelector: selector);
        view.FilterText = "a";
        var before = view.Filtered;

        view.FilterText = "a";
        view.TextSelector = selector;
        view.SelectedFirst = true;
        view.FilterLocally = true;
        view.Comparer = EqualityComparer<string>.Default;

        Assert.Same(before, view.Filtered);
    }

    [Fact]
    public void A_new_text_selector_rebuilds_the_list()
    {
        var view = View();
        view.FilterText = "API";
        _ = view.Filtered;
        view.TextSelector = s => s.ToUpperInvariant().Replace("API", "");
        Assert.Empty(view.Filtered);
    }

    [Fact]
    public void Toggling_reorders_the_list_with_selected_first()
    {
        var view = View(selectedFirst: true);
        _ = view.Filtered;
        view.Toggle("cdn", maxItems: 0);
        Assert.Equal("cdn", view.Filtered[0]);
    }

    [Fact]
    public void Toggling_keeps_the_cached_list_without_selected_first()
    {
        var view = View();
        var before = view.Filtered;
        view.Toggle("cdn", maxItems: 0);
        Assert.Same(before, view.Filtered);
    }

    [Fact]
    public void New_items_rebuild_the_list()
    {
        var view = View();
        _ = view.Filtered;
        view.SetSource(["x", "y"]);
        Assert.Equal(["x", "y"], view.Filtered);
    }

    // ── Selection ────────────────────────────────────────────────────

    [Fact]
    public void Toggle_selects_and_deselects_in_selection_order()
    {
        var view = View();
        view.Toggle("cdn", maxItems: 0);
        view.Toggle("api-gateway", maxItems: 0);
        view.Toggle("billing", maxItems: 0);
        view.Toggle("cdn", maxItems: 0);

        Assert.Equal(["api-gateway", "billing"], view.Selected);
        Assert.True(view.IsSelected("billing"));
        Assert.False(view.IsSelected("cdn"));
    }

    [Fact]
    public void Toggle_stops_at_the_limit_but_deselecting_still_works()
    {
        var view = View();
        Assert.True(view.Toggle("cdn", maxItems: 2));
        Assert.True(view.Toggle("billing", maxItems: 2));
        Assert.False(view.Toggle("search-api", maxItems: 2));
        Assert.True(view.Toggle("cdn", maxItems: 2));

        Assert.Equal(["billing"], view.Selected);
    }

    [Fact]
    public void Selection_uses_the_comparer()
    {
        var view = View();
        view.Comparer = StringComparer.OrdinalIgnoreCase;
        view.SetSelection(["CDN"]);

        Assert.True(view.IsSelected("cdn"));
        Assert.True(view.SelectionEquals(["cdn"]));
    }

    [Fact]
    public void A_new_comparer_applies_to_the_existing_selection()
    {
        var view = View();
        view.SetSelection(["CDN"]);
        Assert.False(view.IsSelected("cdn"));

        view.Comparer = StringComparer.OrdinalIgnoreCase;
        Assert.True(view.IsSelected("cdn"));
    }

    [Fact]
    public void An_item_held_twice_stays_selected_until_both_are_removed()
    {
        var view = View();
        view.SetSelection(["cdn", "cdn"]);

        view.Toggle("cdn", maxItems: 0);
        Assert.True(view.IsSelected("cdn"));

        view.Toggle("cdn", maxItems: 0);
        Assert.False(view.IsSelected("cdn"));
        Assert.Empty(view.Selected);
    }

    [Fact]
    public void A_new_selection_does_not_change_a_list_handed_out_before()
    {
        var view = View();
        view.Toggle("cdn", maxItems: 0);
        var handedOut = view.Selected.AsReadOnly();

        view.SetSelection(["billing"]);

        Assert.Equal(["cdn"], handedOut);
        Assert.Equal(["billing"], view.Selected);
    }

    [Fact]
    public void Selected_items_missing_from_the_items_are_put_in_front()
    {
        var view = View();
        view.SetSelection(["legacy", "cdn", "retired"]);
        _ = view.Filtered;

        view.PatchMissingSelected();

        Assert.Equal(["legacy", "retired", .. Services], view.Filtered);
    }

    [Theory]
    [InlineData(true, "c", false, true)]
    [InlineData(false, "c", false, false)]
    [InlineData(false, "", false, true)]
    [InlineData(false, "legacy", true, true)]
    public void Missing_selected_items_leave_only_a_search_result(bool keep, string filter, bool local, bool listed)
    {
        var view = View();
        view.KeepSelected = keep;
        view.FilterLocally = local;
        view.FilterText = filter;
        view.SetSelection(["legacy"]);

        view.PatchMissingSelected();

        Assert.Equal(listed, view.Filtered.Contains("legacy"));
        Assert.True(view.IsSelected("legacy"));
    }
}
