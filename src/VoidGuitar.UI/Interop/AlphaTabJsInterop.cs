using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace VoidGuitar.UI.Interop;

public sealed record AlphaTabJsTrackDto(
    int Index,
    string Name,
    bool IsPercussion,
    bool IsMuted,
    bool IsSolo,
    List<List<int>>? Melody = null);

public sealed record AlphaTabJsScoreDto(
    string Title,
    string Artist,
    int Tempo,
    int BarCount,
    List<AlphaTabJsTrackDto> Tracks);

public interface IAlphaTabPlayerHost
{
    void HandleScoreLoaded(AlphaTabJsScoreDto score);
    void HandlePlayerReadyChanged(bool isReady);
    void HandlePlayerStateChanged(bool isPlaying);
    void HandleMetronomeBeat() { }
    void HandlePositionChanged(int currentMs, int endMs, int currentTick, int endTick, int currentBarIndex, double tempo);
    void HandleError(string message);
}

/// <summary>
/// JS interop client wrapping the offline AlphaTab 1.9.0 ESM player inside BlazorWebView.
/// </summary>
public sealed class AlphaTabJsInterop : IAsyncDisposable
{
    private readonly IJSRuntime _jsRuntime;
    private IJSObjectReference? _module;

    public AlphaTabJsInterop(IJSRuntime jsRuntime)
    {
        _jsRuntime = jsRuntime;
    }

    public async Task<int> CreatePlayerAsync(
        ElementReference container,
        DotNetObjectReference<AlphaTabCallbackProxy> callbackRef,
        string staveProfile = "ScoreTab",
        bool preferScriptProcessor = false,
        CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync(cancellationToken);
        return await module.InvokeAsync<int>(
            "createPlayer",
            cancellationToken,
            container,
            callbackRef,
            new
            {
                fontDirectory = "_content/VoidGuitar.UI/lib/alphatab/font/",
                soundFont = "_content/VoidGuitar.UI/lib/alphatab/soundfont/sonivox.sf2",
                staveProfile,
                preferScriptProcessor
            });
    }

    public async Task LoadScoreUrlAsync(int instanceId, string url, CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync(cancellationToken);
        await module.InvokeVoidAsync("loadScoreUrl", cancellationToken, instanceId, url);
    }

    public async Task LoadScoreBytesAsync(int instanceId, byte[] bytes, CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync(cancellationToken);
        await module.InvokeVoidAsync("loadScoreBytes", cancellationToken, instanceId, bytes);
    }

    public async Task PlayPauseAsync(int instanceId) => await InvokeSafeAsync("playPause", instanceId);
    public async Task PlayAsync(int instanceId) => await InvokeSafeAsync("play", instanceId);
    public async Task PauseAsync(int instanceId) => await InvokeSafeAsync("pause", instanceId);
    public async Task StopAsync(int instanceId) => await InvokeSafeAsync("stop", instanceId);
    public async Task SeekToMsAsync(int instanceId, int timeMs) => await InvokeSafeAsync("seekToMs", instanceId, timeMs);
    public async Task SetSpeedAsync(int instanceId, double speed) => await InvokeSafeAsync("setSpeed", instanceId, speed);
    public async Task SetMetronomeEnabledAsync(int instanceId, bool enabled) => await InvokeSafeAsync("setMetronomeEnabled", instanceId, enabled);
    public async Task SetCountInEnabledAsync(int instanceId, bool enabled) => await InvokeSafeAsync("setCountInEnabled", instanceId, enabled);
    public async Task SetLoopRangeBarsAsync(int instanceId, bool enabled, int startBar, int endBar) =>
        await InvokeSafeAsync("setLoopRangeBars", instanceId, enabled, startBar, endBar);
    public async Task SelectTrackAsync(int instanceId, int trackIndex) => await InvokeSafeAsync("selectTrack", instanceId, trackIndex);
    public async Task SetTrackMuteAsync(int instanceId, int trackIndex, bool isMuted) => await InvokeSafeAsync("setTrackMute", instanceId, trackIndex, isMuted);
    public async Task SetTrackSoloAsync(int instanceId, int trackIndex, bool isSolo) => await InvokeSafeAsync("setTrackSolo", instanceId, trackIndex, isSolo);
    public async Task SetStaveProfileAsync(int instanceId, string profile) => await InvokeSafeAsync("setStaveProfile", instanceId, profile);

    public async Task DestroyPlayerAsync(int instanceId)
    {
        if (_module is not null && instanceId > 0)
        {
            try
            {
                await _module.InvokeVoidAsync("destroyPlayer", instanceId);
            }
            catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException or JSDisconnectedException)
            {
            }
        }
    }

    private async Task InvokeSafeAsync(string method, params object[] args)
    {
        if (_module is null)
        {
            return;
        }

        try
        {
            await _module.InvokeVoidAsync(method, args);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException or JSDisconnectedException)
        {
        }
    }

    private async Task<IJSObjectReference> GetModuleAsync(CancellationToken cancellationToken)
    {
        _module ??= await _jsRuntime.InvokeAsync<IJSObjectReference>(
            "import",
            cancellationToken,
            "./_content/VoidGuitar.UI/js/alphatab-interop.js");
        return _module;
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException or JSDisconnectedException)
            {
            }
        }
    }
}

public sealed class AlphaTabCallbackProxy
{
    private readonly IAlphaTabPlayerHost _host;

    public AlphaTabCallbackProxy(IAlphaTabPlayerHost host)
    {
        _host = host;
    }

    [JSInvokable]
    public void OnScoreLoaded(AlphaTabJsScoreDto score) => _host.HandleScoreLoaded(score);

    [JSInvokable]
    public void OnPlayerReadyChanged(bool isReady) => _host.HandlePlayerReadyChanged(isReady);

    [JSInvokable]
    public void OnPlayerStateChanged(bool isPlaying) => _host.HandlePlayerStateChanged(isPlaying);

    [JSInvokable]
    public void OnMetronomeBeat() => _host.HandleMetronomeBeat();

    [JSInvokable]
    public void OnPositionChanged(int currentMs, int endMs, int currentTick, int endTick, int currentBarIndex, double tempo) =>
        _host.HandlePositionChanged(currentMs, endMs, currentTick, endTick, currentBarIndex, tempo);

    [JSInvokable]
    public void OnError(string message) => _host.HandleError(message);
}
