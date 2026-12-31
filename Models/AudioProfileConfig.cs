namespace DisplayFlow.Models;

public class AudioProfileConfig
{
    public string? OutputDeviceId { get; set; }
    public string? OutputDeviceName { get; set; }
    public string? InputDeviceId { get; set; }
    public string? InputDeviceName { get; set; }

    public AudioProfileConfig Clone() => new()
    {
        OutputDeviceId = OutputDeviceId,
        OutputDeviceName = OutputDeviceName,
        InputDeviceId = InputDeviceId,
        InputDeviceName = InputDeviceName
    };
}
