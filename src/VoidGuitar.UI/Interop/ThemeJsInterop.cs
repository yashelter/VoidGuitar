using Microsoft.JSInterop;
using VoidGuitar.UI.State;

namespace VoidGuitar.UI.Interop;

/// <summary>
/// Safe JS interop wrapper for persisting theme preference and listening to OS color scheme changes.
/// </summary>
public sealed class ThemeJsInterop : IAsyncDisposable
{
    private readonly IJSRuntime _jsRuntime;
    private IJSObjectReference? _module;
    private DotNetObjectReference<ThemeJsInterop>? _dotNetRef;
    private ThemeState? _boundThemeState;

    public ThemeJsInterop(IJSRuntime jsRuntime)
    {
        _jsRuntime = jsRuntime;
    }

    public async Task InitializeAsync(ThemeState themeState, CancellationToken cancellationToken = default)
    {
        _boundThemeState = themeState;

        try
        {
            var module = await GetModuleAsync(cancellationToken);
            var savedRaw = await module.InvokeAsync<string?>("getSavedTheme", cancellationToken);
            var prefersDark = await module.InvokeAsync<bool>("getSystemPrefersDark", cancellationToken);

            ThemeMode? savedMode = ThemeState.TryParseMode(savedRaw, out var parsed) ? parsed : null;
            themeState.InitializeFromHost(savedMode, prefersDark);

            await module.InvokeVoidAsync("applyTheme", cancellationToken, themeState.DataThemeAttribute, false);

            _dotNetRef ??= DotNetObjectReference.Create(this);
            await module.InvokeVoidAsync("subscribeSystemTheme", cancellationToken, _dotNetRef);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException or OperationCanceledException)
        {
            // Headless unit tests (e.g., bUnit without JS module setup) can run safely without JS interop.
        }
    }

    public async Task ApplyThemeAsync(ThemeMode mode, CancellationToken cancellationToken = default)
    {
        try
        {
            var module = await GetModuleAsync(cancellationToken);
            await module.InvokeVoidAsync("applyTheme", cancellationToken, ThemeState.ToStorageValue(mode), true);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException or OperationCanceledException)
        {
            // Headless environments fall back to Blazor-bound data-theme attribute.
        }
    }

    [JSInvokable]
    public void OnSystemThemeChanged(bool prefersDark)
    {
        _boundThemeState?.UpdateSystemPreference(prefersDark);
    }

    private async Task<IJSObjectReference> GetModuleAsync(CancellationToken cancellationToken)
    {
        _module ??= await _jsRuntime.InvokeAsync<IJSObjectReference>(
            "import",
            cancellationToken,
            "./_content/VoidGuitar.UI/js/voidguitar-ui.js");
        return _module;
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("unsubscribeSystemTheme");
                await _module.DisposeAsync();
            }
            catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException or JSDisconnectedException)
            {
            }
        }

        _dotNetRef?.Dispose();
    }
}
