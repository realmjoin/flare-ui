using Xunit;

namespace Flare.Tests;

public class FlareProviderRenderTests
{
    [Fact]
    public async Task Toasts_render_without_rerendering_the_content_inside_the_provider()
    {
        await using var host = new FlareTestHost();
        await host.RenderAsync<ProviderHost>();
        Assert.Equal(1, host.Log.Count(nameof(ContentProbe)));

        await host.Dispatch(async () =>
        {
            await host.Flare.ToastAsync("first toast");
            await host.Flare.ToastAsync("second toast");
        });

        var html = await host.HtmlAsync();
        Assert.Contains("app content", html);
        Assert.Contains("first toast", html);
        Assert.Contains("second toast", html);
        Assert.Equal(1, host.Log.Count(nameof(ContentProbe)));
    }

    [Fact]
    public async Task Loading_indicators_do_not_rerender_the_content_inside_the_provider()
    {
        await using var host = new FlareTestHost();
        await host.RenderAsync<ProviderHost>();

        await host.Dispatch(() =>
        {
            host.Flare.StartLoadingBar(delayMs: 0);
            var toast = host.Flare.StartLoadingToast("uploading", delayMs: 0);
            for (var i = 1; i <= 10; i++)
                toast.Update(progress: i * 10);
        });

        var html = await host.HtmlAsync();
        Assert.Contains("uploading", html);
        Assert.Contains("role=\"progressbar\"", html);
        Assert.Equal(1, host.Log.Count(nameof(ContentProbe)));
    }

    [Fact]
    public async Task Flare_events_do_not_hand_an_open_modal_its_parameters_again()
    {
        await using var host = new FlareTestHost();
        await host.RenderAsync<ProviderHost>();

        await host.Dispatch(() =>
        {
            _ = host.Flare.ModalAsync<ModalBodyProbe>(new ModalOptions
            {
                Parameters = new() { [nameof(ModalBodyProbe.Model)] = new object() },
            });
        });
        Assert.Contains("modal body", await host.HtmlAsync());
        Assert.Equal(1, host.Log.Count(nameof(ModalBodyProbe)));

        await host.Dispatch(async () =>
        {
            await host.Flare.ToastAsync("saved");
            host.Flare.StartLoadingBar(delayMs: 0);
            var toast = host.Flare.StartLoadingToast("uploading", delayMs: 0);
            for (var i = 1; i <= 10; i++)
                toast.Update(progress: i * 10);
        });

        Assert.Contains("modal body", await host.HtmlAsync());
        Assert.Equal(1, host.Log.Count(nameof(ModalBodyProbe)));
    }

    [Fact]
    public async Task A_new_modal_replaces_the_open_one()
    {
        await using var host = new FlareTestHost();
        await host.RenderAsync<ProviderHost>();

        Task<ModalResult>? first = null;
        await host.Dispatch(() => { first = host.Flare.ModalAsync<ModalBodyProbe>(new ModalOptions { Title = "First" }); });
        await host.Dispatch(() => { _ = host.Flare.ModalAsync<ModalBodyProbe>(new ModalOptions { Title = "Second" }); });

        var html = await host.HtmlAsync();
        Assert.DoesNotContain("First", html);
        Assert.Contains("Second", html);
        Assert.False((await first!).Confirmed);
        Assert.Equal(2, host.Log.Count(nameof(ModalBodyProbe)));
    }

    [Fact]
    public async Task A_confirm_stays_open_while_toasts_come_and_go()
    {
        await using var host = new FlareTestHost();
        await host.RenderAsync<ProviderHost>();

        Task<bool>? confirm = null;
        await host.Dispatch(() => { confirm = host.Flare.ConfirmAsync("Delete it?", "This cannot be undone."); });
        await host.Dispatch(async () => await host.Flare.ToastAsync("unrelated"));

        var html = await host.HtmlAsync();
        Assert.Contains("Delete it?", html);
        Assert.Contains("unrelated", html);
        Assert.False(confirm!.IsCompleted);
    }

    [Fact]
    public async Task Navigation_closes_the_open_modal()
    {
        await using var host = new FlareTestHost();
        await host.RenderAsync<ProviderHost>();

        Task<ModalResult>? modal = null;
        await host.Dispatch(() => { modal = host.Flare.ModalAsync<ModalBodyProbe>(); });
        await host.Dispatch(() => host.Navigation.NavigateTo("/elsewhere"));

        Assert.False((await modal!).Confirmed);
        Assert.DoesNotContain("modal body", await host.HtmlAsync());
    }
}
