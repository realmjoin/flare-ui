using Flare.Internal;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Flare;

/// <summary>
/// Root component that renders toasts, modals, confirm dialogs, and loading indicators.
/// Wrap your page or layout content with this component.
/// </summary>
/// <example>
/// <code>
/// &lt;FlareProvider&gt;
///     @* your content *@
/// &lt;/FlareProvider&gt;
/// </code>
/// </example>
public partial class FlareProvider : ComponentBase
{
    [Inject] private FlareOptions _options { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private IFlareTimezoneService Timezone { get; set; } = default!;

    /// <summary>
    /// The application content to render inside the provider.
    /// </summary>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try
            {
                await JS.GetFlareModuleAsync();

                await ((FlareTimezoneService)Timezone).InitializeAsync(JS);

                var localeModule = await JS.GetFlareLocaleModuleAsync();
                await localeModule.InvokeVoidAsync("init", _options.Locale, _options.Debug);

                var timeModule = await JS.GetFlareTimeModuleAsync();
                await timeModule.InvokeVoidAsync("init");

                var tooltipModule = await JS.GetFlareTooltipModuleAsync();
                await tooltipModule.InvokeVoidAsync("init");
            }
            catch (Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException or JSException)
            {
                return;
            }

            StateHasChanged();
        }
    }
}
