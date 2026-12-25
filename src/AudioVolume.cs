using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TaskbarMedia
{
    internal static class AudioVolume
    {
        private enum EDataFlow
        {
            eRender = 0,
            eCapture = 1,
            eAll = 2
        }

        private enum ERole
        {
            eConsole = 0,
            eMultimedia = 1,
            eCommunications = 2
        }

        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(EDataFlow dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport]
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out int pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        [ComImport]
        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            int GetAudioSessionControl(ref Guid AudioSessionGuid, int StreamFlags, out IntPtr SessionControl);
            int GetSimpleAudioVolume(ref Guid AudioSessionGuid, int StreamFlags, out IntPtr AudioVolume);
            int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        }

        [ComImport]
        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            int GetCount(out int SessionCount);
            int GetSession(int SessionCount, out IAudioSessionControl2 Session);
        }

        [ComImport]
        [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            int GetState(out int pRetVal);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            int GetGroupingParam(out Guid pRetVal);
            int SetGroupingParam(ref Guid Override, ref Guid EventContext);
            int RegisterAudioSessionNotification(IntPtr NewNotifications);
            int UnregisterAudioSessionNotification(IntPtr NewNotifications);
            int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int GetProcessId(out uint pRetVal);
            int IsSystemSoundsSession();
            int SetDuckingPreference(bool optOut);
        }

        [ComImport]
        [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            int SetMasterVolume(float fLevel, ref Guid EventContext);
            int GetMasterVolume(out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid EventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        private const int CLSCTX_ALL = 23;
        private static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static readonly Guid IID_IAudioSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

        public struct VolumeInfo
        {
            public float Level; // 0..1
            public bool IsMuted;
            public bool IsPerApp;
        }

        private static IMMDevice GetDefaultRenderDevice()
        {
            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device;
            int hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device);
            Marshal.ReleaseComObject(enumerator);
            if (hr != 0) return null;
            return device;
        }

        private static List<ISimpleAudioVolume> FindAppVolumes(IMMDevice device, string[] processNames)
        {
            List<ISimpleAudioVolume> list = new List<ISimpleAudioVolume>();
            if (processNames == null || processNames.Length == 0 || device == null)
                return list;

            HashSet<uint> targetPids = new HashSet<uint>();
            foreach (string name in processNames)
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(name);
                    try
                    {
                        foreach (Process p in procs)
                        {
                            targetPids.Add((uint)p.Id);
                        }
                    }
                    finally
                    {
                        foreach (Process p in procs)
                        {
                            try { p.Dispose(); } catch { }
                        }
                    }
                }
                catch { }
            }

            if (targetPids.Count == 0)
                return list;

            object mgrObj = null;
            IAudioSessionEnumerator sessionEnum = null;
            try
            {
                Guid iid = IID_IAudioSessionManager2;
                int hr = device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out mgrObj);
                if (hr != 0 || mgrObj == null) return list;

                IAudioSessionManager2 mgr = (IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null)
                    return list;

                int count = 0;
                sessionEnum.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl2 ctl = null;
                    try
                    {
                        if (sessionEnum.GetSession(i, out ctl) == 0 && ctl != null)
                        {
                            uint pid = 0;
                            ctl.GetProcessId(out pid);
                            if (targetPids.Contains(pid))
                            {
                                ISimpleAudioVolume vol = ctl as ISimpleAudioVolume;
                                if (vol != null)
                                {
                                    list.Add(vol);
                                    ctl = null; // ownership transferred to list
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        if (ctl != null)
                            Marshal.ReleaseComObject(ctl);
                    }
                }
            }
            catch { }
            finally
            {
                if (sessionEnum != null) Marshal.ReleaseComObject(sessionEnum);
                if (mgrObj != null) Marshal.ReleaseComObject(mgrObj);
            }

            return list;
        }

        public static VolumeInfo GetVolume(string[] processNames)
        {
            VolumeInfo result = new VolumeInfo();
            result.Level = 1f;
            result.IsMuted = false;
            result.IsPerApp = false;

            IMMDevice device = null;
            try
            {
                device = GetDefaultRenderDevice();
                if (device == null) return result;

                List<ISimpleAudioVolume> appVols = FindAppVolumes(device, processNames);
                if (appVols.Count > 0)
                {
                    try
                    {
                        float level = 1f;
                        bool muted = false;
                        appVols[0].GetMasterVolume(out level);
                        appVols[0].GetMute(out muted);
                        result.Level = Math.Max(0f, Math.Min(1f, level));
                        result.IsMuted = muted;
                        result.IsPerApp = true;
                        return result;
                    }
                    finally
                    {
                        foreach (ISimpleAudioVolume v in appVols)
                            Marshal.ReleaseComObject(v);
                    }
                }

                object epObj;
                Guid iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out epObj) == 0 && epObj != null)
                {
                    try
                    {
                        IAudioEndpointVolume ep = (IAudioEndpointVolume)epObj;
                        float level = 1f;
                        bool muted = false;
                        ep.GetMasterVolumeLevelScalar(out level);
                        ep.GetMute(out muted);
                        result.Level = Math.Max(0f, Math.Min(1f, level));
                        result.IsMuted = muted;
                        result.IsPerApp = false;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(epObj);
                    }
                }
            }
            catch { }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
            }

            return result;
        }

        public static void SetVolume(string[] processNames, float level)
        {
            level = Math.Max(0f, Math.Min(1f, level));
            Guid ctx = Guid.Empty;
            IMMDevice device = null;
            try
            {
                device = GetDefaultRenderDevice();
                if (device == null) return;

                List<ISimpleAudioVolume> appVols = FindAppVolumes(device, processNames);
                if (appVols.Count > 0)
                {
                    try
                    {
                        foreach (ISimpleAudioVolume v in appVols)
                        {
                            v.SetMasterVolume(level, ref ctx);
                            if (level > 0.005f)
                                v.SetMute(false, ref ctx);
                        }
                        return;
                    }
                    finally
                    {
                        foreach (ISimpleAudioVolume v in appVols)
                            Marshal.ReleaseComObject(v);
                    }
                }

                object epObj;
                Guid iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out epObj) == 0 && epObj != null)
                {
                    try
                    {
                        IAudioEndpointVolume ep = (IAudioEndpointVolume)epObj;
                        ep.SetMasterVolumeLevelScalar(level, ref ctx);
                        if (level > 0.005f)
                            ep.SetMute(false, ref ctx);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(epObj);
                    }
                }
            }
            catch { }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
            }
        }

        public static void ToggleMute(string[] processNames)
        {
            Guid ctx = Guid.Empty;
            IMMDevice device = null;
            try
            {
                device = GetDefaultRenderDevice();
                if (device == null) return;

                List<ISimpleAudioVolume> appVols = FindAppVolumes(device, processNames);
                if (appVols.Count > 0)
                {
                    try
                    {
                        bool muted = false;
                        appVols[0].GetMute(out muted);
                        bool target = !muted;
                        foreach (ISimpleAudioVolume v in appVols)
                            v.SetMute(target, ref ctx);
                        return;
                    }
                    finally
                    {
                        foreach (ISimpleAudioVolume v in appVols)
                            Marshal.ReleaseComObject(v);
                    }
                }

                object epObj;
                Guid iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out epObj) == 0 && epObj != null)
                {
                    try
                    {
                        IAudioEndpointVolume ep = (IAudioEndpointVolume)epObj;
                        bool muted = false;
                        ep.GetMute(out muted);
                        ep.SetMute(!muted, ref ctx);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(epObj);
                    }
                }
            }
            catch { }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
            }
        }
    }
}
