using NAudio.Wave;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Mobile.Platforms.Windows;

/// <summary>
/// Windows <see cref="IAsioControlService"/> implementation running ASIO driver queries
/// and <see cref="AsioOut.ShowControlPanel"/> on the shared COM STA thread.
/// </summary>
public sealed class WindowsAsioControlService : IAsioControlService
{
    private readonly AsioStaDispatcher _asioSta;
    private readonly WindowsAudioInputService _inputService;

    public WindowsAsioControlService(
        AsioStaDispatcher asioSta,
        WindowsAudioInputService inputService)
    {
        _asioSta = asioSta ?? throw new ArgumentNullException(nameof(asioSta));
        _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
    }

    public bool IsAsioSupported => true;

    public IReadOnlyList<string> GetDriverNames()
    {
        try
        {
            return _asioSta.Invoke<IReadOnlyList<string>>(() =>
            {
                string[] names = AsioOut.GetDriverNames();
                return names.Length == 0
                    ? Array.Empty<string>()
                    : Array.AsReadOnly(names.Where(n => !string.IsNullOrWhiteSpace(n)).ToArray());
            });
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public async Task<bool> ShowControlPanelAsync(
        string? driverNameOrDeviceId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string? driverName = ResolveDriverName(driverNameOrDeviceId);
        if (string.IsNullOrWhiteSpace(driverName))
        {
            return false;
        }

        try
        {
            if (await _inputService.TryShowActiveAsioControlPanelAsync(driverName, cancellationToken))
            {
                return true;
            }

            return await _asioSta.InvokeAsync(() =>
            {
                using AsioOut asio = new(driverName);
                asio.ShowControlPanel();
                return true;
            }, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private string? ResolveDriverName(string? driverNameOrDeviceId)
    {
        if (WindowsAudioInputService.TryParseAsioDeviceId(driverNameOrDeviceId, out string parsedDriver, out _))
        {
            return parsedDriver;
        }

        if (!string.IsNullOrWhiteSpace(driverNameOrDeviceId))
        {
            return driverNameOrDeviceId.Trim();
        }

        string? activeOrSelected = _inputService.ActiveOrSelectedAsioDriverName;
        if (!string.IsNullOrWhiteSpace(activeOrSelected))
        {
            return activeOrSelected;
        }

        IReadOnlyList<string> drivers = GetDriverNames();
        return drivers.Count > 0 ? drivers[0] : null;
    }
}
