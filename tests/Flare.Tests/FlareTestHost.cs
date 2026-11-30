using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

namespace Flare.Tests;

/// <summary>
/// Renders components with the framework's <see cref="HtmlRenderer"/>, without a browser. That
/// is enough to count renders and parameter updates; OnAfterRender and JS interop do not run.
/// </summary>
internal sealed class FlareTestHost : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;
    private HtmlRootComponent _root;

    public FlareTestHost()
    {
        var services = new ServiceCollection();
        services.AddFlare();
        services.AddSingleton<IJSRuntime, NoJSRuntime>();
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton<RenderLog>();

        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateAsyncScope();
        Renderer = new HtmlRenderer(_scope.ServiceProvider, NullLoggerFactory.Instance);
    }

    public HtmlRenderer Renderer { get; }

    public IFlareService Flare => _scope.ServiceProvider.GetRequiredService<IFlareService>();

    public RenderLog Log => _scope.ServiceProvider.GetRequiredService<RenderLog>();

    public NavigationManager Navigation => _scope.ServiceProvider.GetRequiredService<NavigationManager>();

    public Task RenderAsync<TComponent>() where TComponent : IComponent =>
        Renderer.Dispatcher.InvokeAsync(async () =>
        {
            _root = await Renderer.RenderComponentAsync<TComponent>();
            await _root.QuiescenceTask;
        });

    /// <summary>Runs on the renderer's dispatcher, so the renders it causes have happened when it returns.</summary>
    public Task Dispatch(Action action) => Renderer.Dispatcher.InvokeAsync(action);

    /// <inheritdoc cref="Dispatch(Action)"/>
    public Task Dispatch(Func<Task> action) => Renderer.Dispatcher.InvokeAsync(action);

    public Task<string> HtmlAsync() => Renderer.Dispatcher.InvokeAsync(() => _root.ToHtmlString());

    public async ValueTask DisposeAsync()
    {
        await Renderer.DisposeAsync();
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
    }

    private sealed class NoJSRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            throw new JSException("No JavaScript in tests.");

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            throw new JSException("No JavaScript in tests.");
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
            Uri = ToAbsoluteUri(uri).ToString();
            NotifyLocationChanged(isInterceptedLink: false);
        }
    }
}

/// <summary>Counts what probe components report. Only used from the renderer's dispatcher.</summary>
internal sealed class RenderLog
{
    private readonly Dictionary<string, int> _counts = [];

    public void Hit(string name) => _counts[name] = Count(name) + 1;

    public int Count(string name) => _counts.GetValueOrDefault(name);
}

/// <summary>Application content inside the provider. Counts its renders.</summary>
internal sealed class ContentProbe : ComponentBase
{
    [Inject] public RenderLog Log { get; set; } = default!;

    [Parameter] public RenderFragment? ChildContent { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        Log.Hit(nameof(ContentProbe));
        builder.AddContent(0, ChildContent);
    }
}

/// <summary>A modal body with both ways a modal gets parameters. Counts OnParametersSet.</summary>
internal sealed class ModalBodyProbe : ComponentBase
{
    [Inject] public RenderLog Log { get; set; } = default!;

    [CascadingParameter] public ModalContext? Modal { get; set; }

    [Parameter] public object? Model { get; set; }

    protected override void OnParametersSet() => Log.Hit(nameof(ModalBodyProbe));

    protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, "modal body");
}

/// <summary><c>&lt;FlareProvider&gt;&lt;ContentProbe&gt;app content&lt;/ContentProbe&gt;&lt;/FlareProvider&gt;</c></summary>
internal sealed class ProviderHost : ComponentBase
{
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenComponent<FlareProvider>(0);
        builder.AddComponentParameter(1, nameof(FlareProvider.ChildContent), (RenderFragment)(content =>
        {
            content.OpenComponent<ContentProbe>(0);
            content.AddComponentParameter(1, nameof(ContentProbe.ChildContent),
                (RenderFragment)(inner => inner.AddContent(0, "app content")));
            content.CloseComponent();
        }));
        builder.CloseComponent();
    }
}
