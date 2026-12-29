using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace TaskbarMedia
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
    }

    internal static class NativeMethods
    {
        public const int GWL_EXSTYLE = -20;
        public const int GWLP_HWNDPARENT = -8;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WS_EX_TOPMOST = 0x00000008;

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;
        public const uint SWP_HIDEWINDOW = 0x0080;

        public const int SW_HIDE = 0;
        public const int SW_RESTORE = 9;
        public const int SW_SHOWNOACTIVATE = 4;

        public const uint MONITOR_DEFAULTTOPRIMARY = 1;

        public static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        public static long GetWindowLongPtr(IntPtr hWnd, int nIndex)
        {
            if (IntPtr.Size == 8) return GetWindowLongPtr64(hWnd, nIndex).ToInt64();
            return GetWindowLong32(hWnd, nIndex);
        }

        public static void SetWindowLongPtr(IntPtr hWnd, int nIndex, long dwNewLong)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(hWnd, nIndex, new IntPtr(dwNewLong));
            else SetWindowLong32(hWnd, nIndex, (int)dwNewLong);
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        public const uint GW_HWNDPREV = 3;

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        public static void EnablePerMonitorDpi()
        {
            try
            {
                SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        public static void ApplyOverlayWindowStyles(IntPtr hwnd, bool noActivate)
        {
            long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            exStyle |= WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
            if (noActivate)
                exStyle |= WS_EX_NOACTIVATE;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, exStyle);
        }

        public static double GetDpiScale(IntPtr hwnd)
        {
            try
            {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi >= 72 && dpi <= 480)
                    return dpi / 96.0;
            }
            catch { }
            return 1.0;
        }

        public static IntPtr GetTaskbarHandle()
        {
            return FindWindow("Shell_TrayWnd", null);
        }

        public static bool TryGetTaskbarRect(out RECT rect, out double dpiScale)
        {
            rect = new RECT();
            dpiScale = 1.0;
            IntPtr taskbar = GetTaskbarHandle();
            if (taskbar == IntPtr.Zero || !IsWindow(taskbar))
                return false;
            if (!GetWindowRect(taskbar, out rect))
                return false;
            dpiScale = GetDpiScale(taskbar);
            return rect.Width > 0 && rect.Height > 0;
        }

        public static bool TryGetTrayNotifyRect(out RECT trayRect)
        {
            trayRect = new RECT();
            IntPtr taskbar = GetTaskbarHandle();
            if (taskbar == IntPtr.Zero || !IsWindow(taskbar))
                return false;

            IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            if (tray == IntPtr.Zero || !IsWindow(tray))
                return false;

            if (!GetWindowRect(tray, out trayRect))
                return false;

            return trayRect.Width > 0 && trayRect.Height > 0;
        }

        public static bool IsTaskbarHiddenOrAutoHidden(RECT taskbarRect)
        {
            IntPtr taskbar = GetTaskbarHandle();
            if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar))
                return true;

            IntPtr monitor = MonitorFromWindow(taskbar, MONITOR_DEFAULTTOPRIMARY);
            if (monitor == IntPtr.Zero) return false;

            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(monitor, ref mi))
                return false;

            // If taskbar slid off the bottom edge (auto-hide)
            if (taskbarRect.Top >= mi.rcMonitor.Bottom - 4)
                return true;

            // If taskbar slid off top/left/right edges
            if (taskbarRect.Bottom <= mi.rcMonitor.Top + 4)
                return true;

            return false;
        }

        private static int _cachedWindowsBuild = -1;
        private static DateTime _lastAutoPosCheckUtc = DateTime.MinValue;
        private static string _cachedAutoPos = "left";

        public static int GetWindowsBuildNumber()
        {
            if (_cachedWindowsBuild > 0) return _cachedWindowsBuild;
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("CurrentBuildNumber");
                        int build;
                        if (val != null && int.TryParse(val.ToString(), out build) && build > 0)
                        {
                            _cachedWindowsBuild = build;
                            return build;
                        }
                    }
                }
            }
            catch { }
            _cachedWindowsBuild = 22000;
            return _cachedWindowsBuild;
        }

        // Detects where taskbar icons live and picks the matching open slot:
        // - Windows 10 (build < 22000): icons are on the left -> place widget in "center"
        // - Windows 11 with TaskbarAl == 0 (left-aligned icons) -> place widget in "center"
        // - Windows 11 with TaskbarAl == 1 (centered icons, default) -> place widget in "left"
        public static string DetectAutoWidgetPosition()
        {
            DateTime now = DateTime.UtcNow;
            if ((now - _lastAutoPosCheckUtc).TotalSeconds < 2.0)
                return _cachedAutoPos;

            _lastAutoPosCheckUtc = now;
            string result = "left";

            try
            {
                int build = GetWindowsBuildNumber();
                if (build < 22000)
                {
                    result = "center";
                }
                else
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", false))
                    {
                        if (key != null)
                        {
                            object align = key.GetValue("TaskbarAl");
                            if (align != null)
                            {
                                int al = Convert.ToInt32(align);
                                result = (al == 0) ? "center" : "left";
                            }
                            else
                            {
                                result = "left";
                            }
                        }
                    }
                }
            }
            catch
            {
                result = "left";
            }

            _cachedAutoPos = result;
            return result;
        }

        public static string ResolveEffectivePosition(string configuredPosition)
        {
            if (configuredPosition == "left" || configuredPosition == "center" || configuredPosition == "right")
                return configuredPosition;
            return DetectAutoWidgetPosition();
        }

        public static void SetTaskbarOwner(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return;
            IntPtr taskbar = GetTaskbarHandle();
            if (taskbar == IntPtr.Zero || !IsWindow(taskbar)) return;

            IntPtr currentOwner = new IntPtr(GetWindowLongPtr(hwnd, GWLP_HWNDPARENT));
            if (currentOwner != taskbar)
            {
                SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, taskbar.ToInt64());
            }
        }

        public static bool IsFullscreenAppOnPrimaryMonitor(IntPtr ownWidgetHwnd, IntPtr ownFlyoutHwnd)
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                if (fg == ownWidgetHwnd || fg == ownFlyoutHwnd) return false;

                IntPtr taskbar = GetTaskbarHandle();
                if (fg == taskbar) return false;

                StringBuilder cls = new StringBuilder(256);
                GetClassName(fg, cls, cls.Capacity);
                string className = cls.ToString();

                // Ignore desktop, taskbar, and shell flyouts
                if (className == "Progman" ||
                    className == "WorkerW" ||
                    className == "Shell_TrayWnd" ||
                    className == "Shell_SecondaryTrayWnd" ||
                    className == "Windows.UI.Core.CoreWindow" ||
                    className == "Windows.UI.Input.InputSite.WindowClass" ||
                    className == "XamlExplorerHostIslandWindow" ||
                    className == "Xaml_WindowedPopupClass" ||
                    className == "TopLevelWindowForOverflowXamlIsland" ||
                    className == "MultitaskingViewFrame" ||
                    className == "ForegroundStaging")
                {
                    return false;
                }

                // Ignore Windows shell host processes (Start menu, Search, Taskbar, Action Center, Lock, etc.)
                try
                {
                    uint fgPid;
                    GetWindowThreadProcessId(fg, out fgPid);
                    if (fgPid != 0)
                    {
                        using (Process p = Process.GetProcessById((int)fgPid))
                        {
                            string procName = (p.ProcessName ?? "").ToLowerInvariant();
                            if (procName == "explorer" ||
                                procName == "startmenuexperiencehost" ||
                                procName == "searchhost" ||
                                procName == "shellexperiencehost" ||
                                procName == "shellhost" ||
                                procName == "textinputhost" ||
                                procName == "lockapp")
                            {
                                return false;
                            }
                        }
                    }
                }
                catch { }

                RECT fgRect;
                if (!GetWindowRect(fg, out fgRect))
                    return false;

                IntPtr mon = MonitorFromWindow(taskbar != IntPtr.Zero ? taskbar : fg, MONITOR_DEFAULTTOPRIMARY);
                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (!GetMonitorInfo(mon, ref mi))
                    return false;

                // Only count as fullscreen if foreground window completely covers the primary monitor
                bool coversMonitor =
                    fgRect.Left <= mi.rcMonitor.Left + 2 &&
                    fgRect.Top <= mi.rcMonitor.Top + 2 &&
                    fgRect.Right >= mi.rcMonitor.Right - 2 &&
                    fgRect.Bottom >= mi.rcMonitor.Bottom - 2;

                return coversMonitor;
            }
            catch
            {
                return false;
            }
        }

        public static void EnsureAboveTaskbar(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return;
            SetTaskbarOwner(hwnd);
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; }
        }

        [ComImport]
        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        private const int SIIGBF_ICONONLY = 0x04;
        private const int SIIGBF_BIGGERSIZEOK = 0x01;
        private static readonly Guid IID_IShellItemImageFactory = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");

        private static BitmapSource TryGetHighResShellIcon(string exePath, int size)
        {
            IShellItemImageFactory factory = null;
            IntPtr hBmp = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(exePath, IntPtr.Zero, IID_IShellItemImageFactory, out factory);
                if (factory != null && factory.GetImage(new SIZE(size, size), SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hBmp) == 0 && hBmp != IntPtr.Zero)
                {
                    BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                        hBmp,
                        IntPtr.Zero,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
            }
            catch { }
            finally
            {
                if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
                if (factory != null) Marshal.ReleaseComObject(factory);
            }
            return null;
        }

        public static BitmapSource TryExtractProcessIcon(string[] processNames)
        {
            if (processNames == null || processNames.Length == 0) return null;
            for (int i = 0; i < processNames.Length; i++)
            {
                Process[] procs = null;
                try
                {
                    procs = Process.GetProcessesByName(processNames[i]);
                    for (int j = 0; j < procs.Length; j++)
                    {
                        try
                        {
                            string path = null;
                            try { path = procs[j].MainModule.FileName; } catch { }
                            if (string.IsNullOrEmpty(path)) continue;

                            // Prefer true 64x64 / 128x128 shell icon for razor-sharp rendering
                            BitmapSource hd = TryGetHighResShellIcon(path, 64);
                            if (hd != null) return hd;

                            using (Icon ico = Icon.ExtractAssociatedIcon(path))
                            {
                                if (ico == null) continue;
                                using (Bitmap bmp = ico.ToBitmap())
                                {
                                    IntPtr hBmp = bmp.GetHbitmap();
                                    try
                                    {
                                        BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                                            hBmp,
                                            IntPtr.Zero,
                                            Int32Rect.Empty,
                                            BitmapSizeOptions.FromEmptyOptions());
                                        src.Freeze();
                                        return src;
                                    }
                                    finally
                                    {
                                        DeleteObject(hBmp);
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
                catch { }
                finally
                {
                    if (procs != null)
                    {
                        for (int j = 0; j < procs.Length; j++)
                        {
                            try { procs[j].Dispose(); } catch { }
                        }
                    }
                }
            }
            return null;
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        public static void TrimWorkingSet()
        {
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1));
                }
            }
            catch { }
        }

        public static void BringProcessWindowToFront(string[] processNames)
        {
            if (processNames == null || processNames.Length == 0) return;
            foreach (string name in processNames)
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(name);
                    try
                    {
                        foreach (Process p in procs)
                        {
                            IntPtr mainHwnd = p.MainWindowHandle;
                            if (mainHwnd != IntPtr.Zero && IsWindow(mainHwnd))
                            {
                                if (IsIconic(mainHwnd))
                                    ShowWindow(mainHwnd, SW_RESTORE);
                                SetForegroundWindow(mainHwnd);
                                return;
                            }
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
        }
    }
}
