using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("TaskbarMedia")]
[assembly: AssemblyDescription("Controles multimedia para la barra de tareas de Windows 11")]
[assembly: AssemblyProduct("TaskbarMedia")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace TaskbarMedia
{
    internal sealed class Program
    {
        private static Mutex _singleInstanceMutex;
        private static Application _app;
        private static AppSettings _settings;
        private static MediaController _controller;
        private static SpotifyBridge _spotifyBridge;
        private static TaskbarWidgetWindow _widget;
        private static FlyoutCardWindow _flyout;
        private static Forms.NotifyIcon _trayIcon;
        private static System.Drawing.Icon _appIcon;
        private static MediaSnapshot _latestSnapshot = MediaSnapshot.Empty();
        private static bool _shuttingDown;

        [STAThread]
        public static void Main(string[] args)
        {
            NativeMethods.EnablePerMonitorDpi();

            // Enable TLS 1.2 for .NET Framework 4.x standalone executables (required for Spotify CDN album art)
            // Keep HTTP/TLS idle connection pool tight so handles don't accumulate over hours
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |=
                    (System.Net.SecurityProtocolType)3072 | (System.Net.SecurityProtocolType)768;
                System.Net.ServicePointManager.DefaultConnectionLimit = 4;
                System.Net.ServicePointManager.MaxServicePointIdleTime = 5000;
            }
            catch { }

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, @"Local\TaskbarMediaWidget_SingleInstance_v1", out createdNew);
            if (!createdNew)
            {
                return;
            }

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                AppSettings.LogError("UnhandledException", e.ExceptionObject as Exception);
            };

            try
            {
                // Lean software rendering: identical visuals for tiny taskbar widget with much lower RAM & handles
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

                _settings = AppSettings.Load();

                _app = new Application();
                _app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                _app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                {
                    AppSettings.LogError("DispatcherUnhandledException", e.Exception);
                    e.Handled = true;
                };

                _controller = new MediaController();
                _spotifyBridge = new SpotifyBridge();
                _spotifyBridge.Start();
                _widget = new TaskbarWidgetWindow(_controller, _settings, _spotifyBridge);
                _flyout = new FlyoutCardWindow(_controller, _settings, _spotifyBridge);

                _widget.GetFlyoutHandle += delegate() { return _flyout != null ? _flyout.Handle : IntPtr.Zero; };
                _widget.IsFlyoutOpen += delegate() { return _flyout != null && _flyout.IsCardOpen; };
                _widget.ToggleFlyoutRequested += delegate()
                {
                    _flyout.ToggleNearWidget(_widget.GetWidgetBoundsDip());
                };
                _widget.HoverOpenFlyoutRequested += delegate()
                {
                    _flyout.ShowNearWidget(_widget.GetWidgetBoundsDip(), true);
                };
                _flyout.IsCursorOverWidget = delegate() { return _widget != null && _widget.IsMouseOver; };
                _widget.SharedContextMenu = BuildWpfContextMenu();
                _flyout.SharedContextMenu = _widget.SharedContextMenu;

                _controller.SnapshotChanged += OnSnapshotChanged;

                SetupTrayIcon();

                // Initialize WPF windows
                _widget.Show();
                _widget.Hide();
                _controller.Start();

                // Reclaim one-time JIT/startup allocations cleanly
                System.Threading.Tasks.Task.Run(delegate()
                {
                    Thread.Sleep(2500);
                    try
                    {
                        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
                        GC.WaitForPendingFinalizers();
                        NativeMethods.TrimWorkingSet();
                    }
                    catch { }
                });

                _app.Run();
            }
            catch (Exception ex)
            {
                AppSettings.LogError("Main", ex);
            }
            finally
            {
                Cleanup();
            }
        }

        private static void OnSnapshotChanged(MediaSnapshot snap)
        {
            if (_shuttingDown || _app == null) return;
            _app.Dispatcher.BeginInvoke(new Action(delegate()
            {
                if (_shuttingDown) return;
                _latestSnapshot = snap;
                _widget.ApplySnapshot(snap);
                _flyout.ApplySnapshot(snap);
                UpdateTrayTooltip(snap);
            }));
        }

        private static void SetupTrayIcon()
        {
            _appIcon = AppSettings.CreateTrayIcon();
            _trayIcon = new Forms.NotifyIcon();
            _trayIcon.Icon = _appIcon;
            _trayIcon.Text = "TaskbarMedia — Esperando multimedia";
            _trayIcon.Visible = true;

            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
            menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                PopulateWinFormsMenu(menu);
            };
            _trayIcon.ContextMenuStrip = menu;

            _trayIcon.MouseClick += delegate(object s, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    _app.Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (_latestSnapshot.HasMedia)
                            _flyout.ToggleNearWidget(_widget.GetWidgetBoundsDip());
                    }));
                }
            };
        }

        private static void UpdateTrayTooltip(MediaSnapshot snap)
        {
            if (_trayIcon == null) return;
            string text;
            if (snap != null && snap.HasMedia)
            {
                text = snap.SourceName + ": " + snap.Title;
                if (!string.IsNullOrEmpty(snap.Artist))
                    text += " — " + snap.Artist;
            }
            else
            {
                text = "TaskbarMedia — Sin multimedia abierta";
            }
            if (text.Length > 63) text = text.Substring(0, 60) + "...";
            try { _trayIcon.Text = text; } catch { }
        }

        private static void PopulateWinFormsMenu(Forms.ContextMenuStrip menu)
        {
            menu.Items.Clear();

            Forms.ToolStripMenuItem openPanel = new Forms.ToolStripMenuItem("Abrir panel expandido");
            openPanel.Enabled = _latestSnapshot.HasMedia;
            openPanel.Font = new System.Drawing.Font(openPanel.Font, System.Drawing.FontStyle.Bold);
            openPanel.Click += delegate(object s, EventArgs e)
            {
                _app.Dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_latestSnapshot.HasMedia)
                        _flyout.ShowNearWidget(_widget.GetWidgetBoundsDip());
                }));
            };
            menu.Items.Add(openPanel);

            // Session switcher submenu
            if (_latestSnapshot.Sessions != null && _latestSnapshot.Sessions.Count > 1)
            {
                Forms.ToolStripMenuItem switchMenu = new Forms.ToolStripMenuItem("Cambiar reproductor");
                for (int i = 0; i < _latestSnapshot.Sessions.Count; i++)
                {
                    MediaSessionItem item = _latestSnapshot.Sessions[i];
                    string label = item.DisplayName;
                    if (!string.IsNullOrEmpty(item.Title))
                        label += " — " + (item.Title.Length > 28 ? item.Title.Substring(0, 25) + "..." : item.Title);
                    if (item.IsPlaying) label = "▶ " + label;

                    Forms.ToolStripMenuItem mi = new Forms.ToolStripMenuItem(label);
                    mi.Checked = (i == _latestSnapshot.ActiveSessionIndex);
                    string targetId = item.AppId;
                    mi.Click += delegate(object s, EventArgs e) { _controller.SelectSession(targetId); };
                    switchMenu.DropDownItems.Add(mi);
                }
                menu.Items.Add(switchMenu);
            }

            menu.Items.Add(new Forms.ToolStripSeparator());

            // Accent color submenu
            Forms.ToolStripMenuItem colorMenu = new Forms.ToolStripMenuItem("Color de acento");
            AddColorOption(colorMenu, "Dinámico (según carátula)", "dynamic");
            AddColorOption(colorMenu, "Rosa", "pink");
            AddColorOption(colorMenu, "Verde Spotify", "green");
            AddColorOption(colorMenu, "Cian", "blue");
            AddColorOption(colorMenu, "Violeta", "purple");
            menu.Items.Add(colorMenu);

            // Flyout style submenu
            Forms.ToolStripMenuItem styleMenu = new Forms.ToolStripMenuItem("Estilo del panel");
            AddFlyoutStyleOption(styleMenu, "Amplio (vertical)", "portrait");
            AddFlyoutStyleOption(styleMenu, "Compacto (horizontal)", "compact");
            menu.Items.Add(styleMenu);

            // Position submenu
            string autoLabel = GetAutoPositionMenuLabel();
            Forms.ToolStripMenuItem posMenu = new Forms.ToolStripMenuItem("Posición en barra");
            AddPositionOption(posMenu, autoLabel, "auto");
            AddPositionOption(posMenu, "Izquierda", "left");
            AddPositionOption(posMenu, "Centro", "center");
            AddPositionOption(posMenu, "Derecha", "right");
            menu.Items.Add(posMenu);

            // Width submenu
            Forms.ToolStripMenuItem sizeMenu = new Forms.ToolStripMenuItem("Tamaño en barra");
            AddSizeOption(sizeMenu, "Compacto (240 px)", 240);
            AddSizeOption(sizeMenu, "Normal (292 px)", 292);
            AddSizeOption(sizeMenu, "Amplio (348 px)", 348);
            menu.Items.Add(sizeMenu);

            // Visibility toggle
            Forms.ToolStripMenuItem visItem = new Forms.ToolStripMenuItem(
                _settings.ManuallyHidden ? "Mostrar en barra" : "Ocultar temporalmente");
            visItem.Click += delegate(object s, EventArgs e)
            {
                _settings.ManuallyHidden = !_settings.ManuallyHidden;
                _app.Dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_settings.ManuallyHidden) _flyout.HideCard();
                    _widget.EvaluateVisibility();
                }));
            };
            menu.Items.Add(visItem);

            // Auto-start with Windows
            string exePath = Assembly.GetExecutingAssembly().Location;
            Forms.ToolStripMenuItem autoStart = new Forms.ToolStripMenuItem("Iniciar con Windows");
            autoStart.Checked = AppSettings.IsAutoStartEnabled();
            autoStart.Click += delegate(object s, EventArgs e)
            {
                bool enable = !AppSettings.IsAutoStartEnabled();
                AppSettings.SetAutoStart(enable, exePath);
            };
            menu.Items.Add(autoStart);

            menu.Items.Add(new Forms.ToolStripSeparator());

            Forms.ToolStripMenuItem exitItem = new Forms.ToolStripMenuItem("Salir");
            exitItem.Click += delegate(object s, EventArgs e) { RequestExit(); };
            menu.Items.Add(exitItem);
        }

        private static void AddColorOption(Forms.ToolStripMenuItem parent, string label, string mode)
        {
            Forms.ToolStripMenuItem mi = new Forms.ToolStripMenuItem(label);
            mi.Checked = (_settings.AccentMode == mode);
            mi.Click += delegate(object s, EventArgs e)
            {
                _settings.AccentMode = mode;
                _settings.Save();
                _app.Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _widget.RefreshThemeAndSize();
                    _flyout.ApplySnapshot(_latestSnapshot);
                }));
            };
            parent.DropDownItems.Add(mi);
        }

        private static void AddFlyoutStyleOption(Forms.ToolStripMenuItem parent, string label, string style)
        {
            Forms.ToolStripMenuItem mi = new Forms.ToolStripMenuItem(label);
            mi.Checked = (_settings.FlyoutStyle == style);
            mi.Click += delegate(object s, EventArgs e)
            {
                _settings.FlyoutStyle = style;
                _settings.Save();
                _app.Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _flyout.ApplyLayoutStyle();
                }));
            };
            parent.DropDownItems.Add(mi);
        }

        private static string GetAutoPositionMenuLabel()
        {
            string detected = NativeMethods.DetectAutoWidgetPosition();
            string name = detected == "center" ? "Centro" : "Izquierda";
            return "Automático (" + name + ")";
        }

        private static void AddPositionOption(Forms.ToolStripMenuItem parent, string label, string position)
        {
            Forms.ToolStripMenuItem mi = new Forms.ToolStripMenuItem(label);
            mi.Checked = (_settings.WidgetPosition == position);
            mi.Click += delegate(object s, EventArgs e)
            {
                _settings.WidgetPosition = position;
                _settings.Save();
                _app.Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _flyout.HideCard();
                    _widget.RefreshThemeAndSize();
                }));
            };
            parent.DropDownItems.Add(mi);
        }

        private static void AddSizeOption(Forms.ToolStripMenuItem parent, string label, int width)
        {
            Forms.ToolStripMenuItem mi = new Forms.ToolStripMenuItem(label);
            mi.Checked = (_settings.WidgetWidth == width);
            mi.Click += delegate(object s, EventArgs e)
            {
                _settings.WidgetWidth = width;
                _settings.Save();
                _app.Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _widget.RefreshThemeAndSize();
                }));
            };
            parent.DropDownItems.Add(mi);
        }

        private static ContextMenu BuildWpfContextMenu()
        {
            ContextMenu cm = new ContextMenu();
            cm.Opened += delegate(object s, RoutedEventArgs e)
            {
                cm.Items.Clear();

                MenuItem openPanel = new MenuItem { Header = "Abrir panel expandido", IsEnabled = _latestSnapshot.HasMedia };
                openPanel.FontWeight = FontWeights.SemiBold;
                openPanel.Click += delegate(object o, RoutedEventArgs ev) { _flyout.ShowNearWidget(_widget.GetWidgetBoundsDip()); };
                cm.Items.Add(openPanel);

                MenuItem openApp = new MenuItem { Header = "Ir a " + (_latestSnapshot.HasMedia ? _latestSnapshot.SourceName : "app"), IsEnabled = _latestSnapshot.HasMedia };
                openApp.Click += delegate(object o, RoutedEventArgs ev) { _controller.BringActiveAppToFront(); };
                cm.Items.Add(openApp);

                if (_latestSnapshot.Sessions != null && _latestSnapshot.Sessions.Count > 1)
                {
                    MenuItem switchMenu = new MenuItem { Header = "Cambiar reproductor" };
                    for (int i = 0; i < _latestSnapshot.Sessions.Count; i++)
                    {
                        MediaSessionItem item = _latestSnapshot.Sessions[i];
                        string label = item.DisplayName;
                        if (!string.IsNullOrEmpty(item.Title))
                            label += " — " + (item.Title.Length > 28 ? item.Title.Substring(0, 25) + "..." : item.Title);
                        if (item.IsPlaying) label = "▶ " + label;

                        MenuItem mi = new MenuItem { Header = label, IsChecked = (i == _latestSnapshot.ActiveSessionIndex) };
                        string targetId = item.AppId;
                        mi.Click += delegate(object o, RoutedEventArgs ev) { _controller.SelectSession(targetId); };
                        switchMenu.Items.Add(mi);
                    }
                    cm.Items.Add(switchMenu);
                }

                cm.Items.Add(new Separator());

                MenuItem colorMenu = new MenuItem { Header = "Color de acento" };
                AddWpfColorOption(colorMenu, "Dinámico (según carátula)", "dynamic");
                AddWpfColorOption(colorMenu, "Rosa", "pink");
                AddWpfColorOption(colorMenu, "Verde Spotify", "green");
                AddWpfColorOption(colorMenu, "Cian", "blue");
                AddWpfColorOption(colorMenu, "Violeta", "purple");
                cm.Items.Add(colorMenu);

                MenuItem styleMenu = new MenuItem { Header = "Estilo del panel" };
                AddWpfFlyoutStyleOption(styleMenu, "Amplio (vertical)", "portrait");
                AddWpfFlyoutStyleOption(styleMenu, "Compacto (horizontal)", "compact");
                cm.Items.Add(styleMenu);

                MenuItem posMenu = new MenuItem { Header = "Posición en barra" };
                AddWpfPositionOption(posMenu, GetAutoPositionMenuLabel(), "auto");
                AddWpfPositionOption(posMenu, "Izquierda", "left");
                AddWpfPositionOption(posMenu, "Centro", "center");
                AddWpfPositionOption(posMenu, "Derecha", "right");
                cm.Items.Add(posMenu);

                MenuItem sizeMenu = new MenuItem { Header = "Tamaño en barra" };
                AddWpfSizeOption(sizeMenu, "Compacto (240 px)", 240);
                AddWpfSizeOption(sizeMenu, "Normal (292 px)", 292);
                AddWpfSizeOption(sizeMenu, "Amplio (348 px)", 348);
                cm.Items.Add(sizeMenu);

                string exePath = Assembly.GetExecutingAssembly().Location;
                MenuItem autoStart = new MenuItem { Header = "Iniciar con Windows", IsChecked = AppSettings.IsAutoStartEnabled() };
                autoStart.Click += delegate(object o, RoutedEventArgs ev)
                {
                    AppSettings.SetAutoStart(!AppSettings.IsAutoStartEnabled(), exePath);
                };
                cm.Items.Add(autoStart);

                cm.Items.Add(new Separator());

                MenuItem hideItem = new MenuItem { Header = "Ocultar temporalmente" };
                hideItem.Click += delegate(object o, RoutedEventArgs ev)
                {
                    _settings.ManuallyHidden = true;
                    _flyout.HideCard();
                    _widget.EvaluateVisibility();
                };
                cm.Items.Add(hideItem);

                MenuItem exitItem = new MenuItem { Header = "Salir" };
                exitItem.Click += delegate(object o, RoutedEventArgs ev) { RequestExit(); };
                cm.Items.Add(exitItem);
            };
            return cm;
        }

        private static void AddWpfColorOption(MenuItem parent, string label, string mode)
        {
            MenuItem mi = new MenuItem { Header = label, IsChecked = (_settings.AccentMode == mode) };
            mi.Click += delegate(object o, RoutedEventArgs ev)
            {
                _settings.AccentMode = mode;
                _settings.Save();
                _widget.RefreshThemeAndSize();
                _flyout.ApplySnapshot(_latestSnapshot);
            };
            parent.Items.Add(mi);
        }

        private static void AddWpfFlyoutStyleOption(MenuItem parent, string label, string style)
        {
            MenuItem mi = new MenuItem { Header = label, IsChecked = (_settings.FlyoutStyle == style) };
            mi.Click += delegate(object o, RoutedEventArgs ev)
            {
                _settings.FlyoutStyle = style;
                _settings.Save();
                _flyout.ApplyLayoutStyle();
            };
            parent.Items.Add(mi);
        }

        private static void AddWpfPositionOption(MenuItem parent, string label, string position)
        {
            MenuItem mi = new MenuItem { Header = label, IsChecked = (_settings.WidgetPosition == position) };
            mi.Click += delegate(object o, RoutedEventArgs ev)
            {
                _settings.WidgetPosition = position;
                _settings.Save();
                _flyout.HideCard();
                _widget.RefreshThemeAndSize();
            };
            parent.Items.Add(mi);
        }

        private static void AddWpfSizeOption(MenuItem parent, string label, int width)
        {
            MenuItem mi = new MenuItem { Header = label, IsChecked = (_settings.WidgetWidth == width) };
            mi.Click += delegate(object o, RoutedEventArgs ev)
            {
                _settings.WidgetWidth = width;
                _settings.Save();
                _widget.RefreshThemeAndSize();
            };
            parent.Items.Add(mi);
        }

        private static void RequestExit()
        {
            if (_shuttingDown) return;
            _shuttingDown = true;
            _app.Dispatcher.BeginInvoke(new Action(delegate()
            {
                _app.Shutdown();
            }));
        }

        private static void Cleanup()
        {
            if (_spotifyBridge != null)
            {
                try { _spotifyBridge.Dispose(); } catch { }
                _spotifyBridge = null;
            }
            if (_controller != null)
            {
                try { _controller.Dispose(); } catch { }
                _controller = null;
            }
            if (_flyout != null)
            {
                try { _flyout.ShutdownClean(); } catch { }
                _flyout = null;
            }
            if (_widget != null)
            {
                try { _widget.ShutdownClean(); } catch { }
                _widget = null;
            }
            if (_trayIcon != null)
            {
                try
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
                catch { }
                _trayIcon = null;
            }
            if (_appIcon != null)
            {
                try { _appIcon.Dispose(); } catch { }
                _appIcon = null;
            }
            if (_singleInstanceMutex != null)
            {
                try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                try { _singleInstanceMutex.Dispose(); } catch { }
                _singleInstanceMutex = null;
            }
        }
    }
}
