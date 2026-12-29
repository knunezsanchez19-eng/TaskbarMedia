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
        private Border _topBar;
        private StackPanel _body;
        private Grid _statusRow;
        private Grid _heroContainer;
        private Border _artFrame;
        private Image _artImage;
        private Path _artFallback;
        private Border _eqBadge;
        private EqualizerBarsControl _eqBars;
        private StackPanel _metaStack;
        private TextBlock _titleText;
        private TextBlock _artistText;
        private Border _statusPill;
        private Border _statusDot;
        private TextBlock _statusText;
        private Border _switcherWrap;
        private StackPanel _switcherPanel;
        private Grid _headerGrid;
        private Border _gearBtn;
        private StackPanel _compactActionRow;

        private Grid _timelineRow;
        private TextBlock _elapsedText;
        private WavyProgressControl _progressControl;
        private TextBlock _totalText;

        private StackPanel _btnRow;
        private Border _shuffleBtn;
        private Path _shufflePath;
        private Ellipse _shuffleDot;
        private Border _prevBtn;
        private Border _playPauseBtn;
        private Path _playPausePath;
        private Border _nextBtn;
        private Border _queueBtn;
        private Path _queueBtnIcon;
        private Ellipse _queueBtnDot;

        private Grid _volRow;
        private Border _volIconBtn;
        private Path _volIconPath;
        private SleekSliderControl _volSlider;

        private Border _queuePanel;
        private TextBlock _queueCountText;
        private StackPanel _queueListStack;
        private bool _queueExpanded;
        private double _anchorBottomDip;
        private string _appliedStyle = "";

        // Dynamic layout host containers (reused smoothly between portrait & compact styles)
        private StackPanel _portraitHost;
        private Grid _compactHost;
        private Grid _compactTopRow;
        private StackPanel _compactRightCol;

        private readonly Dictionary<string, BitmapImage> _queueArtCache = new Dictionary<string, BitmapImage>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<KeyValuePair<Image, Path>>> _queueArtWaiters =
            new Dictionary<string, List<KeyValuePair<Image, Path>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, BitmapImage> _hdArtCache = new Dictionary<string, BitmapImage>(StringComparer.Ordinal);
        private readonly HashSet<string> _hdArtInFlight = new HashSet<string>(StringComparer.Ordinal);
        private string _activeHdUrl = "";
        private string _activeArtTrackKey = "";
        private DateTime _lastMemTrimUtc = DateTime.MinValue;
        private readonly Dictionary<string, BitmapSource> _appIconCache =
            new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        private static readonly SolidColorBrush SharedHoverBrush = CreateFrozenBrush(0x28, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush SharedActiveTabBrush = CreateFrozenBrush(0x36, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush SharedTabHoverBrush = CreateFrozenBrush(0x1E, 0xFF, 0xFF, 0xFF);

        private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        private const double PortraitWidth = 326;
        private const double PortraitCollapsedHeight = 466;
        private const double PortraitExpandedHeight = 656;

        private const double CompactWidth = 492;
        private const double CompactCollapsedHeight = 168;
        private const double CompactExpandedHeight = 378;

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
        private int _lastTotalSec = -1;
        private MediaSnapshot _snapshot = MediaSnapshot.Empty();
        private Color _currentAccent = ColorExtractor.DefaultPink;
        private bool _isOpen;
        private bool _openedByHover;
        private DateTime _lastClosedUtc = DateTime.MinValue;
        private DateTime _mouseOutsideSinceUtc = DateTime.MinValue;

        public Func<bool> IsCursorOverWidget;
        public ContextMenu SharedContextMenu;

        public IntPtr Handle { get { return _hwnd; } }
        public bool IsCardOpen { get { return _isOpen; } }

        private static readonly Geometry GearGeometry = Geometry.Parse(
            "M 10,6.8 A 3.2,3.2 0 1 0 10,13.2 A 3.2,3.2 0 1 0 10,6.8 Z " +
            "M 10,2 L 11.2,4.1 L 13.5,3.5 L 13.9,5.9 L 16.3,6.4 L 15.6,8.7 L 17.5,10 L 15.6,11.3 " +
            "L 16.3,13.6 L 13.9,14.1 L 13.5,16.5 L 11.2,15.9 L 10,18 L 8.8,15.9 L 6.5,16.5 L 6.1,14.1 " +
            "L 3.7,13.6 L 4.4,11.3 L 2.5,10 L 4.4,8.7 L 3.7,6.4 L 6.1,5.9 L 6.5,3.5 L 8.8,4.1 Z");

        private static readonly Geometry SpotifyWavesGeometry = Geometry.Parse(
            "M 5.2,7.3 C 8.4,6.3 12.1,6.5 14.9,8.1 " +
            "M 5.8,10.2 C 8.5,9.4 11.6,9.6 14.0,11.0 " +
            "M 6.4,13.0 C 8.6,12.4 11.0,12.5 13.0,13.6");

        private static readonly Geometry GlobeGeometry = Geometry.Parse(
            "M 10,2.5 A 7.5,7.5 0 1 1 9.99,2.5 Z " +
            "M 2.8,10 L 17.2,10 " +
            "M 10,2.5 C 12.6,5.2 12.6,14.8 10,17.5 " +
            "M 10,2.5 C 7.4,5.2 7.4,14.8 10,17.5");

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
            Width = PortraitWidth;
            Height = PortraitCollapsedHeight;
            Opacity = 0;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            BuildSharedControls();
            ApplyLayoutStyle();

            SourceInitialized += OnSourceInitialized;
            Deactivated += OnDeactivated;
            KeyDown += OnKeyDown;

            _animTimer = new DispatcherTimer();
            _animTimer.Interval = TimeSpan.FromMilliseconds(50);
            _animTimer.Tick += OnAnimTick;
        }

        private void BuildSharedControls()
        {
            Grid outer = new Grid();
            outer.Margin = new Thickness(8, 8, 8, 10);

            Border shadowOuter = new Border();
            shadowOuter.CornerRadius = new CornerRadius(22);
            shadowOuter.Background = new SolidColorBrush(Color.FromArgb(0x28, 0x00, 0x00, 0x00));
            shadowOuter.Margin = new Thickness(-2, 2, -2, -2);
            shadowOuter.IsHitTestVisible = false;
            outer.Children.Add(shadowOuter);

            Border shadowInner = new Border();
            shadowInner.CornerRadius = new CornerRadius(21);
            shadowInner.Background = new SolidColorBrush(Color.FromArgb(0x3A, 0x00, 0x00, 0x00));
            shadowInner.Margin = new Thickness(-1, 1, -1, -1);
            shadowInner.IsHitTestVisible = false;
            outer.Children.Add(shadowInner);

            _card = new Border();
            _card.CornerRadius = new CornerRadius(20);
            _card.BorderThickness = new Thickness(1);
            _card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));

            _glowBrush = new RadialGradientBrush();
            _glowBrush.GradientOrigin = new Point(0.5, 0.34);
            _glowBrush.Center = new Point(0.5, 0.34);
            _glowBrush.RadiusX = 0.72;
            _glowBrush.RadiusY = 0.48;
            _glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFA, 0x30, 0x1A, 0x26), 0.0));
            _glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFA, 0x16, 0x14, 0x1A), 0.65));
            _glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFA, 0x11, 0x10, 0x14), 1.0));
            _card.Background = _glowBrush;

            StackPanel rootStack = new StackPanel();
            _card.Child = rootStack;

            // TOP BAR (used in Portrait mode)
            _topBar = new Border();
            _topBar.Padding = new Thickness(14, 9, 12, 7);
            _topBar.BorderThickness = new Thickness(0, 0, 0, 1);
            _topBar.BorderBrush = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));

            _headerGrid = new Grid();
            _headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel brandRow = new StackPanel();
            brandRow.Orientation = Orientation.Horizontal;
            brandRow.VerticalAlignment = VerticalAlignment.Center;

            Border miniBadge = new Border();
            miniBadge.Width = 18;
            miniBadge.Height = 18;
            miniBadge.CornerRadius = new CornerRadius(5);
            miniBadge.Background = new SolidColorBrush(Color.FromRgb(0xF4, 0x62, 0xC2));
            miniBadge.Margin = new Thickness(0, 0, 7, 0);
            miniBadge.VerticalAlignment = VerticalAlignment.Center;
            EqualizerBarsControl miniEq = new EqualizerBarsControl { Width = 9, Height = 9, IsPlaying = false };
            miniBadge.Child = miniEq;
            brandRow.Children.Add(miniBadge);

            TextBlock brandText = new TextBlock();
            brandText.Text = "TaskbarMedia";
            brandText.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            brandText.FontSize = 12.0;
            brandText.FontWeight = FontWeights.SemiBold;
            brandText.Foreground = new SolidColorBrush(Color.FromArgb(0xEC, 0xFF, 0xFF, 0xFF));
            brandText.VerticalAlignment = VerticalAlignment.Center;
            brandRow.Children.Add(brandText);
            Grid.SetColumn(brandRow, 0);
            _headerGrid.Children.Add(brandRow);

            _gearBtn = new Border();
            _gearBtn.Width = 26;
            _gearBtn.Height = 26;
            _gearBtn.CornerRadius = new CornerRadius(13);
            _gearBtn.Background = Brushes.Transparent;
            _gearBtn.Cursor = Cursors.Hand;

            Path gearPath = new Path();
            gearPath.Data = GearGeometry;
            gearPath.Stroke = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
            gearPath.StrokeThickness = 1.4;
            gearPath.Width = 14;
            gearPath.Height = 14;
            gearPath.Stretch = Stretch.Uniform;
            gearPath.HorizontalAlignment = HorizontalAlignment.Center;
            gearPath.VerticalAlignment = VerticalAlignment.Center;
            _gearBtn.Child = gearPath;

            _gearBtn.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                _gearBtn.Background = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            };
            _gearBtn.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                _gearBtn.Background = Brushes.Transparent;
            };
            _gearBtn.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (SharedContextMenu != null)
                {
                    SharedContextMenu.PlacementTarget = _gearBtn;
                    SharedContextMenu.IsOpen = true;
                }
            };
            Grid.SetColumn(_gearBtn, 1);
            _headerGrid.Children.Add(_gearBtn);
            _topBar.Child = _headerGrid;
            rootStack.Children.Add(_topBar);

            // BODY container
            _body = new StackPanel();
            rootStack.Children.Add(_body);

            // Layout host containers
            _portraitHost = new StackPanel();
            _compactHost = new Grid();
            _compactTopRow = new Grid();
            _compactTopRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _compactTopRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _compactTopRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _compactRightCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _compactActionRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // STATUS PILL + LOGO SWITCHER
            _statusRow = new Grid();
            _statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _statusPill = new Border();
            _statusPill.HorizontalAlignment = HorizontalAlignment.Left;
            _statusPill.CornerRadius = new CornerRadius(10);
            _statusPill.Background = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
            _statusPill.Padding = new Thickness(8, 3, 9, 3);
            _statusPill.Cursor = Cursors.Hand;
            _statusPill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.BringActiveAppToFront();
                HideCard();
            };

            StackPanel statusInner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _statusDot = new Border
            {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5),
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0xD7, 0x60)),
                Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
            };
            statusInner.Children.Add(_statusDot);

            _statusText = new TextBlock
            {
                Text = "Conectado a Spotify",
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 10.5, FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromArgb(0xDC, 0xFF, 0xFF, 0xFF)),
                VerticalAlignment = VerticalAlignment.Center
            };
            statusInner.Children.Add(_statusText);
            _statusPill.Child = statusInner;

            _switcherWrap = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                VerticalAlignment = VerticalAlignment.Center,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            _switcherPanel = new StackPanel { Orientation = Orientation.Horizontal };
            _switcherWrap.Child = _switcherPanel;

            // HERO ALBUM ART (no dark offset shadow strip underneath!)
            _heroContainer = new Grid();
            _heroContainer.Cursor = Cursors.Hand;
            _heroContainer.UseLayoutRounding = true;
            _heroContainer.SnapsToDevicePixels = true;
            _heroContainer.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount >= 2)
                {
                    _controller.BringActiveAppToFront();
                    HideCard();
                }
            };

            _artFrame = new Border();
            _artFrame.HorizontalAlignment = HorizontalAlignment.Left;
            _artFrame.VerticalAlignment = VerticalAlignment.Top;
            _artFrame.Background = new SolidColorBrush(Color.FromArgb(0x30, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            _artFrame.UseLayoutRounding = true;
            _artFrame.SnapsToDevicePixels = true;

            Grid artInner = new Grid();
            _artFallback = new Path
            {
                Data = UiHelpers.MusicNoteGeometry,
                Stroke = new SolidColorBrush(_currentAccent),
                Fill = new SolidColorBrush(_currentAccent),
                StrokeThickness = 1.8,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            artInner.Children.Add(_artFallback);

            _artImage = new Image
            {
                Stretch = Stretch.UniformToFill,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(_artImage, BitmapScalingMode.Fant);
            artInner.Children.Add(_artImage);
            _artFrame.Child = artInner;
            _heroContainer.Children.Add(_artFrame);

            _eqBadge = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(_currentAccent),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x14, 0x12, 0x18)),
                BorderThickness = new Thickness(2.2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            _eqBars = new EqualizerBarsControl { Width = 13, Height = 13 };
            _eqBadge.Child = _eqBars;
            _heroContainer.Children.Add(_eqBadge);

            // TITLE & ARTIST
            _metaStack = new StackPanel();
            _titleText = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _metaStack.Children.Add(_titleText);

            _artistText = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(_currentAccent),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _metaStack.Children.Add(_artistText);

            // TIMELINE ROW
            _timelineRow = new Grid();
            _timelineRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _timelineRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _timelineRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _elapsedText = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI"),
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                Text = "0:00"
            };
            Grid.SetColumn(_elapsedText, 0);
            _timelineRow.Children.Add(_elapsedText);

            _progressControl = new WavyProgressControl { Height = 20 };
            _progressControl.SeekPreview += OnSeekPreview;
            _progressControl.SeekCommitted += OnSeekCommitted;
            Grid.SetColumn(_progressControl, 1);
            _timelineRow.Children.Add(_progressControl);

            _totalText = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI"),
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                Text = "0:00"
            };
            Grid.SetColumn(_totalText, 2);
            _timelineRow.Children.Add(_totalText);

            // TRANSPORT BUTTONS (borderless dynamic-accent glyphs matching reference)
            _btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            _shuffleBtn = CreateToggleStrokeButton(UiHelpers.ShuffleGeometry, out _shufflePath, out _shuffleDot, delegate()
            {
                _isShuffleActive = !_isShuffleActive;
                _suppressShufflePollUntilUtc = DateTime.UtcNow.AddMilliseconds(450);
                UpdateShuffleVisual();
                string src = GetActiveBridgeSource();
                if (src != null) _spotifyBridge.ToggleShuffle(src);
                else _controller.ToggleShuffle();
            });
            _btnRow.Children.Add(_shuffleBtn);

            _prevBtn = UiHelpers.CreateIconButton(
                36, UiHelpers.PrevBarGeometry, 17, new SolidColorBrush(_currentAccent),
                false, Brushes.Transparent, "", delegate() { _controller.SkipPrevious(); });
            _btnRow.Children.Add(_prevBtn);

            _playPauseBtn = UiHelpers.CreateIconButton(
                44, UiHelpers.PauseGeometry, 23, new SolidColorBrush(_currentAccent),
                false, Brushes.Transparent, "", delegate() { _controller.TogglePlayPause(); });
            _playPausePath = (Path)_playPauseBtn.Child;
            _btnRow.Children.Add(_playPauseBtn);

            _nextBtn = UiHelpers.CreateIconButton(
                36, UiHelpers.NextBarGeometry, 17, new SolidColorBrush(_currentAccent),
                false, Brushes.Transparent, "", delegate() { _controller.SkipNext(); });
            _btnRow.Children.Add(_nextBtn);

            _queueBtn = CreateToggleStrokeButton(UiHelpers.QueueGeometry, out _queueBtnIcon, out _queueBtnDot, delegate()
            {
                ToggleQueuePanel();
            });
            _queueBtnIcon.Fill = _queueBtnIcon.Stroke;
            _btnRow.Children.Add(_queueBtn);

            // VOLUME ROW
            _volRow = new Grid();
            _volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _volIconBtn = new Border
            {
                Width = 24, Height = 20, CornerRadius = new CornerRadius(5),
                Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 6, 0)
            };
            _volIconPath = new Path
            {
                Data = UiHelpers.VolumeGeometry,
                Stroke = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)),
                StrokeThickness = 1.4,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeStartLineCap = PenLineCap.Round,
                Fill = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)),
                Width = 14, Height = 14, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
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
                string src = GetActiveBridgeSource();
                if (src != null)
                {
                    _spotifyBridge.ToggleMute(src);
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
            _volRow.Children.Add(_volIconBtn);

            _volSlider = new SleekSliderControl { VerticalAlignment = VerticalAlignment.Center };
            _volSlider.ValueChanged += delegate(double val)
            {
                float fVal = (float)val;
                string src = GetActiveBridgeSource();
                if (src != null)
                {
                    _spotifyBridge.SetVolume(src, fVal);
                    _suppressVolumePollUntilUtc = DateTime.UtcNow.AddMilliseconds(350);
                }
                else
                {
                    AudioVolume.SetVolume(_snapshot.ProcessNames, fVal);
                }
                bool m = fVal <= 0.005f;
                if (_lastVolMutedVisual != m)
                {
                    _lastVolMutedVisual = m;
                    _volIconPath.Data = m ? UiHelpers.VolumeMuteGeometry : UiHelpers.VolumeGeometry;
                }
            };
            Grid.SetColumn(_volSlider, 1);
            _volRow.Children.Add(_volSlider);

            // QUEUE PANEL (shared across both styles)
            _queuePanel = new Border
            {
                Margin = new Thickness(0, 12, 0, 0),
                Padding = new Thickness(0, 10, 0, 0),
                BorderThickness = new Thickness(0, 1, 0, 0),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
                Visibility = Visibility.Collapsed
            };

            Grid qLayout = new Grid();
            qLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            qLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(156) });

            Grid qHeader = new Grid { Margin = new Thickness(2, 0, 2, 6) };
            qHeader.Children.Add(new TextBlock
            {
                Text = "Siguiente en cola",
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 11.5, FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(0xDC, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Left
            });

            _queueCountText = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI"),
                FontSize = 10.0,
                Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            qHeader.Children.Add(_queueCountText);
            Grid.SetRow(qHeader, 0);
            qLayout.Children.Add(qHeader);

            ScrollViewer qScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Template = CreateSleekScrollViewerTemplate()
            };
            _queueListStack = new StackPanel();
            qScroll.Content = _queueListStack;
            Grid.SetRow(qScroll, 1);
            qLayout.Children.Add(qScroll);
            _queuePanel.Child = qLayout;

            if (_spotifyBridge != null)
                _spotifyBridge.QueueUpdated += OnBridgeQueueUpdated;

            outer.Children.Add(_card);
            Content = outer;
        }

        private void DetachControl(FrameworkElement el)
        {
            Panel p = el.Parent as Panel;
            if (p != null) p.Children.Remove(el);
        }

        public void ApplyLayoutStyle()
        {
            string style = (_settings != null && _settings.FlyoutStyle == "compact") ? "compact" : "portrait";
            bool changed = (_appliedStyle != style);
            _appliedStyle = style;

            DetachControl(_statusRow);
            DetachControl(_statusPill);
            DetachControl(_switcherWrap);
            DetachControl(_gearBtn);
            DetachControl(_compactActionRow);
            DetachControl(_heroContainer);
            DetachControl(_metaStack);
            DetachControl(_timelineRow);
            DetachControl(_btnRow);
            DetachControl(_volRow);
            DetachControl(_queuePanel);

            _body.Children.Clear();
            _portraitHost.Children.Clear();
            _compactHost.Children.Clear();
            _compactHost.RowDefinitions.Clear();
            _compactTopRow.Children.Clear();
            _compactRightCol.Children.Clear();
            _compactActionRow.Children.Clear();
            _statusRow.Children.Clear();

            if (style == "compact")
            {
                _topBar.Visibility = Visibility.Collapsed;
                _body.Margin = new Thickness(16, 14, 16, 12);

                _glowBrush.GradientOrigin = new Point(0.16, 0.42);
                _glowBrush.Center = new Point(0.16, 0.42);
                _glowBrush.RadiusX = 0.55;
                _glowBrush.RadiusY = 0.90;

                _heroContainer.Width = 80;
                _heroContainer.Height = 80;
                _heroContainer.HorizontalAlignment = HorizontalAlignment.Left;
                _heroContainer.Margin = new Thickness(0, 0, 12, 0);

                _artFrame.Width = 76;
                _artFrame.Height = 76;
                _artFrame.CornerRadius = new CornerRadius(14);
                _artFrame.Clip = new RectangleGeometry(new Rect(0, 0, 76, 76), 14, 14);
                _artFallback.Width = 28;
                _artFallback.Height = 28;
                _eqBadge.Margin = new Thickness(0);

                _metaStack.VerticalAlignment = VerticalAlignment.Center;
                _metaStack.Margin = new Thickness(0, 0, 10, 0);
                _titleText.FontSize = 15.5;
                _titleText.TextAlignment = TextAlignment.Left;
                _titleText.Margin = new Thickness(0, 0, 0, 1);
                _artistText.FontSize = 12.2;
                _artistText.TextAlignment = TextAlignment.Left;
                _artistText.Margin = new Thickness(0, 0, 0, 6);

                _switcherWrap.HorizontalAlignment = HorizontalAlignment.Left;
                _switcherWrap.Margin = new Thickness(0);
                _gearBtn.Margin = new Thickness(6, 0, 0, 0);
                _gearBtn.VerticalAlignment = VerticalAlignment.Center;
                _compactActionRow.Children.Add(_switcherWrap);
                _compactActionRow.Children.Add(_gearBtn);
                _metaStack.Children.Remove(_compactActionRow);
                _metaStack.Children.Add(_compactActionRow);

                _shuffleBtn.Margin = new Thickness(0, 0, 2, 0);
                _prevBtn.Margin = new Thickness(0, 0, 2, 0);
                _playPauseBtn.Margin = new Thickness(0, 0, 2, 0);
                _nextBtn.Margin = new Thickness(0, 0, 2, 0);
                _queueBtn.Margin = new Thickness(0);

                _volRow.Margin = new Thickness(0, 6, 0, 0);
                _compactRightCol.Width = 192;
                _compactRightCol.Children.Add(_btnRow);
                _compactRightCol.Children.Add(_volRow);

                Grid.SetColumn(_heroContainer, 0);
                Grid.SetColumn(_metaStack, 1);
                Grid.SetColumn(_compactRightCol, 2);
                _compactTopRow.Children.Add(_heroContainer);
                _compactTopRow.Children.Add(_metaStack);
                _compactTopRow.Children.Add(_compactRightCol);

                _timelineRow.Margin = new Thickness(0, 12, 0, 0);

                _compactHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _compactHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _compactHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(_compactTopRow, 0);
                Grid.SetRow(_timelineRow, 1);
                Grid.SetRow(_queuePanel, 2);
                _compactHost.Children.Add(_compactTopRow);
                _compactHost.Children.Add(_timelineRow);
                _compactHost.Children.Add(_queuePanel);

                _body.Children.Add(_compactHost);
            }
            else
            {
                _topBar.Visibility = Visibility.Visible;
                _body.Margin = new Thickness(18, 12, 18, 14);

                _glowBrush.GradientOrigin = new Point(0.5, 0.34);
                _glowBrush.Center = new Point(0.5, 0.34);
                _glowBrush.RadiusX = 0.72;
                _glowBrush.RadiusY = 0.48;

                _metaStack.Children.Remove(_compactActionRow);
                _metaStack.Children.Remove(_switcherWrap);

                _gearBtn.Margin = new Thickness(0);
                Grid.SetColumn(_gearBtn, 1);
                _headerGrid.Children.Add(_gearBtn);

                _statusRow.Margin = new Thickness(0, 0, 0, 14);
                Grid.SetColumn(_statusPill, 0);
                Grid.SetColumn(_switcherWrap, 1);
                _statusRow.Children.Add(_statusPill);
                _statusRow.Children.Add(_switcherWrap);

                // Exact square frame with NO dark protruding strip below!
                _heroContainer.Width = 148;
                _heroContainer.Height = 148;
                _heroContainer.HorizontalAlignment = HorizontalAlignment.Center;
                _heroContainer.Margin = new Thickness(0, 0, 0, 14);

                _artFrame.Width = 148;
                _artFrame.Height = 148;
                _artFrame.CornerRadius = new CornerRadius(14);
                _artFrame.Clip = new RectangleGeometry(new Rect(0, 0, 148, 148), 14, 14);
                _artFallback.Width = 44;
                _artFallback.Height = 44;
                _eqBadge.Margin = new Thickness(0, 0, -4, -4);

                _metaStack.VerticalAlignment = VerticalAlignment.Top;
                _metaStack.Margin = new Thickness(0);
                _titleText.FontSize = 15.5;
                _titleText.TextAlignment = TextAlignment.Center;
                _titleText.Margin = new Thickness(4, 0, 4, 2);
                _artistText.FontSize = 12.5;
                _artistText.TextAlignment = TextAlignment.Center;
                _artistText.Margin = new Thickness(4, 0, 4, 14);

                _timelineRow.Margin = new Thickness(0, 0, 0, 12);

                _btnRow.Margin = new Thickness(0, 0, 0, 14);
                _shuffleBtn.Margin = new Thickness(0, 0, 10, 0);
                _prevBtn.Margin = new Thickness(0, 0, 10, 0);
                _playPauseBtn.Margin = new Thickness(0, 0, 10, 0);
                _nextBtn.Margin = new Thickness(0, 0, 10, 0);
                _queueBtn.Margin = new Thickness(0);

                _volRow.Margin = new Thickness(0);

                _portraitHost.Children.Add(_statusRow);
                _portraitHost.Children.Add(_heroContainer);
                _portraitHost.Children.Add(_metaStack);
                _portraitHost.Children.Add(_timelineRow);
                _portraitHost.Children.Add(_btnRow);
                _portraitHost.Children.Add(_volRow);
                _portraitHost.Children.Add(_queuePanel);

                _body.Children.Add(_portraitHost);
            }

            UpdateWindowDimensions(changed && _isOpen);
        }

        private void UpdateWindowDimensions(bool adjustAnchor)
        {
            bool isCompact = (_appliedStyle == "compact");
            double targetW = isCompact ? CompactWidth : PortraitWidth;
            double targetH = _queueExpanded
                ? (isCompact ? CompactExpandedHeight : PortraitExpandedHeight)
                : (isCompact ? CompactCollapsedHeight : PortraitCollapsedHeight);

            double oldW = Width;
            if (Math.Abs(Width - targetW) > 0.5) Width = targetW;
            if (Math.Abs(Height - targetH) > 0.5)
            {
                Height = targetH;
                if (adjustAnchor && _anchorBottomDip > 0)
                {
                    BeginAnimation(TopProperty, null);
                    Top = Math.Max(8, _anchorBottomDip - targetH);
                }
            }
            if (adjustAnchor && Math.Abs(oldW - targetW) > 0.5)
            {
                double workRight = SystemParameters.WorkArea.Right;
                if (Left + Width > workRight + 4) Left = workRight - Width + 4;
            }
        }

        private Border CreateToggleStrokeButton(Geometry geo, out Path pathOut, out Ellipse dotOut, Action onClick)
        {
            Border btn = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
                Background = Brushes.Transparent, Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            ScaleTransform scale = new ScaleTransform(1.0, 1.0);
            btn.RenderTransform = scale;

            Grid inner = new Grid();
            Path p = new Path
            {
                Data = geo,
                Stroke = new SolidColorBrush(Color.FromArgb(0x8A, _currentAccent.R, _currentAccent.G, _currentAccent.B)),
                StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 14, Height = 14, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            inner.Children.Add(p);

            Ellipse dot = new Ellipse
            {
                Width = 3.2, Height = 3.2,
                Fill = new SolidColorBrush(_currentAccent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 2),
                Visibility = Visibility.Collapsed
            };
            inner.Children.Add(dot);

            btn.Child = inner;
            btn.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                btn.Background = SharedHoverBrush;
                scale.ScaleX = 1.06;
                scale.ScaleY = 1.06;
            };
            btn.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
                if (btn == _shuffleBtn) UpdateShuffleVisual();
                else if (btn == _queueBtn) UpdateQueueBtnVisual();
            };
            btn.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                scale.ScaleX = 0.92;
                scale.ScaleY = 0.92;
                if (onClick != null) onClick();
            };
            btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                scale.ScaleX = btn.IsMouseOver ? 1.06 : 1.0;
                scale.ScaleY = btn.IsMouseOver ? 1.06 : 1.0;
            };

            pathOut = p;
            dotOut = dot;
            return btn;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyOverlayWindowStyles(_hwnd, false);
        }

        private void OnDeactivated(object sender, EventArgs e)
        {
            if (_isOpen) HideCard();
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
            _totalText.Text = UiHelpers.FormatTime(dur);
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
            if ((DateTime.UtcNow - _lastClosedUtc).TotalMilliseconds < 180)
                return;

            ShowNearWidget(widgetRectDip, false);
        }

        public void ShowNearWidget(Rect widgetRectDip)
        {
            ShowNearWidget(widgetRectDip, false);
        }

        public void ShowNearWidget(Rect widgetRectDip, bool openedByHover)
        {
            if (!_snapshot.HasMedia) return;

            ApplyLayoutStyle();
            string activeSrc = GetActiveBridgeSource();
            bool wantQueue = _settings.QueueOpen && activeSrc != null && _spotifyBridge.SourceHasQueue(activeSrc);
            SetQueueExpanded(wantQueue, false);

            string pos = NativeMethods.ResolveEffectivePosition(_settings.WidgetPosition);
            double targetLeft;
            if (pos == "center")
                targetLeft = widgetRectDip.Left + (widgetRectDip.Width - Width) / 2.0;
            else if (pos == "right")
                targetLeft = widgetRectDip.Right - Width + 4.0;
            else
                targetLeft = widgetRectDip.Left - 4.0;

            double targetTop = widgetRectDip.Top - Height + 2;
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
            UpdateQueueBtnVisual();
            UpdateTimelineUi();
            TryRefreshHdCover();

            if (wantQueue && activeSrc != null)
            {
                RenderQueueItems(_spotifyBridge.GetQueueSnapshot(activeSrc), true);
                _spotifyBridge.RequestQueue(activeSrc);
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
                    TrimIdleMemory();
                }
            };
            BeginAnimation(OpacityProperty, fade);
        }

        private void TrimIdleMemory()
        {
            // Keep only active HD cover; clear queue thumbnails when queue is collapsed
            if (_hdArtCache.Count > 1)
            {
                BitmapImage keep = null;
                if (!string.IsNullOrEmpty(_activeHdUrl))
                    _hdArtCache.TryGetValue(_activeHdUrl, out keep);
                _hdArtCache.Clear();
                if (keep != null && !string.IsNullOrEmpty(_activeHdUrl))
                    _hdArtCache[_activeHdUrl] = keep;
            }
            if (!_queueExpanded && _queueArtCache.Count > 0)
            {
                _queueArtCache.Clear();
            }
            else if (_queueArtCache.Count > 18)
            {
                _queueArtCache.Clear();
            }

            DateTime now = DateTime.UtcNow;
            if ((now - _lastMemTrimUtc).TotalSeconds < 20) return;
            _lastMemTrimUtc = now;

            Task.Run(delegate()
            {
                try
                {
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                    NativeMethods.TrimWorkingSet();
                }
                catch { }
            });
        }

        private void ToggleQueuePanel()
        {
            string src = GetActiveBridgeSource();
            if (src == null || !_spotifyBridge.SourceHasQueue(src)) return;
            bool expand = !_queueExpanded;
            _settings.QueueOpen = expand;
            _settings.Save();
            SetQueueExpanded(expand, true);
            if (expand)
            {
                RenderQueueItems(_spotifyBridge.GetQueueSnapshot(src), true);
                _spotifyBridge.RequestQueue(src);
            }
        }

        private void SetQueueExpanded(bool expand, bool adjustTop)
        {
            _queueExpanded = expand;
            _queuePanel.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            UpdateQueueBtnVisual();
            UpdateWindowDimensions(adjustTop);
        }

        private void UpdateQueueBtnVisual()
        {
            if (_queueBtn == null) return;
            string src = GetActiveBridgeSource();
            if (src == null || !_spotifyBridge.SourceHasQueue(src))
            {
                _queueBtn.Visibility = Visibility.Collapsed;
                if (_queueExpanded) SetQueueExpanded(false, true);
                return;
            }
            _queueBtn.Visibility = Visibility.Visible;
            if (_settings.QueueOpen && !_queueExpanded && _isOpen)
            {
                SetQueueExpanded(true, true);
                RenderQueueItems(_spotifyBridge.GetQueueSnapshot(src), true);
                _spotifyBridge.RequestQueue(src);
            }
            if (_queueExpanded)
            {
                SolidColorBrush acc = new SolidColorBrush(_currentAccent);
                acc.Freeze();
                SolidColorBrush bg = new SolidColorBrush(Color.FromArgb(0x2A, _currentAccent.R, _currentAccent.G, _currentAccent.B));
                bg.Freeze();
                _queueBtnIcon.Stroke = acc;
                _queueBtnIcon.Fill = acc;
                _queueBtnDot.Fill = acc;
                _queueBtnDot.Visibility = Visibility.Visible;
                _queueBtn.Background = bg;
            }
            else
            {
                SolidColorBrush muted = new SolidColorBrush(Color.FromArgb(0x8A, _currentAccent.R, _currentAccent.G, _currentAccent.B));
                muted.Freeze();
                _queueBtnIcon.Stroke = muted;
                _queueBtnIcon.Fill = muted;
                _queueBtnDot.Visibility = Visibility.Collapsed;
                _queueBtn.Background = _queueBtn.IsMouseOver
                    ? SharedHoverBrush
                    : Brushes.Transparent;
            }
        }

        private void OnBridgeQueueUpdated()
        {
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                string src = GetActiveBridgeSource();
                if (_isOpen && _queueExpanded && src != null && _spotifyBridge != null)
                    RenderQueueItems(_spotifyBridge.GetQueueSnapshot(src), false);
            }));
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

            Color glowColor = Color.FromArgb(0xFA,
                (byte)Math.Min(255, 0x18 + (_currentAccent.R * 0.22)),
                (byte)Math.Min(255, 0x14 + (_currentAccent.G * 0.16)),
                (byte)Math.Min(255, 0x1A + (_currentAccent.B * 0.22)));
            _glowBrush.GradientStops[0].Color = glowColor;

            SolidColorBrush accBrush = new SolidColorBrush(_currentAccent);
            accBrush.Freeze();

            _titleText.Text = _snapshot.Title;
            _artistText.Text = _snapshot.Artist;
            _artistText.Foreground = accBrush;

            _statusDot.Background = accBrush;
            string bridgeSrc = GetActiveBridgeSource();
            if (_snapshot.SourceName == "Spotify" && bridgeSrc == SpotifyBridge.SourceSpotify)
                _statusText.Text = "Conectado a Spotify";
            else if (bridgeSrc == SpotifyBridge.SourceBrowser)
                _statusText.Text = "Conectado a " + _snapshot.SourceName;
            else
                _statusText.Text = _snapshot.SourceName;

            RebuildSourceLogoSwitcher();

            SolidColorBrush artBg = new SolidColorBrush(Color.FromArgb(0x30, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            artBg.Freeze();
            _artFrame.Background = artBg;
            _artFallback.Stroke = accBrush;
            _artFallback.Fill = accBrush;

            string trackKey = _snapshot.AppId + "|" + _snapshot.Title + "|" + _snapshot.Artist;
            bool trackChanged = !string.Equals(trackKey, _activeArtTrackKey, StringComparison.Ordinal);
            if (trackChanged)
            {
                _activeArtTrackKey = trackKey;
                _activeHdUrl = "";
                if (_isOpen && _queueExpanded && bridgeSrc != null && _spotifyBridge != null)
                    _spotifyBridge.RequestQueue(bridgeSrc);
            }

            if (string.IsNullOrEmpty(_activeHdUrl))
            {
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
            }

            SolidColorBrush iconFgBrush = new SolidColorBrush(ColorExtractor.GetContrastTextColor(_currentAccent));
            iconFgBrush.Freeze();

            _eqBadge.Background = accBrush;
            _eqBars.BarBrush = iconFgBrush;
            _eqBars.IsPlaying = _snapshot.IsPlaying;

            _playPauseBtn.Background = Brushes.Transparent;
            _playPausePath.Data = _snapshot.IsPlaying ? UiHelpers.PauseGeometry : UiHelpers.PlayGeometry;
            _playPausePath.Fill = accBrush;
            ((Path)_prevBtn.Child).Fill = accBrush;
            ((Path)_nextBtn.Child).Fill = accBrush;

            _volSlider.AccentColor = _currentAccent;
            _progressControl.AccentColor = _currentAccent;
            _progressControl.IsPlaying = _snapshot.IsPlaying;

            RefreshShuffleUi();
            UpdateQueueBtnVisual();
            UpdateTimelineUi();
            TryRefreshHdCover();
        }

        private void TryRefreshHdCover()
        {
            string src = GetActiveBridgeSource();
            if (src == null) return;
            string hdUrl;
            if (!_spotifyBridge.TryGetArtUrl(src, out hdUrl) || string.IsNullOrEmpty(hdUrl)) return;
            if (string.Equals(hdUrl, _activeHdUrl, StringComparison.Ordinal)) return;

            BitmapImage cached;
            if (_hdArtCache.TryGetValue(hdUrl, out cached) && cached != null)
            {
                _activeHdUrl = hdUrl;
                _artImage.Source = cached;
                _artFallback.Visibility = Visibility.Collapsed;
                return;
            }

            lock (_hdArtInFlight)
            {
                if (_hdArtInFlight.Contains(hdUrl)) return;
                _hdArtInFlight.Add(hdUrl);
            }

            string expectedTrack = _activeArtTrackKey;
            Task.Run(delegate()
            {
                // 300px stays razor-sharp even at 200% DPI for the 148x148 frame while using ~30% less RAM than 360px
                BitmapImage bmp = DownloadBitmap(hdUrl, 300);
                lock (_hdArtInFlight) { _hdArtInFlight.Remove(hdUrl); }
                if (bmp == null) return;

                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_hdArtCache.Count >= 4) _hdArtCache.Clear();
                    _hdArtCache[hdUrl] = bmp;
                    // Apply only if this URL is still for the active bridge source
                    string currentUrl;
                    string currentSrc = GetActiveBridgeSource();
                    if (currentSrc != null && _spotifyBridge.TryGetArtUrl(currentSrc, out currentUrl) &&
                        string.Equals(currentUrl, hdUrl, StringComparison.Ordinal))
                    {
                        _activeHdUrl = hdUrl;
                        _artImage.Source = bmp;
                        _artFallback.Visibility = Visibility.Collapsed;
                    }
                    else if (string.Equals(_activeArtTrackKey, expectedTrack, StringComparison.Ordinal))
                    {
                        _activeHdUrl = hdUrl;
                        _artImage.Source = bmp;
                        _artFallback.Visibility = Visibility.Collapsed;
                    }
                }));
            });
        }

        private static BitmapImage DownloadBitmap(string url, int decodeWidth)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "Mozilla/5.0";
                req.KeepAlive = false;
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                using (WebResponse resp = req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                using (MemoryStream ms = new MemoryStream(16384))
                {
                    byte[] tmp = new byte[4096];
                    int n;
                    while ((n = stream.Read(tmp, 0, tmp.Length)) > 0)
                    {
                        ms.Write(tmp, 0, n);
                        if (ms.Length > 2 * 1024 * 1024) break;
                    }
                    if (ms.Length > 16)
                    {
                        ms.Position = 0;
                        BitmapImage loaded = new BitmapImage();
                        loaded.BeginInit();
                        loaded.CacheOption = BitmapCacheOption.OnLoad;
                        loaded.DecodePixelWidth = decodeWidth;
                        loaded.StreamSource = ms;
                        loaded.EndInit();
                        loaded.Freeze();
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                AppSettings.LogError("DownloadBitmap", ex);
            }
            return null;
        }

        private void RebuildSourceLogoSwitcher()
        {
            _switcherPanel.Children.Clear();
            List<MediaSessionItem> sessions = _snapshot.Sessions;
            if (sessions == null || sessions.Count == 0)
            {
                _switcherWrap.Visibility = Visibility.Collapsed;
                return;
            }
            _switcherWrap.Visibility = Visibility.Visible;

            for (int i = 0; i < sessions.Count; i++)
            {
                MediaSessionItem item = sessions[i];
                bool isActive = (i == _snapshot.ActiveSessionIndex);

                Border tab = new Border
                {
                    Width = 30, Height = 24, CornerRadius = new CornerRadius(7),
                    UseLayoutRounding = true, SnapsToDevicePixels = true,
                    Cursor = Cursors.Hand,
                    Background = isActive ? SharedActiveTabBrush : Brushes.Transparent,
                    Opacity = isActive ? 1.0 : 0.55
                };
                tab.Child = CreateAppLogoVisual(item.DisplayName, item.ProcessNames, isActive);

                string targetAppId = item.AppId;
                tab.MouseEnter += delegate(object s, MouseEventArgs e)
                {
                    if (!isActive)
                    {
                        tab.Opacity = 0.90;
                        tab.Background = SharedTabHoverBrush;
                    }
                };
                tab.MouseLeave += delegate(object s, MouseEventArgs e)
                {
                    tab.Opacity = isActive ? 1.0 : 0.55;
                    tab.Background = isActive ? SharedActiveTabBrush : Brushes.Transparent;
                };
                tab.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    if (isActive)
                    {
                        _controller.BringActiveAppToFront();
                        HideCard();
                    }
                    else
                    {
                        _controller.SelectSession(targetAppId);
                    }
                };
                _switcherPanel.Children.Add(tab);
            }
        }

        private UIElement CreateAppLogoVisual(string displayName, string[] processNames, bool isActive)
        {
            string key = (displayName ?? "").ToLowerInvariant();
            BitmapSource realIcon;
            if (!_appIconCache.TryGetValue(key, out realIcon))
            {
                realIcon = NativeMethods.TryExtractProcessIcon(processNames);
                if (realIcon != null) _appIconCache[key] = realIcon;
            }

            if (realIcon != null)
            {
                Image img = new Image
                {
                    Source = realIcon, Width = 18, Height = 18,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    UseLayoutRounding = true, SnapsToDevicePixels = true
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Fant);
                return img;
            }

            Canvas c = new Canvas { Width = 20, Height = 20 };
            if (key.Contains("spotify"))
            {
                c.Children.Add(new Ellipse { Width = 20, Height = 20, Fill = new SolidColorBrush(Color.FromRgb(0x1E, 0xD7, 0x60)) });
                c.Children.Add(new Path
                {
                    Data = SpotifyWavesGeometry,
                    Stroke = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x12)),
                    StrokeThickness = 1.6,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                });
            }
            else
            {
                c.Children.Add(new Path
                {
                    Data = GlobeGeometry,
                    Stroke = new SolidColorBrush(isActive ? Colors.White : Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)),
                    StrokeThickness = 1.6
                });
            }
            return new Viewbox
            {
                Width = 16, Height = 16, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = c
            };
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (!_isOpen) return;

            DateTime now = DateTime.UtcNow;
            double dt = Math.Min(0.1, (now - _lastTickUtc).TotalSeconds);
            _lastTickUtc = now;

            _eqBars.Step(dt);

            if (!_progressControl.IsDragging)
                UpdateTimelineUi();

            if ((now - _lastVolumePollUtc).TotalMilliseconds >= 250 && !_volSlider.IsDragging && now >= _suppressVolumePollUntilUtc)
            {
                _lastVolumePollUtc = now;
                RefreshVolumeUi();
                TryRefreshHdCover();
                if (now >= _suppressShufflePollUntilUtc)
                    RefreshShuffleUi();
            }

            if (_openedByHover && !_progressControl.IsDragging && !_volSlider.IsDragging &&
                (SharedContextMenu == null || !SharedContextMenu.IsOpen))
            {
                bool overCard = IsMouseOver;
                bool overWidget = IsCursorOverWidget != null && IsCursorOverWidget();
                if (!overCard && !overWidget)
                {
                    if (_mouseOutsideSinceUtc == DateTime.MinValue)
                        _mouseOutsideSinceUtc = now;
                    else if ((now - _mouseOutsideSinceUtc).TotalMilliseconds >= 450)
                        HideCard();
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
                if (durSec != _lastTotalSec)
                {
                    _lastTotalSec = durSec;
                    _totalText.Text = UiHelpers.FormatTime(dur);
                }
                _progressControl.IsHitTestVisible = true;
            }
            else
            {
                _progressControl.Progress = 0;
                _elapsedText.Text = "En vivo";
                _totalText.Text = "";
                _progressControl.IsHitTestVisible = false;
            }
        }

        private string GetActiveBridgeSource()
        {
            if (_snapshot == null || !_snapshot.HasMedia || _spotifyBridge == null) return null;
            if (_snapshot.SourceName == "Spotify")
            {
                if (_spotifyBridge.IsSourceConnected(SpotifyBridge.SourceSpotify))
                    return SpotifyBridge.SourceSpotify;
                if (_spotifyBridge.IsSourceConnected(SpotifyBridge.SourceBrowser))
                    return SpotifyBridge.SourceBrowser;
                return null;
            }
            if (_spotifyBridge.IsSourceConnected(SpotifyBridge.SourceBrowser))
                return SpotifyBridge.SourceBrowser;
            return null;
        }

        private bool CanShowShuffle()
        {
            if (_snapshot == null || !_snapshot.HasMedia) return false;
            if (_snapshot.SourceName == "Spotify") return true;
            string src = GetActiveBridgeSource();
            if (src != null && _spotifyBridge.SourceHasShuffle(src)) return true;
            return _snapshot.CanShuffle;
        }

        private void RefreshShuffleUi()
        {
            if (!CanShowShuffle())
            {
                if (_shuffleBtn.Visibility != Visibility.Collapsed)
                    _shuffleBtn.Visibility = Visibility.Collapsed;
                return;
            }
            if (_shuffleBtn.Visibility != Visibility.Visible)
                _shuffleBtn.Visibility = Visibility.Visible;

            bool sh;
            string src = GetActiveBridgeSource();
            if (src != null && _spotifyBridge.SourceHasShuffle(src) && _spotifyBridge.TryGetShuffle(src, out sh))
                _isShuffleActive = sh;
            else if (_snapshot != null)
                _isShuffleActive = _snapshot.IsShuffleActive;

            if (_lastShuffleVisualState != _isShuffleActive || _lastShuffleAccent != _currentAccent)
                UpdateShuffleVisual();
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
                SolidColorBrush muted = new SolidColorBrush(Color.FromArgb(0x8A, _currentAccent.R, _currentAccent.G, _currentAccent.B));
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
            string src = GetActiveBridgeSource();
            if (src != null && _spotifyBridge.TryGetVolume(src, out spVol, out spMuted))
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

        private void RenderQueueItems(List<QueueTrackItem> items, bool isLoading)
        {
            _queueListStack.Children.Clear();
            if (items == null || items.Count == 0)
            {
                _queueCountText.Text = "";
                _queueListStack.Children.Add(new TextBlock
                {
                    Text = isLoading ? "Cargando cola..." : "No hay más canciones en la cola",
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    FontSize = 11.0,
                    Foreground = new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 32, 0, 0)
                });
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
            SolidColorBrush artBg = new SolidColorBrush(Color.FromArgb(0x28, _currentAccent.R, _currentAccent.G, _currentAccent.B));
            artBg.Freeze();

            for (int i = 0; i < items.Count; i++)
            {
                QueueTrackItem item = items[i];
                Border row = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(5, 4, 5, 4),
                    Margin = new Thickness(0, 0, 2, 1),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border artBox = new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(6),
                    Background = artBg,
                    Clip = new RectangleGeometry(new Rect(0, 0, 28, 28), 6, 6),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left
                };

                Grid artInner = new Grid();
                Path noteFallback = new Path
                {
                    Data = UiHelpers.MusicNoteGeometry,
                    Stroke = accBrush, Fill = accBrush, StrokeThickness = 1.2,
                    Width = 12, Height = 12, Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                artInner.Children.Add(noteFallback);

                Image artImg = new Image { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(artImg, BitmapScalingMode.Fant);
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

                StackPanel sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                TextBlock t = new TextBlock
                {
                    Text = item.Title,
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    FontSize = 11.2, FontWeight = FontWeights.SemiBold,
                    Foreground = titleBrush, TextTrimming = TextTrimming.CharacterEllipsis
                };
                sp.Children.Add(t);

                if (!string.IsNullOrEmpty(item.Artist))
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = item.Artist,
                        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                        FontSize = 9.8, Foreground = artistBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                }
                Grid.SetColumn(sp, 1);
                g.Children.Add(sp);

                if (item.DurationSec > 0)
                {
                    TextBlock d = new TextBlock
                    {
                        Text = UiHelpers.FormatTime(TimeSpan.FromSeconds(item.DurationSec)),
                        FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI"),
                        FontSize = 9.8, Foreground = numBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    };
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
                    string src = GetActiveBridgeSource();
                    if (!string.IsNullOrEmpty(targetUri) && src != null && _spotifyBridge != null)
                        _spotifyBridge.PlayUri(src, targetUri);
                };
                _queueListStack.Children.Add(row);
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
                BitmapImage bmp = DownloadBitmap(url, 64);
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
                        if (_queueArtCache.Count >= 18) _queueArtCache.Clear();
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
                _spotifyBridge.QueueUpdated -= OnBridgeQueueUpdated;
            _animTimer.Stop();
            Close();
        }
    }
}
