using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace TaskbarMedia
{
    internal sealed class TaskbarWidgetWindow : Window
    {
        private readonly MediaController _controller;
        private readonly AppSettings _settings;
        private readonly SpotifyBridge _spotifyBridge;

        private Border _rootPill;
        private Grid _contentClipGrid;
        private Border _artHolder;
        private Image _artImage;
        private Path _artFallbackIcon;
        private TextBlock _titleText;
        private TextBlock _artistText;
        private Border _prevBtn;
        private Border _playPauseBtn;
        private Path _playPausePath;
        private Border _nextBtn;
        private Rectangle _progressBar;
        private Grid _infoArea;

        private IntPtr _hwnd = IntPtr.Zero;
        private HwndSource _hwndSource;
        private uint _taskbarCreatedMsg;
        private DispatcherTimer _anchorTimer;
        private DispatcherTimer _hoverOpenTimer;
        private bool _isVisibleTarget;
        private bool _currentlyShown;
        private bool _hasActiveMedia;
        private Color _currentAccent = ColorExtractor.DefaultPink;
        private string _lastAppliedVisualKey = "";
        private MediaSnapshot _lastSnapshot = MediaSnapshot.Empty();
        private double _lastDpiScale = 1.0;

        public event Action ToggleFlyoutRequested;
        public event Action HoverOpenFlyoutRequested;
        public event Func<IntPtr> GetFlyoutHandle;
        public event Func<bool> IsFlyoutOpen;
        public ContextMenu SharedContextMenu;

        public IntPtr Handle { get { return _hwnd; } }

        public TaskbarWidgetWindow(MediaController controller, AppSettings settings, SpotifyBridge spotifyBridge)
        {
            _controller = controller;
            _settings = settings;
            _spotifyBridge = spotifyBridge;

            Title = "TaskbarMediaWidget";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            Width = _settings.WidgetWidth;
            Height = 38;
            Opacity = 0;

            BuildUi();

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            MouseWheel += OnMouseWheel;
            MouseRightButtonUp += OnRightClick;

            _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");

            _anchorTimer = new DispatcherTimer();
            _anchorTimer.Interval = TimeSpan.FromMilliseconds(350);
            _anchorTimer.Tick += OnAnchorTick;

            _hoverOpenTimer = new DispatcherTimer();
            _hoverOpenTimer.Interval = TimeSpan.FromMilliseconds(1000);
            _hoverOpenTimer.Tick += OnHoverOpenTick;
        }

        private void OnHoverOpenTick(object sender, EventArgs e)
        {
            _hoverOpenTimer.Stop();
            if (!_hasActiveMedia || !_isVisibleTarget) return;
            if (!_artHolder.IsMouseOver && !_infoArea.IsMouseOver) return;
            if (IsFlyoutOpen != null && IsFlyoutOpen()) return;
            if (HoverOpenFlyoutRequested != null)
                HoverOpenFlyoutRequested();
        }

        private void BuildUi()
        {
            _rootPill = new Border();
            _rootPill.CornerRadius = new CornerRadius(9);
            _rootPill.Background = new SolidColorBrush(Color.FromArgb(0xDC, 0x16, 0x14, 0x1A));
            _rootPill.BorderThickness = new Thickness(1);
            _rootPill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            _rootPill.SnapsToDevicePixels = true;

            _contentClipGrid = new Grid();
            _rootPill.Child = _contentClipGrid;

            // Clip inner progress bar & content to rounded pill corners
            _rootPill.SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                if (e.NewSize.Width > 2 && e.NewSize.Height > 2)
                {
                    _contentClipGrid.Clip = new RectangleGeometry(
                        new Rect(0, 0, e.NewSize.Width - 2, e.NewSize.Height - 2), 8, 8);
                }
            };

            // Hover highlight on border (expand timer is attached only to album art & center info area)
            _rootPill.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                _rootPill.Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x1E, 0x1A, 0x24));
                _rootPill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            };
            _rootPill.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                _hoverOpenTimer.Stop();
                _rootPill.Background = new SolidColorBrush(Color.FromArgb(0xDC, 0x16, 0x14, 0x1A));
                _rootPill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            };

            // Main horizontal layout
            Grid row = new Grid();
            row.Margin = new Thickness(5, 0, 5, 1);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Art
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Text
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Controls
            _contentClipGrid.Children.Add(row);

            // Album art thumbnail
            _artHolder = new Border();
            _artHolder.Width = 28;
            _artHolder.Height = 28;
            _artHolder.CornerRadius = new CornerRadius(6);
            _artHolder.Background = new SolidColorBrush(Color.FromArgb(0x30, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            _artHolder.VerticalAlignment = VerticalAlignment.Center;
            _artHolder.Cursor = Cursors.Hand;
            _artHolder.Clip = new RectangleGeometry(new Rect(0, 0, 28, 28), 6, 6);
            _artHolder.Margin = new Thickness(0, 0, 8, 0);

            Grid artInner = new Grid();
            _artFallbackIcon = new Path();
            _artFallbackIcon.Data = UiHelpers.MusicNoteGeometry;
            _artFallbackIcon.Stroke = new SolidColorBrush(_currentAccent);
            _artFallbackIcon.Fill = new SolidColorBrush(_currentAccent);
            _artFallbackIcon.StrokeThickness = 1.4;
            _artFallbackIcon.Width = 14;
            _artFallbackIcon.Height = 14;
            _artFallbackIcon.Stretch = Stretch.Uniform;
            _artFallbackIcon.HorizontalAlignment = HorizontalAlignment.Center;
            _artFallbackIcon.VerticalAlignment = VerticalAlignment.Center;
            artInner.Children.Add(_artFallbackIcon);

            _artImage = new Image();
            _artImage.Stretch = Stretch.UniformToFill;
            RenderOptions.SetBitmapScalingMode(_artImage, BitmapScalingMode.HighQuality);
            artInner.Children.Add(_artImage);

            _artHolder.Child = artInner;
            _artHolder.MouseLeftButtonDown += OnInfoAreaClick;
            _artHolder.MouseEnter += OnExpandAreaMouseEnter;
            _artHolder.MouseLeave += OnExpandAreaMouseLeave;
            Grid.SetColumn(_artHolder, 0);
            row.Children.Add(_artHolder);

            // Title & artist area (clickable to expand flyout)
            _infoArea = new Grid();
            _infoArea.Background = Brushes.Transparent;
            _infoArea.Cursor = Cursors.Hand;
            _infoArea.VerticalAlignment = VerticalAlignment.Center;
            _infoArea.Margin = new Thickness(0, 0, 6, 0);
            _infoArea.MouseLeftButtonDown += OnInfoAreaClick;
            _infoArea.MouseEnter += OnExpandAreaMouseEnter;
            _infoArea.MouseLeave += OnExpandAreaMouseLeave;

            StackPanel textStack = new StackPanel();
            textStack.VerticalAlignment = VerticalAlignment.Center;

            _titleText = new TextBlock();
            _titleText.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            _titleText.FontSize = 11.5;
            _titleText.FontWeight = FontWeights.SemiBold;
            _titleText.Foreground = Brushes.White;
            _titleText.TextTrimming = TextTrimming.CharacterEllipsis;
            _titleText.Text = "";
            textStack.Children.Add(_titleText);

            _artistText = new TextBlock();
            _artistText.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            _artistText.FontSize = 10.0;
            _artistText.FontWeight = FontWeights.Medium;
            _artistText.Foreground = new SolidColorBrush(_currentAccent);
            _artistText.TextTrimming = TextTrimming.CharacterEllipsis;
            _artistText.Margin = new Thickness(0, -1, 0, 0);
            _artistText.Text = "";
            textStack.Children.Add(_artistText);

            _infoArea.Children.Add(textStack);
            Grid.SetColumn(_infoArea, 1);
            row.Children.Add(_infoArea);

            // Playback buttons
            StackPanel controls = new StackPanel();
            controls.Orientation = Orientation.Horizontal;
            controls.VerticalAlignment = VerticalAlignment.Center;

            _prevBtn = UiHelpers.CreateIconButton(
                24, UiHelpers.PrevBarGeometry, 11, new SolidColorBrush(_currentAccent),
                false, Brushes.Transparent, "Anterior",
                delegate() { _controller.SkipPrevious(); });
            _prevBtn.Margin = new Thickness(0, 0, 2, 0);
            controls.Children.Add(_prevBtn);

            _playPauseBtn = UiHelpers.CreateIconButton(
                26, UiHelpers.PauseGeometry, 13, new SolidColorBrush(_currentAccent),
                false, Brushes.Transparent, "Reproducir / Pausar",
                delegate() { _controller.TogglePlayPause(); });
            _playPausePath = (Path)_playPauseBtn.Child;
            _playPauseBtn.Margin = new Thickness(0, 0, 2, 0);
            controls.Children.Add(_playPauseBtn);

            _nextBtn = UiHelpers.CreateIconButton(
                24, UiHelpers.NextBarGeometry, 11, new SolidColorBrush(_currentAccent),
                false, Brushes.Transparent, "Siguiente",
                delegate() { _controller.SkipNext(); });
            controls.Children.Add(_nextBtn);

            Grid.SetColumn(controls, 2);
            row.Children.Add(controls);

            // Ultra-thin accent progress bar along the bottom edge
            _progressBar = new Rectangle();
            _progressBar.Height = 2.5;
            _progressBar.Margin = new Thickness(8, 0, 8, 0);
            _progressBar.RadiusX = 1.25;
            _progressBar.RadiusY = 1.25;
            _progressBar.HorizontalAlignment = HorizontalAlignment.Left;
            _progressBar.VerticalAlignment = VerticalAlignment.Bottom;
            _progressBar.Fill = new SolidColorBrush(_currentAccent);
            _progressBar.Width = 0;
            _progressBar.IsHitTestVisible = false;
            _contentClipGrid.Children.Add(_progressBar);

            Content = _rootPill;
        }

        private void OnExpandAreaMouseEnter(object sender, MouseEventArgs e)
        {
            if (_hasActiveMedia && (IsFlyoutOpen == null || !IsFlyoutOpen()))
            {
                _hoverOpenTimer.Stop();
                _hoverOpenTimer.Start();
            }
        }

        private void OnExpandAreaMouseLeave(object sender, MouseEventArgs e)
        {
            if (!_artHolder.IsMouseOver && !_infoArea.IsMouseOver)
            {
                _hoverOpenTimer.Stop();
            }
        }

        private void OnInfoAreaClick(object sender, MouseButtonEventArgs e)
        {
            _hoverOpenTimer.Stop();
            if (e.ClickCount >= 2)
            {
                _controller.BringActiveAppToFront();
            }
            else if (ToggleFlyoutRequested != null)
            {
                ToggleFlyoutRequested();
            }
            e.Handled = true;
        }

        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_lastSnapshot.HasMedia) return;
            float delta = e.Delta > 0 ? 0.05f : -0.05f;
            if (_spotifyBridge != null)
            {
                string src = ResolveWheelBridgeSource(_lastSnapshot.SourceName);
                float bVol;
                bool bMuted;
                if (src != null && _spotifyBridge.TryGetVolume(src, out bVol, out bMuted))
                {
                    _spotifyBridge.SetVolume(src, bVol + delta);
                    return;
                }
            }
            AudioVolume.VolumeInfo vol = AudioVolume.GetVolume(_lastSnapshot.ProcessNames);
            AudioVolume.SetVolume(_lastSnapshot.ProcessNames, vol.Level + delta);
        }

        private string ResolveWheelBridgeSource(string sourceName)
        {
            if (string.IsNullOrEmpty(sourceName) || _spotifyBridge == null) return null;
            if (sourceName == "Spotify")
            {
                if (_spotifyBridge.IsSourceConnected(SpotifyBridge.SourceSpotify)) return SpotifyBridge.SourceSpotify;
                if (_spotifyBridge.IsSourceConnected(SpotifyBridge.SourceBrowser)) return SpotifyBridge.SourceBrowser;
                return null;
            }
            if (_spotifyBridge.IsSourceConnected(SpotifyBridge.SourceBrowser))
                return SpotifyBridge.SourceBrowser;
            return null;
        }

        private void OnRightClick(object sender, MouseButtonEventArgs e)
        {
            if (SharedContextMenu != null)
            {
                SharedContextMenu.PlacementTarget = _rootPill;
                SharedContextMenu.IsOpen = true;
                e.Handled = true;
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyOverlayWindowStyles(_hwnd, true);
            NativeMethods.SetTaskbarOwner(_hwnd);
            _hwndSource = HwndSource.FromHwnd(_hwnd);
            if (_hwndSource != null)
                _hwndSource.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
            {
                NativeMethods.SetTaskbarOwner(_hwnd);
                RepositionOnTaskbar();
            }
            return IntPtr.Zero;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            RepositionOnTaskbar();
            _anchorTimer.Start();
            // Stay hidden until media is detected
            Hide();
        }

        public void ApplySnapshot(MediaSnapshot snap)
        {
            _lastSnapshot = snap;
            _hasActiveMedia = snap != null && snap.HasMedia;

            if (_hasActiveMedia)
            {
                Color resolvedAccent = ColorExtractor.ResolveAccent(snap.ExtractedAccent, _settings.AccentMode);
                string visualKey = string.Format("{0}|{1}|{2}|{3}|{4}|{5}",
                    snap.SourceName, snap.Title, snap.Artist, snap.IsPlaying ? 1 : 0,
                    resolvedAccent.ToString(), snap.AlbumArt != null ? 1 : 0);

                if (visualKey != _lastAppliedVisualKey)
                {
                    _lastAppliedVisualKey = visualKey;
                    _currentAccent = resolvedAccent;
                    Color iconFg = ColorExtractor.GetContrastTextColor(_currentAccent);

                    SolidColorBrush accentBrush = new SolidColorBrush(_currentAccent);
                    accentBrush.Freeze();
                    SolidColorBrush iconFgBrush = new SolidColorBrush(iconFg);
                    iconFgBrush.Freeze();
                    SolidColorBrush artBgBrush = new SolidColorBrush(Color.FromArgb(0x30, _currentAccent.R, _currentAccent.G, _currentAccent.B));
                    artBgBrush.Freeze();
                    SolidColorBrush borderBrush = new SolidColorBrush(Color.FromArgb(
                        _rootPill.IsMouseOver ? (byte)0x80 : (byte)0x40,
                        _currentAccent.R, _currentAccent.G, _currentAccent.B));
                    borderBrush.Freeze();

                    _titleText.Text = snap.Title;
                    _artistText.Text = snap.Artist;
                    _artistText.Foreground = accentBrush;

                    _rootPill.BorderBrush = borderBrush;

                    _artHolder.Background = artBgBrush;
                    _artFallbackIcon.Stroke = accentBrush;
                    _artFallbackIcon.Fill = accentBrush;

                    if (snap.AlbumArt != null)
                    {
                        _artImage.Source = snap.AlbumArt;
                        _artFallbackIcon.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        _artImage.Source = null;
                        _artFallbackIcon.Visibility = Visibility.Visible;
                    }

                    _playPauseBtn.Background = Brushes.Transparent;
                    _playPausePath.Data = snap.IsPlaying ? UiHelpers.PauseGeometry : UiHelpers.PlayGeometry;
                    _playPausePath.Fill = accentBrush;

                    ((Path)_prevBtn.Child).Fill = accentBrush;
                    ((Path)_nextBtn.Child).Fill = accentBrush;

                    _progressBar.Fill = accentBrush;
                }

                UpdateProgressBar();
                RepositionOnTaskbar();
            }
            else
            {
                _lastAppliedVisualKey = "";
            }

            EvaluateVisibility();
        }

        public void RefreshThemeAndSize()
        {
            if (_lastSnapshot != null && _lastSnapshot.HasMedia)
            {
                ApplySnapshot(_lastSnapshot);
            }
            RepositionOnTaskbar();
            EvaluateVisibility();
        }

        public void UpdateProgressBar()
        {
            if (!_hasActiveMedia) return;
            TimeSpan dur = _lastSnapshot.GetDuration();
            double ratio = 0;
            if (dur > TimeSpan.Zero)
            {
                TimeSpan pos = _lastSnapshot.GetInterpolatedPosition();
                ratio = Math.Max(0.0, Math.Min(1.0, pos.TotalSeconds / dur.TotalSeconds));
            }
            double maxW = Math.Max(0, Width - 18);
            _progressBar.Width = maxW * ratio;
        }

        public Rect GetWidgetBoundsDip()
        {
            return new Rect(Left, Top, Width, Height);
        }

        public void RepositionOnTaskbar()
        {
            RECT tb;
            double dpi;
            if (!NativeMethods.TryGetTaskbarRect(out tb, out dpi))
                return;

            _lastDpiScale = dpi;
            double tbLeftDip = tb.Left / dpi;
            double tbTopDip = tb.Top / dpi;
            double tbRightDip = tb.Right / dpi;
            double tbWidthDip = tb.Width / dpi;
            double tbHeightDip = tb.Height / dpi;

            string pos = NativeMethods.ResolveEffectivePosition(_settings.WidgetPosition);

            // Adapt height cleanly for both Windows 10 (40px) and Windows 11 (48px) taskbars
            double marginV = tbHeightDip <= 42.0 ? 6.0 : 10.0;
            double targetH = Math.Max(30.0, Math.Min(40.0, tbHeightDip - marginV));

            double maxAllowedWidth;
            if (pos == "left")
                maxAllowedWidth = Math.Max(190.0, Math.Min(400.0, (tbWidthDip * 0.5) - 270.0));
            else
                maxAllowedWidth = Math.Max(190.0, Math.Min(400.0, tbWidthDip * 0.4));

            double targetW = Math.Min(_settings.WidgetWidth, maxAllowedWidth);

            double targetLeft;
            if (pos == "center")
            {
                targetLeft = tbLeftDip + (tbWidthDip - targetW) / 2.0;
            }
            else if (pos == "right")
            {
                RECT trayRect;
                if (NativeMethods.TryGetTrayNotifyRect(out trayRect))
                {
                    targetLeft = (trayRect.Left / dpi) - targetW - 8.0;
                }
                else
                {
                    targetLeft = tbRightDip - targetW - 220.0;
                }
            }
            else
            {
                targetLeft = tbLeftDip + 8.0;
            }

            // Clamp safely within taskbar bounds
            if (targetLeft < tbLeftDip + 4.0) targetLeft = tbLeftDip + 4.0;
            if (targetLeft + targetW > tbRightDip - 4.0) targetLeft = tbRightDip - targetW - 4.0;

            double targetTop = tbTopDip + (tbHeightDip - targetH) / 2.0;

            if (Math.Abs(Width - targetW) > 0.5) Width = targetW;
            if (Math.Abs(Height - targetH) > 0.5) Height = targetH;
            if (Math.Abs(Left - targetLeft) > 0.5) Left = targetLeft;
            if (Math.Abs(Top - targetTop) > 0.5) Top = targetTop;
        }

        private void OnAnchorTick(object sender, EventArgs e)
        {
            if (_hasActiveMedia)
                UpdateProgressBar();
            EvaluateVisibility();
        }

        public void EvaluateVisibility()
        {
            RECT tb;
            double dpi;
            bool hasTaskbar = NativeMethods.TryGetTaskbarRect(out tb, out dpi);
            bool taskbarHidden = !hasTaskbar || NativeMethods.IsTaskbarHiddenOrAutoHidden(tb);

            IntPtr flyoutHwnd = GetFlyoutHandle != null ? GetFlyoutHandle() : IntPtr.Zero;
            bool fullscreen = NativeMethods.IsFullscreenAppOnPrimaryMonitor(_hwnd, flyoutHwnd);

            bool shouldShow = _hasActiveMedia && !_settings.ManuallyHidden && !taskbarHidden && !fullscreen;

            if (shouldShow)
            {
                RepositionOnTaskbar();
                if (!_isVisibleTarget)
                {
                    _isVisibleTarget = true;
                    if (!IsVisible)
                    {
                        Opacity = 0;
                        Show();
                    }
                    _currentlyShown = true;
                    DoubleAnimation fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(180));
                    fadeIn.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                    BeginAnimation(OpacityProperty, fadeIn);
                }
                if (_currentlyShown && _hwnd != IntPtr.Zero)
                {
                    NativeMethods.EnsureAboveTaskbar(_hwnd);
                }
            }
            else
            {
                if (_isVisibleTarget || IsVisible)
                {
                    _isVisibleTarget = false;
                    DoubleAnimation fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160));
                    fadeOut.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn };
                    fadeOut.Completed += delegate(object s, EventArgs args)
                    {
                        if (!_isVisibleTarget)
                        {
                            _currentlyShown = false;
                            Hide();
                        }
                    };
                    BeginAnimation(OpacityProperty, fadeOut);
                }
            }
        }

        public void ShutdownClean()
        {
            _anchorTimer.Stop();
            _hoverOpenTimer.Stop();
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
            Close();
        }
    }
}
