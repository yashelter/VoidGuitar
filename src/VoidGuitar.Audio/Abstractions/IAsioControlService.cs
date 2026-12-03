namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Platform service for querying ASIO drivers and opening the driver's native control panel.
/// </summary>
public interface IAsioControlService
{
    /// <summary>
    /// True when the current platform supports ASIO audio drivers (Windows).
    /// </summary>
    bool IsAsioSupported { get; }

    /// <summary>
    /// Returns the list of installed ASIO driver names on the system.
    /// </summary>
    IReadOnlyList<string> GetDriverNames();

    /// <summary>
    /// Opens the ASIO driver's native control panel dialog.
    /// </summary>
    /// <param name="driverNameOrDeviceId">
    /// Optional ASIO driver name or device ID (e.g. <c>asio::Focusrite USB ASIO::ch::0</c>).
    /// When null, uses the currently selected or first available ASIO driver.
    /// </param>
    Task<bool> ShowControlPanelAsync(string? driverNameOrDeviceId = null, CancellationToken cancellationToken = default);
}
