namespace SHADOW.Desktop;

internal sealed record MicrophoneInputDevice(int DeviceNumber, string Name);

/// <summary>
/// Enumerates input devices independently so one broken or unplugged driver
/// cannot hide other microphones or prevent the voice window from opening.
/// </summary>
internal static class MicrophoneDeviceDiscovery
{
    public static IReadOnlyList<MicrophoneInputDevice> Discover(
        int deviceCount,
        Func<int, string> getDeviceName,
        Action<int, Exception>? onDeviceError = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(deviceCount);
        ArgumentNullException.ThrowIfNull(getDeviceName);

        var devices = new List<MicrophoneInputDevice>(deviceCount);
        for (var index = 0; index < deviceCount; index++)
        {
            try
            {
                var name = getDeviceName(index);
                if (!string.IsNullOrWhiteSpace(name))
                    devices.Add(new MicrophoneInputDevice(index, name.Trim()));
            }
            catch (Exception exception)
            {
                try { onDeviceError?.Invoke(index, exception); }
                catch
                {
                    // A diagnostic subscriber must not abort hardware discovery.
                }
            }
        }

        return devices;
    }

    public static string CreateSignature(IEnumerable<MicrophoneInputDevice> devices) =>
        string.Join("|", devices.Select(device => $"{device.DeviceNumber}:{device.Name}"));
}
