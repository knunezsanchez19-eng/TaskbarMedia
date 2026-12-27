using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using Stream = System.IO.Stream;
using MemoryStream = System.IO.MemoryStream;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
        private Border _queueChip;
        private Path _queueChipIcon;
        private TextBlock _queueChipText;
        private Border _queuePanel;
        private TextBlock _queueCountText;
        private StackPanel _queueListStack;
        private bool _queueExpanded;
        private double _anchorBottomDip;
        private readonly Dictionary<string, BitmapImage> _queueArtCache = new Dictionary<string, BitmapImage>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<KeyValuePair<Image, Path>>> _queueArtWaiters =
            new Dictionary<string, List<KeyValuePair<Image, Path>>>(StringComparer.Ordinal);
        private const double CollapsedHeight = 194;
        private const double ExpandedHeight = 414;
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
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Straight progress bar
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Timestamps
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Expandable Spotify queue panel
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

            StackPanel chipRow = new StackPanel();
            chipRow.Orientation = Orientation.Horizontal;
            chipRow.Children.Add(_sourceChip);

            // Queue chip (visible ONLY when Spotify is connected via Spicetify bridge)
            _queueChip = new Border();
            _queueChip.CornerRadius = new CornerRadius(8);
            _queueChip.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
            _queueChip.Padding = new Thickness(7, 2.5, 8, 2.5);
            _queueChip.Margin = new Thickness(6, 0, 0, 0);
            _queueChip.Cursor = Cursors.Hand;
            _queueChip.Visibility = Visibility.Collapsed;

            StackPanel qChipInner = new StackPanel();
            qChipInner.Orientation = Orientation.Horizontal;
            qChipInner.VerticalAlignment = VerticalAlignment.Center;

            _queueChipIcon = new Path();
            _queueChipIcon.Data = UiHelpers.QueueGeometry;
            _queueChipIcon.Stroke = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF));
            _queueChipIcon.Fill = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF));
            _queueChipIcon.StrokeThickness = 1.4;
            _queueChipIcon.StrokeStartLineCap = PenLineCap.Round;
            _queueChipIcon.StrokeEndLineCap = PenLineCap.Round;
            _queueChipIcon.Width = 11;
            _queueChipIcon.Height = 11;
            _queueChipIcon.Stretch = Stretch.Uniform;
            _queueChipIcon.Margin = new Thickness(0, 0, 4, 0);
            _queueChipIcon.VerticalAlignment = VerticalAlignment.Center;
            qChipInner.Children.Add(_queueChipIcon);

            _queueChipText = new TextBlock();
            _queueChipText.Text = "Cola";
            _queueChipText.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            _queueChipText.FontSize = 10.5;
            _queueChipText.FontWeight = FontWeights.Medium;
            _queueChipText.Foreground = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF));
            _queueChipText.VerticalAlignment = VerticalAlignment.Center;
            qChipInner.Children.Add(_queueChipText);

            _queueChip.Child = qChipInner;
            _queueChip.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                if (!_queueExpanded)
                    _queueChip.Background = new SolidColorBrush(Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF));
            };
            _queueChip.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                UpdateQueueChipVisual();
            };
            _queueChip.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ToggleQueuePanel();
            };
            chipRow.Children.Add(_queueChip);

            meta.Children.Add(chipRow);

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
            _remainingText.Text = "0:00";
            timeRow.Children.Add(_remainingText);

            Grid.SetRow(timeRow, 3);
            inner.Children.Add(timeRow);

            // Expandable Spotify playback queue panel (hidden unless user clicks "Cola")
            _queuePanel = new Border();
            _queuePanel.Margin = new Thickness(0, 10, 0, 0);
            _queuePanel.Padding = new Thickness(0, 10, 0, 0);
            _queuePanel.BorderThickness = new Thickness(0, 1, 0, 0);
            _queuePanel.BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            _queuePanel.Visibility = Visibility.Collapsed;

            Grid qLayout = new Grid();
            qLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            qLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(170) });

            Grid qHeader = new Grid();
            qHeader.Margin = new Thickness(2, 0, 2, 6);
            TextBlock qTitle = new TextBlock();
            qTitle.Text = "Siguiente en cola";
            qTitle.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            qTitle.FontSize = 11.5;
            qTitle.FontWeight = FontWeights.SemiBold;
            qTitle.Foreground = new SolidColorBrush(Color.FromArgb(0xDC, 0xFF, 0xFF, 0xFF));
            qTitle.HorizontalAlignment = HorizontalAlignment.Left;
            qHeader.Children.Add(qTitle);

            _queueCountText = new TextBlock();
            _queueCountText.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
            _queueCountText.FontSize = 10.0;
            _queueCountText.Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF));
            _queueCountText.HorizontalAlignment = HorizontalAlignment.Right;
            _queueCountText.VerticalAlignment = VerticalAlignment.Center;
            qHeader.Children.Add(_queueCountText);

            Grid.SetRow(qHeader, 0);
            qLayout.Children.Add(qHeader);

            ScrollViewer qScroll = new ScrollViewer();
            qScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            qScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            qScroll.Template = CreateSleekScrollViewerTemplate();
            _queueListStack = new StackPanel();
            qScroll.Content = _queueListStack;

            Grid.SetRow(qScroll, 1);
            qLayout.Children.Add(qScroll);

            _queuePanel.Child = qLayout;
            Grid.SetRow(_queuePanel, 4);
            inner.Children.Add(_queuePanel);

            if (_spotifyBridge != null)
            {
                _spotifyBridge.QueueUpdated += OnBridgeQueueUpdated;
            }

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
            _elapsedText.Text = UiHelpers.FormatTime(previewPos);
            _remainingText.Text = UiHelpers.FormatTime(dur);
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
            bool wantQueue = _settings.QueueOpen && IsUsingSpotifyBridge();
            SetQueueExpanded(wantQueue, false);

            double targetTop = widgetRectDip.Top - Height + 2;

            // Clamp vertically and horizontally inside work area
            double workLeft = SystemParameters.WorkArea.Left;
            double workRight = SystemParameters.WorkArea.Right;
            if (targetLeft + Width > workRight + 4) targetLeft = workRight - Width + 4;
            if (targetLeft < workLeft - 4) targetLeft = workLeft - 4;
            if (targetTop < 8) targetTop = 8;

            Left = targetLeft;
            _anchorBottomDip = widgetRectDip.Top + 2;
            Top = targetTop + 10;

            RefreshVolumeUi();
            RefreshShuffleUi();
            UpdateQueueChipVisual();
            UpdateTimelineUi();
            if (wantQueue)
            {
                RenderQueueItems(_spotifyBridge.GetQueueSnapshot(), true);
                _spotifyBridge.RequestQueue();
            }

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
                {
                    Hide();
                }
            };
            BeginAnimation(OpacityProperty, fade);
        }

        private void ToggleQueuePanel()
        {
            if (!IsUsingSpotifyBridge()) return;
            bool expand = !_queueExpanded;
            _settings.QueueOpen = expand;
            _settings.Save();
            SetQueueExpanded(expand, true);
            if (expand)
            {
                RenderQueueItems(_spotifyBridge.GetQueueSnapshot(), true);
                _spotifyBridge.RequestQueue();
            }
        }

        private void SetQueueExpanded(bool expand, bool adjustTop)
        {
            _queueExpanded = expand;
            double newHeight = expand ? ExpandedHeight : CollapsedHeight;
            _queuePanel.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            UpdateQueueChipVisual();

            if (Math.Abs(Height - newHeight) > 0.5)
            {
                Height = newHeight;
                if (adjustTop && _anchorBottomDip > 0)
                {
                    double newTop = Math.Max(8, _anchorBottomDip - newHeight);
                    BeginAnimation(TopProperty, null);
                    Top = newTop;
                }
            }
        }

        private void UpdateQueueChipVisual()
        {
            if (_queueChip == null) return;
            if (!IsUsingSpotifyBridge())
            {
                _queueChip.Visibility = Visibility.Collapsed;
                if (_queueExpanded) SetQueueExpanded(false, true);
                return;
            }
            _queueChip.Visibility = Visibility.Visible;
            if (_settings.QueueOpen && !_queueExpanded && _isOpen)
            {
                SetQueueExpanded(true, true);
                RenderQueueItems(_spotifyBridge.GetQueueSnapshot(), true);
                _spotifyBridge.RequestQueue();
            }
            if (_queueExpanded)
            {
                SolidColorBrush acc = new SolidColorBrush(_currentAccent);
                acc.Freeze();
                SolidColorBrush bg = new SolidColorBrush(Color.FromArgb(0x32, _currentAccent.R, _currentAccent.G, _currentAccent.B));
                bg.Freeze();
                _queueChip.Background = bg;
                _queueChipIcon.Stroke = acc;
                _queueChipIcon.Fill = acc;
                _queueChipText.Foreground = acc;
            }
            else
            {
                SolidColorBrush idleBg = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
                idleBg.Freeze();
                SolidColorBrush idleFg = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF));
                idleFg.Freeze();
                _queueChip.Background = idleBg;
                _queueChipIcon.Stroke = idleFg;
                _queueChipIcon.Fill = idleFg;
                _queueChipText.Foreground = idleFg;
            }
        }

        private void OnBridgeQueueUpdated()
        {
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                if (_isOpen && _queueExpanded && _spotifyBridge != null)
                {
                    RenderQueueItems(_spotifyBridge.GetQueueSnapshot(), false);
                }
            }));
        }

        private void RenderQueueItems(System.Collections.Generic.List<QueueTrackItem> items, bool isLoading)
        {
            _queueListStack.Children.Clear();
            if (items == null || items.Count == 0)
            {
                _queueCountText.Text = "";
                TextBlock empty = new TextBlock();
                empty.Text = isLoading ? "Cargando cola de Spotify..." : "No hay más canciones en la cola";
                empty.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
                empty.FontSize = 11.5;
                empty.Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF));
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(0, 32, 0, 0);
                _queueListStack.Children.Add(empty);
                return;
            }

            _queueCountText.Text = items.Count + (items.Count == 1 ? " canción" : " canciones");
            SolidColorBrush titleBrush = Brushes.White;
            SolidColorBrush artistBrush = new SolidColorBrush(Color.FromArgb(0x9E, 0xFF, 0xFF, 0xFF));
            artistBrush.Freeze();
            SolidColorBrush numBrush = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
            numBrush.Freeze();
            SolidColorBrush accBrush = new SolidColorBrush(_currentAccent);
            accBrush.Freeze();
            SolidColorBrush hoverBg = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
            hoverBg.Freeze();

            for (int i = 0; i < items.Count; i++)
            {
                QueueTrackItem item = items[i];
                Border row = new Border();
                row.CornerRadius = new CornerRadius(7);
                row.Padding = new Thickness(6, 4.5, 6, 4.5);
                row.Margin = new Thickness(0, 0, 2, 1);
                row.Background = Brushes.Transparent;
                row.Cursor = Cursors.Hand;

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // Album cover thumbnail (28x28 rounded, lazy-loaded in background)
                Border artBox = new Border();
                artBox.Width = 28;
                artBox.Height = 28;
                artBox.CornerRadius = new CornerRadius(6);
                artBox.Background = new SolidColorBrush(Color.FromArgb(0x28, _currentAccent.R, _currentAccent.G, _currentAccent.B));
                artBox.Clip = new RectangleGeometry(new Rect(0, 0, 28, 28), 6, 6);
                artBox.VerticalAlignment = VerticalAlignment.Center;
                artBox.HorizontalAlignment = HorizontalAlignment.Left;

                Grid artInner = new Grid();
                Path noteFallback = new Path();
                noteFallback.Data = UiHelpers.MusicNoteGeometry;
                noteFallback.Stroke = new SolidColorBrush(Color.FromArgb(0x90, _currentAccent.R, _currentAccent.G, _currentAccent.B));
                noteFallback.Fill = noteFallback.Stroke;
                noteFallback.StrokeThickness = 1.2;
                noteFallback.Width = 12;
                noteFallback.Height = 12;
                noteFallback.Stretch = Stretch.Uniform;
                noteFallback.HorizontalAlignment = HorizontalAlignment.Center;
                noteFallback.VerticalAlignment = VerticalAlignment.Center;
                artInner.Children.Add(noteFallback);

                Image artImg = new Image();
                artImg.Stretch = Stretch.UniformToFill;
                RenderOptions.SetBitmapScalingMode(artImg, BitmapScalingMode.HighQuality);
                artInner.Children.Add(artImg);
                artBox.Child = artInner;

                if (!string.IsNullOrEmpty(item.ImageUrl))
                {
                    BitmapImage cached;
                    if (_queueArtCache.TryGetValue(item.ImageUrl, out cached) && cached != null)
                    {
                        artImg.Source = cached;
                        noteFallback.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        LoadQueueArtAsync(item.ImageUrl, artImg, noteFallback);
                    }
                }
                Grid.SetColumn(artBox, 0);
                g.Children.Add(artBox);

                StackPanel sp = new StackPanel();
                sp.VerticalAlignment = VerticalAlignment.Center;
                sp.Margin = new Thickness(0, 0, 8, 0);
                TextBlock t = new TextBlock();
                t.Text = item.Title;
                t.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
                t.FontSize = 11.5;
                t.FontWeight = FontWeights.SemiBold;
                t.Foreground = titleBrush;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                sp.Children.Add(t);

                if (!string.IsNullOrEmpty(item.Artist))
                {
                    TextBlock a = new TextBlock();
                    a.Text = item.Artist;
                    a.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
                    a.FontSize = 10.0;
                    a.Foreground = artistBrush;
                    a.TextTrimming = TextTrimming.CharacterEllipsis;
                    sp.Children.Add(a);
                }
                Grid.SetColumn(sp, 1);
                g.Children.Add(sp);

                if (item.DurationSec > 0)
                {
                    TextBlock d = new TextBlock();
                    d.Text = UiHelpers.FormatTime(TimeSpan.FromSeconds(item.DurationSec));
                    d.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
                    d.FontSize = 10.0;
                    d.Foreground = numBrush;
                    d.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(d, 2);
                    g.Children.Add(d);
                }

                row.Child = g;
                row.MouseEnter += delegate(object s, MouseEventArgs e)
                {
                    row.Background = hoverBg;
                    t.Foreground = accBrush;
                };
                row.MouseLeave += delegate(object s, MouseEventArgs e)
                {
                    row.Background = Brushes.Transparent;
                    t.Foreground = titleBrush;
                };
                string targetUri = item.Uri;
                row.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    if (!string.IsNullOrEmpty(targetUri) && _spotifyBridge != null)
                    {
                        _spotifyBridge.PlayUri(targetUri);
                    }
                };
                _queueListStack.Children.Add(row);
            }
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
            UpdateQueueChipVisual();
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
                _progressControl.Progress = pos.TotalSeconds / dur.TotalSeconds;
                int elSec = (int)pos.TotalSeconds;
                int durSec = (int)dur.TotalSeconds;
                if (elSec != _lastElapsedSec)
                {
                    _lastElapsedSec = elSec;
                    _elapsedText.Text = UiHelpers.FormatTime(pos);
                }
                if (durSec != _lastRemainingSec)
                {
                    _lastRemainingSec = durSec;
                    _remainingText.Text = UiHelpers.FormatTime(dur);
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

        private void LoadQueueArtAsync(string url, Image targetImg, Path fallbackIcon)
        {
            if (string.IsNullOrEmpty(url)) return;
            bool shouldStart = false;
            lock (_queueArtWaiters)
            {
                List<KeyValuePair<Image, Path>> list;
                if (!_queueArtWaiters.TryGetValue(url, out list))
                {
                    list = new List<KeyValuePair<Image, Path>>();
                    _queueArtWaiters[url] = list;
                    shouldStart = true;
                }
                list.Add(new KeyValuePair<Image, Path>(targetImg, fallbackIcon));
            }
            if (!shouldStart) return;

            Task.Run(delegate()
            {
                BitmapImage bmp = null;
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "Mozilla/5.0";
                    req.Timeout = 5000;
                    req.ReadWriteTimeout = 5000;
                    using (WebResponse resp = req.GetResponse())
                    using (Stream stream = resp.GetResponseStream())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] tmp = new byte[4096];
                        int n;
                        while ((n = stream.Read(tmp, 0, tmp.Length)) > 0)
                        {
                            ms.Write(tmp, 0, n);
                            if (ms.Length > 1024 * 1024) break;
                        }
                        if (ms.Length > 16)
                        {
                            ms.Position = 0;
                            BitmapImage loaded = new BitmapImage();
                            loaded.BeginInit();
                            loaded.CacheOption = BitmapCacheOption.OnLoad;
                            loaded.DecodePixelWidth = 64;
                            loaded.StreamSource = ms;
                            loaded.EndInit();
                            loaded.Freeze();
                            bmp = loaded;
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppSettings.LogError("LoadQueueArtAsync", ex);
                }

                List<KeyValuePair<Image, Path>> waiters = null;
                lock (_queueArtWaiters)
                {
                    if (_queueArtWaiters.TryGetValue(url, out waiters))
                        _queueArtWaiters.Remove(url);
                }

                if (bmp != null && waiters != null)
                {
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (_queueArtCache.Count > 36)
                            _queueArtCache.Clear();
                        _queueArtCache[url] = bmp;
                        for (int i = 0; i < waiters.Count; i++)
                        {
                            waiters[i].Key.Source = bmp;
                            waiters[i].Value.Visibility = Visibility.Collapsed;
                        }
                    }));
                }
            });
        }

        // Sleek floating dark pill scrollbar matching the expanded card style
        private static ControlTemplate CreateSleekScrollViewerTemplate()
        {
            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollViewer'>" +
                "  <Grid>" +
                "    <Grid.ColumnDefinitions>" +
                "      <ColumnDefinition Width='*'/>" +
                "      <ColumnDefinition Width='Auto'/>" +
                "    </Grid.ColumnDefinitions>" +
                "    <ScrollContentPresenter Grid.Column='0' CanContentScroll='{TemplateBinding CanContentScroll}'/>" +
                "    <ScrollBar x:Name='PART_VerticalScrollBar' Grid.Column='1' Width='6' Margin='4,2,0,2' " +
                "               Value='{TemplateBinding VerticalOffset}' Maximum='{TemplateBinding ScrollableHeight}' " +
                "               ViewportSize='{TemplateBinding ViewportHeight}' Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'>" +
                "      <ScrollBar.Template>" +
                "        <ControlTemplate TargetType='ScrollBar'>" +
                "          <Grid Background='Transparent'>" +
                "            <Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "              <Track.DecreaseRepeatButton>" +
                "                <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>" +
                "              </Track.DecreaseRepeatButton>" +
                "              <Track.Thumb>" +
                "                <Thumb>" +
                "                  <Thumb.Template>" +
                "                    <ControlTemplate TargetType='Thumb'>" +
                "                      <Border x:Name='thumbBar' CornerRadius='3' Background='#48FFFFFF' Width='5' HorizontalAlignment='Center'/>" +
                "                      <ControlTemplate.Triggers>" +
                "                        <Trigger Property='IsMouseOver' Value='True'>" +
                "                          <Setter TargetName='thumbBar' Property='Background' Value='#80FFFFFF'/>" +
                "                        </Trigger>" +
                "                        <Trigger Property='IsDragging' Value='True'>" +
                "                          <Setter TargetName='thumbBar' Property='Background' Value='#B8FFFFFF'/>" +
                "                        </Trigger>" +
                "                      </ControlTemplate.Triggers>" +
                "                    </ControlTemplate>" +
                "                  </Thumb.Template>" +
                "                </Thumb>" +
                "              </Track.Thumb>" +
                "              <Track.IncreaseRepeatButton>" +
                "                <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>" +
                "              </Track.IncreaseRepeatButton>" +
                "            </Track>" +
                "          </Grid>" +
                "        </ControlTemplate>" +
                "      </ScrollBar.Template>" +
                "    </ScrollBar>" +
                "  </Grid>" +
                "</ControlTemplate>";
            return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        public void ShutdownClean()
        {
            if (_spotifyBridge != null)
            {
                _spotifyBridge.QueueUpdated -= OnBridgeQueueUpdated;
            }
            _animTimer.Stop();
            Close();
        }
    }
}
