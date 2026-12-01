using Flare.Internal;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace Flare;

public partial class FlareModal : ComponentBase, IAsyncDisposable
{
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private FlareLocaleProvider Locale { get; set; } = default!;

    [Parameter, EditorRequired] public ModalInstance Instance { get; set; } = default!;
    [Parameter] public bool Headless { get; set; }
    [Parameter] public EventCallback<ModalResult> OnClose { get; set; }

    private ElementReference _backdrop;
    private ElementReference _dialog;
    private IJSObjectReference? _trap;
    private ModalContext _modalContext = default!;
    private readonly string _titleId = $"flare-modal-title-{Guid.NewGuid():N}";
    private bool _disposed;

    // What the current output shows. The overlays re-render on every Flare event (a toast, a
    // loading update); re-rendering the modal then would hand the hosted component its
    // parameters again and re-run its OnParametersSet. A modal's options never change, so it
    // only renders again for a different instance.
    private ModalInstance? _renderedInstance;
    private bool _renderedHeadless;

    private bool HasTitle => !string.IsNullOrEmpty(Instance.Options.Title);

    protected override void OnInitialized()
    {
        _modalContext = new ModalContext(result => Close(result));

        // The first render does not ask ShouldRender.
        _renderedInstance = Instance;
        _renderedHeadless = Headless;
    }

    protected override bool ShouldRender()
    {
        if (ReferenceEquals(Instance, _renderedInstance) && Headless == _renderedHeadless)
            return false;

        _renderedInstance = Instance;
        _renderedHeadless = Headless;
        return true;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !_disposed)
        {
            try
            {
                var module = await JS.GetFlareModuleAsync();
                if (!_disposed)
                {
                    // The body is both where initial focus goes and the region that scrolls.
                    var body = Headless ? null : ".flare-modal-body";
                    _trap = await module.InvokeAsync<IJSObjectReference>(
                        "createFocusTrap", _dialog, body, body);
                }
            }
            catch (Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException or JSException) { }
        }
    }

    private void HandleBackdropClick()
    {
        if (Instance.Options.CloseOnBackdropClick)
            Close(ModalResult.Cancel());
    }

    private void HandleKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape" && Instance.Options.CloseOnEscape)
            Close(ModalResult.Cancel());
    }

    private void Close(ModalResult result)
    {
        _ = OnClose.InvokeAsync(result);
    }

    private string? BackdropClass() => Headless ? null : "flare-modal-backdrop";
    private string? DialogClass() => Headless ? null : "flare-modal-dialog";

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        if (_trap is not null)
        {
            try
            {
                var module = await JS.GetFlareModuleAsync();
                await module.InvokeVoidAsync("destroyFocusTrap", _trap);
                await _trap.DisposeAsync();
            }
            catch (Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException) { }
        }
    }
}
