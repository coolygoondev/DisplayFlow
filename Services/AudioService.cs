using System.Runtime.InteropServices;
using static DisplayFlow.Native.CoreAudioInterop;

namespace DisplayFlow.Services;

public class AudioDeviceInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool IsDefault { get; init; }

    public override string ToString() => Name;
}

public class AudioService
{
    public List<AudioDeviceInfo> GetAudioDevices(bool capture)
    {
        var devices = new List<AudioDeviceInfo>();
        var flow = capture ? EDataFlow.eCapture : EDataFlow.eRender;

        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorClass();
            string? defaultId = GetDefaultDeviceIdInternal(enumerator, flow);

            int hr = enumerator.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out collection);
            if (hr != 0 || collection == null)
                return devices;

            hr = collection.GetCount(out uint count);
            if (hr != 0)
                return devices;

            for (uint i = 0; i < count; i++)
            {
                IMMDevice? dev = null;
                IPropertyStore? store = null;
                try
                {
                    if (collection.Item(i, out dev) != 0 || dev == null)
                        continue;

                    if (dev.GetId(out string id) != 0 || string.IsNullOrWhiteSpace(id))
                        continue;

                    string name = id;
                    if (dev.OpenPropertyStore(STGM_READ, out store) == 0 && store != null)
                    {
                        var key = PKEY_Device_FriendlyName;
                        if (store.GetValue(ref key, out PropVariant pv) == 0)
                        {
                            try
                            {
                                var str = pv.GetStringValue();
                                if (!string.IsNullOrWhiteSpace(str))
                                    name = str;
                            }
                            finally
                            {
                                PropVariantClear(ref pv);
                            }
                        }
                    }

                    devices.Add(new AudioDeviceInfo
                    {
                        Id = id,
                        Name = name,
                        IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)
                    });
                }
                finally
                {
                    if (store != null) Marshal.ReleaseComObject(store);
                    if (dev != null) Marshal.ReleaseComObject(dev);
                }
            }
        }
        finally
        {
            if (collection != null) Marshal.ReleaseComObject(collection);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }

        return devices.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public AudioDeviceInfo? GetDefaultDevice(bool capture) =>
        GetAudioDevices(capture).FirstOrDefault(d => d.IsDefault);

    public bool CanInstantiatePolicyConfig(out string? error)
    {
        IPolicyConfig? policy = null;
        try
        {
            policy = (IPolicyConfig)new PolicyConfigClientClass();
            error = null;
            return policy != null;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (policy != null) Marshal.ReleaseComObject(policy);
        }
    }

    public async Task<bool> SetDefaultDeviceAsync(string? deviceId, string? fallbackName, bool capture)
    {
        var result = await SetDefaultDeviceWithInfoAsync(deviceId, fallbackName, capture).ConfigureAwait(false);
        return result.Success;
    }

    public async Task<(bool Success, AudioDeviceInfo? Matched)> SetDefaultDeviceWithInfoAsync(
        string? deviceId, string? fallbackName, bool capture)
    {
        if (string.IsNullOrWhiteSpace(deviceId) && string.IsNullOrWhiteSpace(fallbackName))
            return (true, null);

        var flow = capture ? EDataFlow.eCapture : EDataFlow.eRender;
        string normalizedFallback = NormalizeDeviceName(fallbackName);
        string fallbackTag = ExtractParenthesizedTag(fallbackName);

        // Retry up to ~3.2 s in case a USB mic or newly activated monitor audio endpoint is re-enumerating
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var devices = GetAudioDevices(capture);
            AudioDeviceInfo? target = null;

            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                target = devices.FirstOrDefault(d =>
                    string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            }

            if (target == null && !string.IsNullOrWhiteSpace(fallbackName))
            {
                target = devices.FirstOrDefault(d =>
                    string.Equals(d.Name, fallbackName, StringComparison.OrdinalIgnoreCase));
            }

            // Match ignoring Windows USB re-enumeration numeric prefixes like "2- " or "5 - "
            if (target == null && !string.IsNullOrWhiteSpace(normalizedFallback))
            {
                target = devices.FirstOrDefault(d =>
                    string.Equals(NormalizeDeviceName(d.Name), normalizedFallback, StringComparison.OrdinalIgnoreCase));
            }

            // Last resort: match the parenthesized hardware tag (e.g. "USB Audio Device", "Headset")
            if (target == null && fallbackTag.Length >= 4)
            {
                target = devices.FirstOrDefault(d =>
                    d.Name.Contains(fallbackTag, StringComparison.OrdinalIgnoreCase));
            }

            if (target != null)
            {
                bool setOk = SetDefaultEndpoint(target.Id);
                if (setOk && VerifyDefaultEndpoint(flow, target.Id))
                    return (true, target);
            }

            if (attempt < 7)
                await Task.Delay(400).ConfigureAwait(false);
        }

        return (false, null);
    }

    public static string NormalizeDeviceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        // Remove Windows re-enumeration prefixes like "2- ", "3- ", "5 - "
        var s = System.Text.RegularExpressions.Regex.Replace(name.Trim(), @"^\d+\s*-\s*", string.Empty);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\(\s*\d+\s*-\s*", "(");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ");
        return s.Trim();
    }

    private static string ExtractParenthesizedTag(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var norm = NormalizeDeviceName(name);
        int open = norm.LastIndexOf('(');
        int close = norm.LastIndexOf(')');
        if (open >= 0 && close > open + 1)
            return norm[(open + 1)..close].Trim();
        return string.Empty;
    }

    private static bool VerifyDefaultEndpoint(EDataFlow flow, string expectedId)
    {
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorClass();
            var mediaId = GetDefaultDeviceIdInternal(enumerator, flow, ERole.eMultimedia);
            var commId = GetDefaultDeviceIdInternal(enumerator, flow, ERole.eCommunications);
            return string.Equals(mediaId, expectedId, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(commId, expectedId, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private static bool SetDefaultEndpoint(string deviceId)
    {
        IPolicyConfig? policy = null;
        try
        {
            policy = (IPolicyConfig)new PolicyConfigClientClass();
            int hr1 = policy.SetDefaultEndpoint(deviceId, ERole.eConsole);
            int hr2 = policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            int hr3 = policy.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            return hr1 == 0 && hr2 == 0 && hr3 == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (policy != null) Marshal.ReleaseComObject(policy);
        }
    }

    private static string? GetDefaultDeviceIdInternal(IMMDeviceEnumerator enumerator, EDataFlow flow, ERole role = ERole.eMultimedia)
    {
        IMMDevice? defaultDev = null;
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(flow, role, out defaultDev) == 0 && defaultDev != null)
            {
                if (defaultDev.GetId(out string id) == 0)
                    return id;
            }
            return null;
        }
        finally
        {
            if (defaultDev != null) Marshal.ReleaseComObject(defaultDev);
        }
    }
}
