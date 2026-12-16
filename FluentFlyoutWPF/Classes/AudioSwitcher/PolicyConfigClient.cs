// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace FluentFlyout.Classes.AudioSwitcher;

internal enum AudioDeviceRole
{
    Console = 0,
    Multimedia = 1,
    Communications = 2
}

/// <summary>
/// Switches default Windows audio endpoints via the standard undocumented IPolicyConfig COM interface
/// (same mechanism used by SoundSwitch and EarTrumpet).
/// </summary>
internal sealed class PolicyConfigClient
{
    private const string PolicyConfigClientClsid = "870af99c-171d-4f9e-af0d-e63df40c2bc9";

    public void SetDefaultEndpoint(string deviceId, bool includeCommunications)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            throw new ArgumentException("Device ID cannot be empty.", nameof(deviceId));

        Exception? captured = null;
        var thread = new Thread(() =>
        {
            object? comObject = null;
            try
            {
                comObject = new PolicyConfigComObject();
                SetRole(comObject, deviceId, AudioDeviceRole.Console);
                SetRole(comObject, deviceId, AudioDeviceRole.Multimedia);
                if (includeCommunications)
                    SetRole(comObject, deviceId, AudioDeviceRole.Communications);
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                if (comObject != null && Marshal.IsComObject(comObject))
                    Marshal.FinalReleaseComObject(comObject);
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured != null)
            throw new InvalidOperationException($"Failed to switch default audio device '{deviceId}'.", captured);
    }

    private static void SetRole(object comObject, string deviceId, AudioDeviceRole role)
    {
        if (comObject is IPolicyConfigX configX)
        {
            Marshal.ThrowExceptionForHR(configX.SetDefaultEndpoint(deviceId, role));
            return;
        }

        if (comObject is IPolicyConfig config7)
        {
            Marshal.ThrowExceptionForHR(config7.SetDefaultEndpoint(deviceId, role));
            return;
        }

        if (comObject is IPolicyConfigVista configVista)
        {
            Marshal.ThrowExceptionForHR(configVista.SetDefaultEndpoint(deviceId, role));
            return;
        }

        throw new NotSupportedException("IPolicyConfig COM interface is not available on this OS.");
    }

    [ComImport]
    [Guid(PolicyConfigClientClsid)]
    private class PolicyConfigComObject
    {
    }

    [ComImport]
    [Guid("00000000-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfigPlaceholder { }

    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
        int ResetDeviceFormat(string pszDeviceName);
        int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        int GetShareMode(string pszDeviceName, IntPtr pMode);
        int SetShareMode(string pszDeviceName, IntPtr mode);
        int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.U4)] AudioDeviceRole role);
        int SetEndpointVisibility(string pszDeviceName, bool bVisible);
    }

    [ComImport]
    [Guid("568b9108-44bf-40b4-9006-86afe5b5a620")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfigVista
    {
        int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        int GetDeviceFormat(string pszDeviceName, int bDefault, IntPtr ppFormat);
        int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        int GetProcessingPeriod(string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        int GetShareMode(string pszDeviceName, IntPtr pMode);
        int SetShareMode(string pszDeviceName, IntPtr mode);
        int GetPropertyValue(string pszDeviceName, IntPtr key, IntPtr pv);
        int SetPropertyValue(string pszDeviceName, IntPtr key, IntPtr pv);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.U4)] AudioDeviceRole role);
        int SetEndpointVisibility(string pszDeviceName, int bVisible);
    }

    [ComImport]
    [Guid("6be54be8-a068-4875-a49d-0c2966473b11")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfigX
    {
        int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
        int ResetDeviceFormat(string pszDeviceName);
        int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        int GetShareMode(string pszDeviceName, IntPtr pMode);
        int SetShareMode(string pszDeviceName, IntPtr mode);
        int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.U4)] AudioDeviceRole role);
        int SetEndpointVisibility(string pszDeviceName, bool bVisible);
    }
}
