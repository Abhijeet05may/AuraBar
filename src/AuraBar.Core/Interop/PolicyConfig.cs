using System.Runtime.InteropServices;

namespace AuraBar.Core.Interop;

/// <summary>
/// Changes the default audio output device. Windows has no public API for this; every audio
/// switcher uses the same <b>undocumented</b> <c>IPolicyConfig</c> COM interface, which has been
/// stable since Windows 7 but could change in any release. So everything here is "try": a failure
/// is reported, never thrown, and the caller falls back to opening Windows' Sound settings.
/// </summary>
public static unsafe class PolicyConfig
{
    private const uint CLSCTX_ALL = 0x17;

    // IUnknown (3 slots), then IPolicyConfig: GetMixFormat, GetDeviceFormat, ResetDeviceFormat,
    // SetDeviceFormat, GetProcessingPeriod, SetProcessingPeriod, GetShareMode, SetShareMode,
    // GetPropertyValue, SetPropertyValue, SetDefaultEndpoint, SetEndpointVisibility.
    private const int SetDefaultEndpointSlot = 13;

    private static readonly Guid PolicyConfigClient = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
    private static readonly Guid IPolicyConfig = new("F8679F50-850A-41CF-9C72-430F290290C8");

    /// <summary>
    /// Makes the endpoint with <paramref name="deviceId"/> (an <c>MMDevice</c> id) the default for
    /// all three roles: console, multimedia and communications. Returns <c>false</c> if Windows
    /// did not accept it.
    /// </summary>
    public static bool TrySetDefaultEndpoint(string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId))
            return false;

        try
        {
            if (NativeMethods.CoCreateInstance(in PolicyConfigClient, 0, CLSCTX_ALL, in IPolicyConfig, out var instance) < 0
                || instance == 0)
            {
                return false;
            }

            try
            {
                var vtable = *(void***)instance;
                var setDefaultEndpoint = (delegate* unmanaged[Stdcall]<nint, char*, int, int>)vtable[SetDefaultEndpointSlot];
                var accepted = true;
                fixed (char* id = deviceId)
                {
                    for (var role = 0; role < 3; role++)
                        accepted &= setDefaultEndpoint(instance, id, role) >= 0;
                }

                return accepted;
            }
            finally
            {
                Marshal.Release(instance);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
