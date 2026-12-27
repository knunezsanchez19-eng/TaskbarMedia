using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskbarMedia
{
    internal sealed class AppSettings
    {
        private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "TaskbarMediaWidget";

        public string AccentMode = "dynamic"; // dynamic, pink, green, blue, purple
        public int WidgetWidth = 292;         // 240, 292, 348
        public string WidgetPosition = "auto"; // auto, left, center, right
        public string FlyoutStyle = "portrait"; // compact, portrait
        public bool QueueOpen = false;
        public bool ManuallyHidden = false;

        private static string SettingsPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TaskbarMedia");
                return Path.Combine(dir, "settings.cfg");
            }
        }

        public static string LogPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TaskbarMedia");
                return Path.Combine(dir, "error.log");
            }
        }

        public static void LogError(string context, Exception ex)
        {
            try
            {
                string dir = Path.GetDirectoryName(LogPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}: {2}{3}",
                    DateTime.Now, context, ex != null ? ex.ToString() : "null", Environment.NewLine);
                File.AppendAllText(LogPath, line);
            }
            catch { }
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (!File.Exists(SettingsPath)) return s;
                string[] lines = File.ReadAllLines(SettingsPath);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (key == "AccentMode" && !string.IsNullOrEmpty(val))
                    {
                        s.AccentMode = val;
                    }
                    else if (key == "WidgetWidth")
                    {
                        int w;
                        if (int.TryParse(val, out w) && w >= 200 && w <= 460)
                            s.WidgetWidth = w;
                    }
                    else if (key == "WidgetPosition" && (val == "auto" || val == "left" || val == "center" || val == "right"))
                    {
                        s.WidgetPosition = val;
                    }
                    else if (key == "FlyoutStyle" && (val == "compact" || val == "portrait"))
                    {
                        s.FlyoutStyle = val;
                    }
                    else if (key == "QueueOpen")
                    {
                        s.QueueOpen = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(SettingsPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                List<string> lines = new List<string>();
                lines.Add("AccentMode=" + AccentMode);
                lines.Add("WidgetWidth=" + WidgetWidth);
                lines.Add("WidgetPosition=" + WidgetPosition);
                lines.Add("FlyoutStyle=" + FlyoutStyle);
                lines.Add("QueueOpen=" + (QueueOpen ? "true" : "false"));
                File.WriteAllLines(SettingsPath, lines.ToArray());
            }
            catch { }
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(RunValueName);
                    return val != null && val.ToString().Length > 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetAutoStart(bool enable, string exePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return;
                    if (enable)
                        key.SetValue(RunValueName, "\"" + exePath + "\"");
                    else
                        key.DeleteValue(RunValueName, false);
                }
            }
            catch { }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon CreateTrayIcon()
        {
            Bitmap bmp = new Bitmap(32, 32);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                // Rounded pink pill background
                using (GraphicsPath path = RoundedRect(new Rectangle(2, 2, 28, 28), 8))
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(244, 98, 194)))
                {
                    g.FillPath(bg, path);
                }

                // Three dark equalizer bars
                using (SolidBrush barBrush = new SolidBrush(Color.FromArgb(20, 18, 22)))
                {
                    using (GraphicsPath b1 = RoundedRect(new Rectangle(9, 13, 3, 10), 1))
                    using (GraphicsPath b2 = RoundedRect(new Rectangle(14, 8, 4, 15), 2))
                    using (GraphicsPath b3 = RoundedRect(new Rectangle(20, 11, 3, 12), 1))
                    {
                        g.FillPath(barBrush, b1);
                        g.FillPath(barBrush, b2);
                        g.FillPath(barBrush, b3);
                    }
                }
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using (Icon temp = Icon.FromHandle(hIcon))
                {
                    return (Icon)temp.Clone();
                }
            }
            finally
            {
                DestroyIcon(hIcon);
                bmp.Dispose();
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
