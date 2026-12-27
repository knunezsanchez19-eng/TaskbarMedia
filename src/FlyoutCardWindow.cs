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
    internal sealed class FlyoutCardWindow : Window
    {
        private readonly MediaController _controller;
        private readonly AppSettings _settings;
        private readonly SpotifyBridge _spotifyBridge;

        private Border _card;
        private RadialGradientBrush _glowBrush;
        private Border _artFrame;
        private Image _artImage;
        private Path _artFallback;
        private Border _eqBadge;
        private EqualizerBarsControl _eqBars;
        private TextBlock _titleText;
        private TextBlock _artistText;
        private Border _sourceChip;
        private TextBlock _sourceText;
        private Border _shuffleBtn;
        private Path _shufflePath;
        private Ellipse _shuffleDot;
        private Border _prevBtn;
        private Border _playPauseBtn;
        private Path _playPausePath;
        private Border _nextBtn;
        private Border _volIconBtn;
        private Path _volIconPath;
        private SleekSliderControl _volSlider;
        private WavyProgressControl _progressControl;
        private TextBlock _elapsedText;
        private TextBlock _remainingText;

        private IntPtr _hwnd = IntPtr.Zero;
        private DispatcherTimer _animTimer;
        private DateTime _lastTickUtc = DateTime.UtcNow;
        private DateTime _lastVolumePollUtc = DateTime.MinValue;
        private DateTime _suppressVolumePollUntilUtc = DateTime.MinValue;
        private DateTime _suppressShufflePollUntilUtc = DateTime.MinValue;
        private bool _isShuffleActive;
        private bool? _lastShuffleVisualState;
        private Color _lastShuffleAccent = Colors.Transparent;
        private bool? _lastVolMutedVisual;
        private int _lastElapsedSec = -1;
        private int _lastRemainingSec = -1;
        private MediaSnapshot _snapshot = MediaSnapshot.Empty();
        private Color _currentAccent = ColorExtractor.DefaultPink;
        private bool _isOpen;
        private bool _openedByHover;
        private DateTime _lastClosedUtc = DateTime.MinValue;
        private DateTime _mouseOutsideSinceUtc = DateTime.MinValue;

        public Func<bool> IsCursorOverWidget;

        public IntPtr Handle { get { return _hwnd; } }
        public bool IsCardOpen { get { return _isOpen; } }

        public FlyoutCardWindow(MediaController controller, AppSettings settings, SpotifyBridge spotifyBridge)
        {
            _controller = controller;
            _settings = settings;
            _spotifyBridge = spotifyBridge;

            Title = "TaskbarMediaFlyout";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            Width = 476; // Room for Spotify-only Shuffle button + margin for shadow
            Height = 194;
            Opacity = 0;

            BuildUi();

            SourceInitialized += OnSourceInitialized;
            Deactivated += OnDeactivated;
            KeyDown += OnKeyDown;

            _animTimer = new DispatcherTimer();
            _animTimer.Interval = TimeSpan.FromMilliseconds(50); // 20fps smooth equalizer, lean CPU
            _animTimer.Tick += OnAnimTick;
        }

        private void BuildUi()
        {
            Grid outer = new Grid();
            outer.Margin = new Thickness(6, 6, 6, 8);

            // Lightweight layered soft shadow (no heavy DropShadowEffect GPU buffer)
            Border shadowOuter = new Border();
            shadowOuter.CornerRadius = new CornerRadius(20);
            shadowOuter.Background = new SolidColorBrush(Color.FromArgb(0x22, 0x00, 0x00, 0x00));
            shadowOuter.Margin = new Thickness(-2, 2, -2, -2);
            shadowOuter.IsHitTestVisible = false;
            outer.Children.Add(shadowOuter);

            Border shadowInner = new Border();
            shadowInner.CornerRadius = new CornerRadius(19);
            shadowInner.Background = new SolidColorBrush(Color.FromArgb(0x36, 0x00, 0x00, 0x00));
            shadowInner.Margin = new Thickness(-1, 1, -1, -1);
            shadowInner.IsHitTestVisible = false;
            outer.Children.Add(shadowInner);

            _card = new Border();
            _card.CornerRadius = new CornerRadius(18);
            _card.BorderThickness = new Thickness(1);
            _card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));

            // Deep obsidian card background with ambient colored glow behind cover art
            _glowBrush = new RadialGradientBrush();
            _glowBrush.GradientOrigin = new Point(0.16, 0.42);
            _glowBrush.Center = new Point(0.16, 0.42);
            _glowBrush.RadiusX = 0.55;
            _glowBrush.RadiusY = 0.90;
            _glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFA, 0x34, 0x19, 0x2C), 0.0));
            _glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFA, 0x15, 0x12, 0x17), 0.62));
            _glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFA, 0x11, 0x0F, 0x13), 1.0));
            _card.Background = _glowBrush;

            Grid inner = new Grid();
            inner.Margin = new Thickness(16, 16, 16, 13);
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Main content row
            inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) }); // Gap
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Wavy progress bar
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Timestamps
            _card.Child = inner;

            // TOP ROW: Art | Title+Artist+Chip | Controls+Volume
            Grid topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(topRow, 0);
            inner.Children.Add(topRow);

            // Album Art + floating equalizer pill badge
            Grid artContainer = new Grid();
            artContainer.Width = 82;
            artContainer.Height = 82;
            artContainer.Margin = new Thickness(0, 0, 12, 0);
            artContainer.Cursor = Cursors.Hand;
            artContainer.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount >= 2)
                {
                    _controller.BringActiveAppToFront();
                    HideCard();
                }
            };

            _artFrame = new Border();
            _artFrame.Width = 76;
            _artFrame.Height = 76;
            _artFrame.HorizontalAlignment = HorizontalAlignment.Left;
            _artFrame.VerticalAlignment = VerticalAlignment.Top;
            _artFrame.CornerRadius = new CornerRadius(14);
            _artFrame.Background = new SolidColorBrush(Color.FromArgb(0x30, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            _artFrame.Clip = new RectangleGeometry(new Rect(0, 0, 76, 76), 14, 14);

            Grid artInner = new Grid();
            _artFallback = new Path();
            _artFallback.Data = UiHelpers.MusicNoteGeometry;
            _artFallback.Stroke = new SolidColorBrush(_currentAccent);
            _artFallback.Fill = new SolidColorBrush(_currentAccent);
            _artFallback.StrokeThickness = 1.6;
            _artFallback.Width = 28;
            _artFallback.Height = 28;
            _artFallback.Stretch = Stretch.Uniform;
            _artFallback.HorizontalAlignment = HorizontalAlignment.Center;
            _artFallback.VerticalAlignment = VerticalAlignment.Center;
            artInner.Children.Add(_artFallback);

            _artImage = new Image();
            _artImage.Stretch = Stretch.UniformToFill;
            RenderOptions.SetBitmapScalingMode(_artImage, BitmapScalingMode.HighQuality);
            artInner.Children.Add(_artImage);

            _artFrame.Child = artInner;
            artContainer.Children.Add(_artFrame);

            // Signature floating rounded-square badge with animated equalizer bars
            _eqBadge = new Border();
            _eqBadge.Width = 26;
            _eqBadge.Height = 26;
            _eqBadge.CornerRadius = new CornerRadius(8);
            _eqBadge.Background = new SolidColorBrush(_currentAccent);
            _eqBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x16, 0x13, 0x19));
            _eqBadge.BorderThickness = new Thickness(2.5);
            _eqBadge.HorizontalAlignment = HorizontalAlignment.Right;
            _eqBadge.VerticalAlignment = VerticalAlignment.Bottom;

            _eqBars = new EqualizerBarsControl();
            _eqBars.Width = 13;
            _eqBars.Height = 13;
            _eqBadge.Child = _eqBars;
            artContainer.Children.Add(_eqBadge);

            Grid.SetColumn(artContainer, 0);
            topRow.Children.Add(artContainer);

            // Title, Artist, Source Chip
            StackPanel meta = new StackPanel();
            meta.VerticalAlignment = VerticalAlignment.Center;
            meta.Margin = new Thickness(0, 0, 12, 0);

            _titleText = new TextBlock();
            _titleText.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
            _titleText.FontSize = 17.0;
            _titleText.FontWeight = FontWeights.Bold;
            _titleText.Foreground = Brushes.White;
            _titleText.TextTrimming = TextTrimming.CharacterEllipsis;
            meta.Children.Add(_titleText);

            _artistText = new TextBlock();
            _artistText.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            _artistText.FontSize = 13.0;
            _artistText.FontWeight = FontWeights.SemiBold;
            _artistText.Foreground = new SolidColorBrush(_currentAccent);
            _artistText.TextTrimming = TextTrimming.CharacterEllipsis;
            _artistText.Margin = new Thickness(0, 1, 0, 6);
            meta.Children.Add(_artistText);

            _sourceChip = new Border();
            _sourceChip.HorizontalAlignment = HorizontalAlignment.Left;
            _sourceChip.CornerRadius = new CornerRadius(8);
            _sourceChip.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
            _sourceChip.Padding = new Thickness(9, 2.5, 9, 2.5);
            _sourceChip.Cursor = Cursors.Hand;
            _sourceChip.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                _sourceChip.Background = new SolidColorBrush(Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF));
            };
            _sourceChip.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                _sourceChip.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
            };
            _sourceChip.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (_snapshot.SessionCount > 1)
                {
                    _controller.CycleSession();
                }
                else
                {
                    _controller.BringActiveAppToFront();
                    HideCard();
                }
                e.Handled = true;
            };

            _sourceText = new TextBlock();
            _sourceText.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            _sourceText.FontSize = 10.5;
            _sourceText.FontWeight = FontWeights.Medium;
            _sourceText.Foreground = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF));
            _sourceChip.Child = _sourceText;
            meta.Children.Add(_sourceChip);

            Grid.SetColumn(meta, 1);
            topRow.Children.Add(meta);

            // Right Column: Playback controls + Volume Slider
            StackPanel rightCol = new StackPanel();
            rightCol.VerticalAlignment = VerticalAlignment.Center;
            rightCol.Width = 158;

            StackPanel btnRow = new StackPanel();
            btnRow.Orientation = Orientation.Horizontal;
            btnRow.HorizontalAlignment = HorizontalAlignment.Center;

            // Shuffle button (visible ONLY when Spotify is the active source)
            _shuffleBtn = new Border();
            _shuffleBtn.Width = 28;
            _shuffleBtn.Height = 28;
            _shuffleBtn.CornerRadius = new CornerRadius(14);
            _shuffleBtn.Background = Brushes.Transparent;
            _shuffleBtn.Cursor = Cursors.Hand;
            _shuffleBtn.Margin = new Thickness(0, 0, 4, 0);
            _shuffleBtn.VerticalAlignment = VerticalAlignment.Center;
            _shuffleBtn.Visibility = Visibility.Collapsed;
            _shuffleBtn.RenderTransformOrigin = new Point(0.5, 0.5);
            ScaleTransform shuffleScale = new ScaleTransform(1.0, 1.0);
            _shuffleBtn.RenderTransform = shuffleScale;

            Grid shuffleInner = new Grid();
            _shufflePath = new Path();
            _shufflePath.Data = UiHelpers.ShuffleGeometry;
            _shufflePath.Stroke = new SolidColorBrush(Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF));
            _shufflePath.StrokeThickness = 1.6;
            _shufflePath.StrokeStartLineCap = PenLineCap.Round;
            _shufflePath.StrokeEndLineCap = PenLineCap.Round;
            _shufflePath.StrokeLineJoin = PenLineJoin.Round;
            _shufflePath.Width = 14;
            _shufflePath.Height = 14;
            _shufflePath.Stretch = Stretch.Uniform;
            _shufflePath.HorizontalAlignment = HorizontalAlignment.Center;
            _shufflePath.VerticalAlignment = VerticalAlignment.Center;
            shuffleInner.Children.Add(_shufflePath);

            _shuffleDot = new Ellipse();
            _shuffleDot.Width = 3.2;
            _shuffleDot.Height = 3.2;
            _shuffleDot.Fill = new SolidColorBrush(_currentAccent);
            _shuffleDot.HorizontalAlignment = HorizontalAlignment.Center;
            _shuffleDot.VerticalAlignment = VerticalAlignment.Bottom;
            _shuffleDot.Margin = new Thickness(0, 0, 0, 1.5);
            _shuffleDot.Visibility = Visibility.Collapsed;
            shuffleInner.Children.Add(_shuffleDot);

            _shuffleBtn.Child = shuffleInner;
            _shuffleBtn.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                _shuffleBtn.Background = new SolidColorBrush(Color.FromArgb(
                    _isShuffleActive ? (byte)0x3E : (byte)0x28,
                    _isShuffleActive ? _currentAccent.R : (byte)0xFF,
                    _isShuffleActive ? _currentAccent.G : (byte)0xFF,
                    _isShuffleActive ? _currentAccent.B : (byte)0xFF));
                shuffleScale.ScaleX = 1.06;
                shuffleScale.ScaleY = 1.06;
            };
            _shuffleBtn.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                UpdateShuffleVisual();
                shuffleScale.ScaleX = 1.0;
                shuffleScale.ScaleY = 1.0;
            };
            _shuffleBtn.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                shuffleScale.ScaleX = 0.92;
                shuffleScale.ScaleY = 0.92;
                _isShuffleActive = !_isShuffleActive;
                _suppressShufflePollUntilUtc = DateTime.UtcNow.AddMilliseconds(450);
                UpdateShuffleVisual();
                if (IsUsingSpotifyBridge())
                {
                    _spotifyBridge.ToggleShuffle();
                }
                else
                {
                    _controller.ToggleShuffle();
                }
            };
            _shuffleBtn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                shuffleScale.ScaleX = _shuffleBtn.IsMouseOver ? 1.06 : 1.0;
                shuffleScale.ScaleY = _shuffleBtn.IsMouseOver ? 1.06 : 1.0;
            };
            btnRow.Children.Add(_shuffleBtn);

            _prevBtn = UiHelpers.CreateIconButton(
                32, UiHelpers.PrevGeometry, 15, Brushes.White,
                false, Brushes.Transparent, "Anterior",
                delegate() { _controller.SkipPrevious(); });
            _prevBtn.Margin = new Thickness(0, 0, 5, 0);
            btnRow.Children.Add(_prevBtn);

            _playPauseBtn = UiHelpers.CreateIconButton(
                46, UiHelpers.PauseGeometry, 18, new SolidColorBrush(Color.FromRgb(0x14, 0x12, 0x16)),
                true, new SolidColorBrush(_currentAccent), "Reproducir / Pausar",
                delegate() { _controller.TogglePlayPause(); });
            _playPausePath = (Path)_playPauseBtn.Child;
            _playPauseBtn.Margin = new Thickness(0, 0, 5, 0);
            btnRow.Children.Add(_playPauseBtn);

            _nextBtn = UiHelpers.CreateIconButton(
                32, UiHelpers.NextGeometry, 15, Brushes.White,
                false, Brushes.Transparent, "Siguiente",
                delegate() { _controller.SkipNext(); });
            btnRow.Children.Add(_nextBtn);

            rightCol.Children.Add(btnRow);

            // Volume row
            Grid volRow = new Grid();
            volRow.Margin = new Thickness(0, 10, 0, 0);
            volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _volIconBtn = new Border();
            _volIconBtn.Width = 22;
            _volIconBtn.Height = 20;
            _volIconBtn.CornerRadius = new CornerRadius(5);
            _volIconBtn.Background = Brushes.Transparent;
            _volIconBtn.Cursor = Cursors.Hand;
            _volIconBtn.Margin = new Thickness(0, 0, 4, 0);

            _volIconPath = new Path();
            _volIconPath.Data = UiHelpers.VolumeGeometry;
            _volIconPath.Stroke = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
            _volIconPath.StrokeThickness = 1.4;
            _volIconPath.StrokeEndLineCap = PenLineCap.Round;
            _volIconPath.StrokeStartLineCap = PenLineCap.Round;
            _volIconPath.Fill = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF));
            _volIconPath.Width = 14;
            _volIconPath.Height = 14;
            _volIconPath.Stretch = Stretch.Uniform;
            _volIconPath.HorizontalAlignment = HorizontalAlignment.Center;
            _volIconPath.VerticalAlignment = VerticalAlignment.Center;
            _volIconBtn.Child = _volIconPath;

            _volIconBtn.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                _volIconBtn.Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            };
            _volIconBtn.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                _volIconBtn.Background = Brushes.Transparent;
            };
            _volIconBtn.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (IsUsingSpotifyBridge())
                {
                    _spotifyBridge.ToggleMute();
                    _suppressVolumePollUntilUtc = DateTime.UtcNow.AddMilliseconds(350);
                }
                else
                {
                    AudioVolume.ToggleMute(_snapshot.ProcessNames);
                }
                RefreshVolumeUi();
                e.Handled = true;
            };
            Grid.SetColumn(_volIconBtn, 0);
            volRow.Children.Add(_volIconBtn);

            _volSlider = new SleekSliderControl();
            _volSlider.VerticalAlignment = VerticalAlignment.Center;
            _volSlider.ValueChanged += delegate(double val)
            {
                float fVal = (float)val;
                if (IsUsingSpotifyBridge())
                {
                    _spotifyBridge.SetVolume(fVal);
                    _suppressVolumePollUntilUtc = DateTime.UtcNow.AddMilliseconds(350);
                }
                else
                {
                    AudioVolume.SetVolume(_snapshot.ProcessNames, fVal);
                }
                _volIconPath.Data = (fVal <= 0.005f) ? UiHelpers.VolumeMuteGeometry : UiHelpers.VolumeGeometry;
            };
            Grid.SetColumn(_volSlider, 1);
            volRow.Children.Add(_volSlider);

            rightCol.Children.Add(volRow);

            Grid.SetColumn(rightCol, 2);
            topRow.Children.Add(rightCol);

            // Wavy Material You Progress Bar
            _progressControl = new WavyProgressControl();
            _progressControl.SeekPreview += OnSeekPreview;
            _progressControl.SeekCommitted += OnSeekCommitted;
            Grid.SetRow(_progressControl, 2);
            inner.Children.Add(_progressControl);

            // Timestamps row
            Grid timeRow = new Grid();
            timeRow.Margin = new Thickness(4, 2, 4, 0);

            _elapsedText = new TextBlock();
            _elapsedText.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
            _elapsedText.FontSize = 11.0;
            _elapsedText.Foreground = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
            _elapsedText.HorizontalAlignment = HorizontalAlignment.Left;
            _elapsedText.Text = "0:00";
            timeRow.Children.Add(_elapsedText);

            _remainingText = new TextBlock();
            _remainingText.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
            _remainingText.FontSize = 11.0;
            _remainingText.Foreground = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
            _remainingText.HorizontalAlignment = HorizontalAlignment.Right;
            _remainingText.Text = "-0:00";
            timeRow.Children.Add(_remainingText);

            Grid.SetRow(timeRow, 3);
            inner.Children.Add(timeRow);

            outer.Children.Add(_card);
            Content = outer;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyOverlayWindowStyles(_hwnd, false);
        }

        private void OnDeactivated(object sender, EventArgs e)
        {
            if (_isOpen)
            {
                HideCard();
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                HideCard();
                e.Handled = true;
            }
            else if (e.Key == Key.Space)
            {
                _controller.TogglePlayPause();
                e.Handled = true;
            }
        }

        private void OnSeekPreview(double ratio)
        {
            TimeSpan dur = _snapshot.GetDuration();
            if (dur <= TimeSpan.Zero) return;
            TimeSpan previewPos = TimeSpan.FromSeconds(dur.TotalSeconds * ratio);
            TimeSpan rem = dur - previewPos;
            _elapsedText.Text = UiHelpers.FormatTime(previewPos);
            _remainingText.Text = "-" + UiHelpers.FormatTime(rem);
        }

        private void OnSeekCommitted(double ratio)
        {
            TimeSpan dur = _snapshot.GetDuration();
            if (dur <= TimeSpan.Zero) return;
            TimeSpan target = _snapshot.StartTime + TimeSpan.FromSeconds(dur.TotalSeconds * ratio);
            _controller.SeekTo(target);
        }

        public void ToggleNearWidget(Rect widgetRectDip)
        {
            if (_isOpen)
            {
                HideCard();
                return;
            }
            // Avoid immediate reopen if the widget click just caused Deactivated
            if ((DateTime.UtcNow - _lastClosedUtc).TotalMilliseconds < 180)
                return;

            ShowNearWidget(widgetRectDip);
        }

        public void ShowNearWidget(Rect widgetRectDip)
        {
            ShowNearWidget(widgetRectDip, false);
        }

        public void ShowNearWidget(Rect widgetRectDip, bool openedByHover)
        {
            if (!_snapshot.HasMedia) return;

            string pos = NativeMethods.ResolveEffectivePosition(_settings.WidgetPosition);
            double targetLeft;
            if (pos == "center")
            {
                targetLeft = widgetRectDip.Left + (widgetRectDip.Width - Width) / 2.0;
            }
            else if (pos == "right")
            {
                targetLeft = widgetRectDip.Right - Width + 4.0;
            }
            else
            {
                targetLeft = widgetRectDip.Left - 4.0;
            }
            double targetTop = widgetRectDip.Top - Height + 2;

            // Clamp vertically and horizontally inside work area
            double workLeft = SystemParameters.WorkArea.Left;
            double workRight = SystemParameters.WorkArea.Right;
            if (targetLeft + Width > workRight + 4) targetLeft = workRight - Width + 4;
            if (targetLeft < workLeft - 4) targetLeft = workLeft - 4;
            if (targetTop < 8) targetTop = 8;

            Left = targetLeft;
            Top = targetTop + 10;

            RefreshVolumeUi();
            RefreshShuffleUi();
            UpdateTimelineUi();

            _openedByHover = openedByHover;
            _mouseOutsideSinceUtc = DateTime.MinValue;
            _isOpen = true;
            Opacity = 0;
            ShowActivated = !openedByHover;
            Show();
            if (!openedByHover)
            {
                Activate();
                Focus();
            }

            _lastTickUtc = DateTime.UtcNow;
            _animTimer.Start();

            DoubleAnimation fade = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(180));
            fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, fade);

            DoubleAnimation slide = new DoubleAnimation(targetTop, TimeSpan.FromMilliseconds(200));
            slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(TopProperty, slide);
        }

        public void HideCard()
        {
            if (!_isOpen) return;
            _isOpen = false;
            _lastClosedUtc = DateTime.UtcNow;
            _animTimer.Stop();

            DoubleAnimation fade = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(140));
            fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn };
            fade.Completed += delegate(object s, EventArgs args)
            {
                if (!_isOpen)
                    Hide();
            };
            BeginAnimation(OpacityProperty, fade);
        }

        public void ApplySnapshot(MediaSnapshot snap)
        {
            _snapshot = snap != null ? snap : MediaSnapshot.Empty();

            if (!_snapshot.HasMedia)
            {
                HideCard();
                return;
            }

            _currentAccent = ColorExtractor.ResolveAccent(_snapshot.ExtractedAccent, _settings.AccentMode);
            Color iconFg = ColorExtractor.GetContrastTextColor(_currentAccent);

            // Soft ambient tinted glow behind album cover
            Color glowColor = Color.FromArgb(0xFA,
                (byte)Math.Min(255, 0x18 + (_currentAccent.R * 0.22)),
                (byte)Math.Min(255, 0x14 + (_currentAccent.G * 0.16)),
                (byte)Math.Min(255, 0x1A + (_currentAccent.B * 0.22)));
            _glowBrush.GradientStops[0].Color = glowColor;

            _titleText.Text = _snapshot.Title;
            _artistText.Text = _snapshot.Artist;
            _artistText.Foreground = new SolidColorBrush(_currentAccent);

            if (_snapshot.SessionCount > 1)
            {
                _sourceText.Text = string.Format("{0}  {1}/{2} ▾",
                    _snapshot.SourceName, _snapshot.ActiveSessionIndex + 1, _snapshot.SessionCount);
            }
            else
            {
                _sourceText.Text = _snapshot.SourceName;
            }

            _artFrame.Background = new SolidColorBrush(Color.FromArgb(0x30, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            _artFallback.Stroke = new SolidColorBrush(_currentAccent);
            _artFallback.Fill = new SolidColorBrush(_currentAccent);

            if (_snapshot.AlbumArt != null)
            {
                _artImage.Source = _snapshot.AlbumArt;
                _artFallback.Visibility = Visibility.Collapsed;
            }
            else
            {
                _artImage.Source = null;
                _artFallback.Visibility = Visibility.Visible;
            }

            _eqBadge.Background = new SolidColorBrush(_currentAccent);
            _eqBars.BarBrush = new SolidColorBrush(iconFg);
            _eqBars.IsPlaying = _snapshot.IsPlaying;

            _playPauseBtn.Background = new SolidColorBrush(_currentAccent);
            _playPausePath.Data = _snapshot.IsPlaying ? UiHelpers.PauseGeometry : UiHelpers.PlayGeometry;
            _playPausePath.Fill = new SolidColorBrush(iconFg);

            _volSlider.AccentColor = _currentAccent;
            _progressControl.AccentColor = _currentAccent;
            _progressControl.IsPlaying = _snapshot.IsPlaying;

            RefreshShuffleUi();
            UpdateTimelineUi();
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (!_isOpen) return;

            DateTime now = DateTime.UtcNow;
            double dt = Math.Min(0.1, (now - _lastTickUtc).TotalSeconds);
            _lastTickUtc = now;

            _eqBars.Step(dt);
            _progressControl.Step(dt);

            if (!_progressControl.IsDragging)
                UpdateTimelineUi();

            if ((now - _lastVolumePollUtc).TotalMilliseconds >= 250 && !_volSlider.IsDragging && now >= _suppressVolumePollUntilUtc)
            {
                _lastVolumePollUtc = now;
                RefreshVolumeUi();
                if (now >= _suppressShufflePollUntilUtc)
                    RefreshShuffleUi();
            }

            // Auto-close smoothly when opened by hover and pointer leaves both widget and card
            if (_openedByHover && !_progressControl.IsDragging && !_volSlider.IsDragging)
            {
                bool overCard = IsMouseOver;
                bool overWidget = IsCursorOverWidget != null && IsCursorOverWidget();
                if (!overCard && !overWidget)
                {
                    if (_mouseOutsideSinceUtc == DateTime.MinValue)
                    {
                        _mouseOutsideSinceUtc = now;
                    }
                    else if ((now - _mouseOutsideSinceUtc).TotalMilliseconds >= 450)
                    {
                        HideCard();
                    }
                }
                else
                {
                    _mouseOutsideSinceUtc = DateTime.MinValue;
                }
            }
        }

        private void UpdateTimelineUi()
        {
            TimeSpan dur = _snapshot.GetDuration();
            if (dur > TimeSpan.Zero)
            {
                TimeSpan pos = _snapshot.GetInterpolatedPosition();
                TimeSpan rem = dur - pos;
                if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
                _progressControl.Progress = pos.TotalSeconds / dur.TotalSeconds;
                int elSec = (int)pos.TotalSeconds;
                int remSec = (int)rem.TotalSeconds;
                if (elSec != _lastElapsedSec)
                {
                    _lastElapsedSec = elSec;
                    _elapsedText.Text = UiHelpers.FormatTime(pos);
                }
                if (remSec != _lastRemainingSec)
                {
                    _lastRemainingSec = remSec;
                    _remainingText.Text = "-" + UiHelpers.FormatTime(rem);
                }
                _progressControl.IsHitTestVisible = true;
            }
            else
            {
                _progressControl.Progress = 0;
                _elapsedText.Text = "En vivo";
                _remainingText.Text = "";
                _progressControl.IsHitTestVisible = false;
            }
        }

        private bool IsUsingSpotifyBridge()
        {
            return _snapshot != null && _snapshot.SourceName == "Spotify" &&
                   _spotifyBridge != null && _spotifyBridge.IsConnected;
        }

        private bool IsSpotifySource()
        {
            return _snapshot != null && _snapshot.HasMedia && _snapshot.SourceName == "Spotify";
        }

        private void RefreshShuffleUi()
        {
            if (!IsSpotifySource())
            {
                if (_shuffleBtn.Visibility != Visibility.Collapsed)
                    _shuffleBtn.Visibility = Visibility.Collapsed;
                return;
            }
            if (_shuffleBtn.Visibility != Visibility.Visible)
                _shuffleBtn.Visibility = Visibility.Visible;

            bool sh;
            if (IsUsingSpotifyBridge() && _spotifyBridge.TryGetShuffle(out sh))
            {
                _isShuffleActive = sh;
            }
            else if (_snapshot != null)
            {
                _isShuffleActive = _snapshot.IsShuffleActive;
            }
            if (_lastShuffleVisualState != _isShuffleActive || _lastShuffleAccent != _currentAccent)
            {
                UpdateShuffleVisual();
            }
        }

        private void UpdateShuffleVisual()
        {
            _lastShuffleVisualState = _isShuffleActive;
            _lastShuffleAccent = _currentAccent;
            if (_isShuffleActive)
            {
                SolidColorBrush acc = new SolidColorBrush(_currentAccent);
                acc.Freeze();
                SolidColorBrush bg = new SolidColorBrush(Color.FromArgb(0x28, _currentAccent.R, _currentAccent.G, _currentAccent.B));
                bg.Freeze();
                _shufflePath.Stroke = acc;
                _shuffleDot.Fill = acc;
                _shuffleDot.Visibility = Visibility.Visible;
                _shuffleBtn.Background = bg;
            }
            else
            {
                SolidColorBrush muted = new SolidColorBrush(Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF));
                muted.Freeze();
                _shufflePath.Stroke = muted;
                _shuffleDot.Visibility = Visibility.Collapsed;
                _shuffleBtn.Background = _shuffleBtn.IsMouseOver
                    ? new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF))
                    : Brushes.Transparent;
            }
        }

        private void RefreshVolumeUi()
        {
            float spVol;
            bool spMuted;
            if (IsUsingSpotifyBridge() && _spotifyBridge.TryGetVolume(out spVol, out spMuted))
            {
                _volSlider.Value = spVol;
                _volSlider.IsMuted = spMuted;
                bool iconMuted = spMuted || spVol <= 0.005f;
                if (_lastVolMutedVisual != iconMuted)
                {
                    _lastVolMutedVisual = iconMuted;
                    _volIconPath.Data = iconMuted ? UiHelpers.VolumeMuteGeometry : UiHelpers.VolumeGeometry;
                }
                return;
            }
            AudioVolume.VolumeInfo vol = AudioVolume.GetVolume(_snapshot.ProcessNames);
            _volSlider.Value = vol.Level;
            _volSlider.IsMuted = vol.IsMuted;
            bool m = vol.IsMuted || vol.Level <= 0.005f;
            if (_lastVolMutedVisual != m)
            {
                _lastVolMutedVisual = m;
                _volIconPath.Data = m ? UiHelpers.VolumeMuteGeometry : UiHelpers.VolumeGeometry;
            }
        }

        public void ShutdownClean()
        {
            _animTimer.Stop();
            Close();
        }
    }
}
