using System.ComponentModel;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace Flare.Internal;

/// <summary>
/// Renders the loading bar, toasts, modal and confirm dialog for <see cref="FlareProvider"/>.
/// It is the only part that re-renders when the Flare service changes, so a toast or a
/// loading update never re-renders the application content wrapped by the provider.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public partial class FlareOverlays : ComponentBase, IDisposable
{
    [Inject] private IFlareService Flare { get; set; } = default!;
    [Inject] private FlareOptions Options { get; set; } = default!;
    [Inject] private FlareLocaleProvider Locale { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    private FlareService _service => (FlareService)Flare;

    protected override void OnInitialized()
    {
        Flare.OnChanged += HandleChanged;
        Navigation.LocationChanged += HandleLocationChanged;
    }

    private void HandleChanged()
    {
        InvokeAsync(StateHasChanged);
    }

    private void HandleLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        if (_service.ActiveModal is { Options.CloseOnNavigation: true })
            _service.CloseModal(ModalResult.Cancel());

        if (_service.ActiveConfirm is { Options.CloseOnNavigation: true })
            _service.CloseConfirm(false);
    }

    private string? ToastContainerClass()
    {
        if (Options.Headless) return null;

        var position = Options.ToastPosition switch
        {
            ToastPosition.TopRight => "top-right",
            ToastPosition.TopLeft => "top-left",
            ToastPosition.BottomRight => "bottom-right",
            ToastPosition.BottomLeft => "bottom-left",
            ToastPosition.TopCenter => "top-center",
            ToastPosition.BottomCenter => "bottom-center",
            _ => "top-right"
        };

        return $"flare-toast-container flare-toast-{position}";
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Flare.OnChanged -= HandleChanged;
        Navigation.LocationChanged -= HandleLocationChanged;
    }
}
