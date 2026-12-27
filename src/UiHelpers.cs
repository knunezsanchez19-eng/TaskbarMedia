using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TaskbarMedia
{
    internal static class UiHelpers
    {
        // Double rewind triangle
        public static readonly Geometry PrevGeometry = Geometry.Parse("M 11,4 L 3,10 L 11,16 Z M 19,4 L 11,10 L 19,16 Z");
        // Double fast-forward triangle
        public static readonly Geometry NextGeometry = Geometry.Parse("M 3,4 L 11,10 L 3,16 Z M 11,4 L 19,10 L 11,16 Z");
        // Clean skip previous (bar + triangle) matching portrait card reference
        public static readonly Geometry PrevBarGeometry = Geometry.Parse("M 4,4 L 6.3,4 L 6.3,16 L 4,16 Z M 16.5,4 L 7.5,10 L 16.5,16 Z");
        // Clean skip next (triangle + bar) matching portrait card reference
        public static readonly Geometry NextBarGeometry = Geometry.Parse("M 3.5,4 L 12.5,10 L 3.5,16 Z M 13.7,4 L 16,4 L 16,16 L 13.7,16 Z");
        // Crisp rounded Play triangle
        public static readonly Geometry PlayGeometry = Geometry.Parse("M 6,3.2 L 18,10 L 6,16.8 Z");
        // Sleek rounded Pause pills matching reference
        public static readonly Geometry PauseGeometry = Geometry.Parse("M 6.2,3 A 1.6,1.6 0 0 1 7.8,4.6 L 7.8,15.4 A 1.6,1.6 0 0 1 6.2,17 L 5.6,17 A 1.6,1.6 0 0 1 4,15.4 L 4,4.6 A 1.6,1.6 0 0 1 5.6,3 Z M 13.4,3 A 1.6,1.6 0 0 1 15,4.6 L 15,15.4 A 1.6,1.6 0 0 1 13.4,17 L 12.8,17 A 1.6,1.6 0 0 1 11.2,15.4 L 11.2,4.6 A 1.6,1.6 0 0 1 12.8,3 Z");
        // Speaker icon
        public static readonly Geometry VolumeGeometry = Geometry.Parse("M 3,7.5 L 6.5,7.5 L 11,3.5 L 11,16.5 L 6.5,12.5 L 3,12.5 Z M 13.5,6.8 C 14.8,7.9 14.8,12.1 13.5,13.2 M 15.6,4.6 C 18.2,7.1 18.2,12.9 15.6,15.4");
        // Muted speaker icon
        public static readonly Geometry VolumeMuteGeometry = Geometry.Parse("M 3,7.5 L 6.5,7.5 L 11,3.5 L 11,16.5 L 6.5,12.5 L 3,12.5 Z M 13.5,7 L 18.5,13 M 18.5,7 L 13.5,13");
        // Music note fallback icon
        public static readonly Geometry MusicNoteGeometry = Geometry.Parse("M 9,15.5 A 2.5,2.5 0 1 1 6.5,13 A 2.5,2.5 0 0 1 9,15.5 Z M 17,13.5 A 2.5,2.5 0 1 1 14.5,11 A 2.5,2.5 0 0 1 17,13.5 Z M 9,15.5 L 9,5 L 17,3.5 L 17,13.5");
        // Shuffle crossed-arrows icon (rendered with Stroke)
        public static readonly Geometry ShuffleGeometry = Geometry.Parse("M 2,5 L 6,5 C 8.5,5 9.5,15 12,15 L 17,15 M 14.5,12.5 L 17.5,15 L 14.5,17.5 M 2,15 L 6,15 C 7.2,15 7.9,13.2 8.7,11.2 M 10.6,6.8 C 11.2,5.6 11.6,5 12,5 L 17,5 M 14.5,2.5 L 17.5,5 L 14.5,7.5");
        // Queue / playback list icon (3 horizontal lines with tiny play marker)
        public static readonly Geometry QueueGeometry = Geometry.Parse("M 3,4.5 L 17,4.5 M 3,9.5 L 17,9.5 M 3,14.5 L 11,14.5 M 14,12.5 L 17.5,14.5 L 14,16.5 Z");

        public static string FormatTime(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            if (t.TotalHours >= 1)
                return string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
            return string.Format("{0}:{1:00}", (int)t.TotalMinutes, t.Seconds);
        }

        public static Border CreateIconButton(
            double size,
            Geometry iconGeo,
            double iconSize,
            Brush iconBrush,
            bool isFilledCircle,
            Brush circleFill,
            string tooltip,
            Action onClick)
        {
            Border btn = new Border();
            btn.Width = size;
            btn.Height = size;
            btn.CornerRadius = new CornerRadius(size / 2.0);
            btn.Background = isFilledCircle ? circleFill : Brushes.Transparent;
            btn.Cursor = Cursors.Hand;
            btn.RenderTransformOrigin = new Point(0.5, 0.5);
            ScaleTransform scale = new ScaleTransform(1.0, 1.0);
            btn.RenderTransform = scale;

            Path path = new Path();
            path.Data = iconGeo;
            path.Width = iconSize;
            path.Height = iconSize;
            path.Stretch = Stretch.Uniform;
            path.Fill = iconBrush;
            path.HorizontalAlignment = HorizontalAlignment.Center;
            path.VerticalAlignment = VerticalAlignment.Center;
            path.SnapsToDevicePixels = false;
            btn.Child = path;

            btn.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                if (!isFilledCircle)
                    btn.Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
                else
                    btn.Opacity = 0.90;
                scale.ScaleX = 1.06;
                scale.ScaleY = 1.06;
            };

            btn.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                if (!isFilledCircle)
                    btn.Background = Brushes.Transparent;
                else
                    btn.Opacity = 1.0;
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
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

            return btn;
        }
    }

    // Animated equalizer bars inside the album art corner badge
    internal sealed class EqualizerBarsControl : FrameworkElement
    {
        private bool _isPlaying;
        private double _phase;
        private Brush _barBrush = new SolidColorBrush(Color.FromRgb(0x14, 0x12, 0x16));

        public bool IsPlaying
        {
            get { return _isPlaying; }
            set { _isPlaying = value; InvalidateVisual(); }
        }

        public Brush BarBrush
        {
            get { return _barBrush; }
            set { _barBrush = value; InvalidateVisual(); }
        }

        public void Step(double dt)
        {
            if (_isPlaying)
            {
                _phase += dt * 7.2;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            double barW = Math.Max(2.2, w * 0.19);
            double gap = (w - barW * 3.0) / 4.0;
            double maxH = h * 0.85;
            double minH = h * 0.25;
            double baseline = h - (h - maxH) / 2.0;

            double[] hFactors = new double[3];
            if (_isPlaying)
            {
                hFactors[0] = 0.38 + 0.56 * (0.5 + 0.5 * Math.Sin(_phase));
                hFactors[1] = 0.48 + 0.52 * (0.5 + 0.5 * Math.Sin(_phase * 1.15 + 1.9));
                hFactors[2] = 0.32 + 0.58 * (0.5 + 0.5 * Math.Sin(_phase * 0.92 + 3.7));
            }
            else
            {
                hFactors[0] = 0.38;
                hFactors[1] = 0.62;
                hFactors[2] = 0.46;
            }

            for (int i = 0; i < 3; i++)
            {
                double bh = minH + (maxH - minH) * hFactors[i];
                double x = gap + i * (barW + gap);
                double y = baseline - bh;
                dc.DrawRoundedRectangle(_barBrush, null, new Rect(x, y, barW, bh), barW / 2.0, barW / 2.0);
            }
        }
    }

    // Material You wavy progress bar with smooth play/pause flattening and interactive seeking
    internal sealed class WavyProgressControl : FrameworkElement
    {
        private double _progress; // 0..1
        private bool _isPlaying;
        private bool _isDragging;
        private bool _isHovering;
        private Color _accent = ColorExtractor.DefaultPink;
        private Brush _accentBrush;
        private Pen _wavePen;
        private Pen _trackPen;

        public event Action<double> SeekPreview;
        public event Action<double> SeekCommitted;

        public WavyProgressControl()
        {
            Cursor = Cursors.Hand;
            Height = 26;
            UpdateBrushes();

            MouseEnter += delegate(object s, MouseEventArgs e) { _isHovering = true; InvalidateVisual(); };
            MouseLeave += delegate(object s, MouseEventArgs e) { _isHovering = false; InvalidateVisual(); };
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
        }

        public bool IsDragging { get { return _isDragging; } }

        public bool IsPlaying
        {
            get { return _isPlaying; }
            set { _isPlaying = value; }
        }

        public double Progress
        {
            get { return _progress; }
            set
            {
                if (_isDragging) return;
                _progress = Math.Max(0.0, Math.Min(1.0, value));
                InvalidateVisual();
            }
        }

        public Color AccentColor
        {
            get { return _accent; }
            set
            {
                if (_accent != value)
                {
                    _accent = value;
                    UpdateBrushes();
                    InvalidateVisual();
                }
            }
        }

        private void UpdateBrushes()
        {
            _accentBrush = new SolidColorBrush(_accent);
            _accentBrush.Freeze();

            _wavePen = new Pen(_accentBrush, 3.0);
            _wavePen.StartLineCap = PenLineCap.Round;
            _wavePen.EndLineCap = PenLineCap.Round;
            _wavePen.LineJoin = PenLineJoin.Round;
            _wavePen.Freeze();

            SolidColorBrush trackBrush = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
            trackBrush.Freeze();
            _trackPen = new Pen(trackBrush, 2.6);
            _trackPen.StartLineCap = PenLineCap.Round;
            _trackPen.EndLineCap = PenLineCap.Round;
            _trackPen.Freeze();
        }

        public void Step(double dt)
        {
            // Straight bar mode: no wave animation needed
        }

        private double RatioFromPoint(Point pt)
        {
            double pad = 5.0;
            double usable = Math.Max(1.0, ActualWidth - pad * 2.0);
            return Math.Max(0.0, Math.Min(1.0, (pt.X - pad) / usable));
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            _isDragging = true;
            CaptureMouse();
            _progress = RatioFromPoint(e.GetPosition(this));
            InvalidateVisual();
            if (SeekPreview != null) SeekPreview(_progress);
            e.Handled = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;
            _progress = RatioFromPoint(e.GetPosition(this));
            InvalidateVisual();
            if (SeekPreview != null) SeekPreview(_progress);
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            ReleaseMouseCapture();
            _progress = RatioFromPoint(e.GetPosition(this));
            InvalidateVisual();
            if (SeekCommitted != null) SeekCommitted(_progress);
            e.Handled = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 12 || h <= 0) return;

            double pad = 5.0;
            double midY = h / 2.0;
            double trackStart = pad;
            double trackEnd = w - pad;
            double thumbX = trackStart + (trackEnd - trackStart) * _progress;

            // Unplayed straight track (leaves tiny gap around white pill thumb)
            double gap = 6.0;
            if (thumbX + gap < trackEnd)
            {
                dc.DrawLine(_trackPen, new Point(thumbX + gap, midY), new Point(trackEnd, midY));
            }

            // Played straight portion (sleek accent bar)
            double barEnd = thumbX - gap;
            if (barEnd > trackStart + 1.0)
            {
                dc.DrawLine(_wavePen, new Point(trackStart, midY), new Point(barEnd, midY));
            }

            // Signature white vertical pill thumb
            double thumbW = (_isHovering || _isDragging) ? 5.0 : 4.0;
            double thumbH = (_isHovering || _isDragging) ? 19.0 : 16.0;
            dc.DrawRoundedRectangle(
                Brushes.White,
                null,
                new Rect(thumbX - thumbW / 2.0, midY - thumbH / 2.0, thumbW, thumbH),
                thumbW / 2.0,
                thumbW / 2.0);
        }
    }

    // Sleek volume slider matching the reference card
    internal sealed class SleekSliderControl : FrameworkElement
    {
        private double _value = 1.0;
        private bool _isMuted;
        private bool _isDragging;
        private bool _isHovering;
        private Color _accent = ColorExtractor.DefaultPink;
        private Pen _activePen;
        private Pen _inactivePen;

        public event Action<double> ValueChanged;

        public SleekSliderControl()
        {
            Cursor = Cursors.Hand;
            Height = 18;
            UpdatePens();

            MouseEnter += delegate(object s, MouseEventArgs e) { _isHovering = true; InvalidateVisual(); };
            MouseLeave += delegate(object s, MouseEventArgs e) { _isHovering = false; InvalidateVisual(); };
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
        }

        public bool IsDragging { get { return _isDragging; } }

        public double Value
        {
            get { return _value; }
            set
            {
                if (_isDragging) return;
                _value = Math.Max(0.0, Math.Min(1.0, value));
                InvalidateVisual();
            }
        }

        public bool IsMuted
        {
            get { return _isMuted; }
            set { _isMuted = value; InvalidateVisual(); }
        }

        public Color AccentColor
        {
            get { return _accent; }
            set
            {
                if (_accent != value)
                {
                    _accent = value;
                    UpdatePens();
                    InvalidateVisual();
                }
            }
        }

        private void UpdatePens()
        {
            SolidColorBrush active = new SolidColorBrush(_accent);
            active.Freeze();
            _activePen = new Pen(active, 4.0);
            _activePen.StartLineCap = PenLineCap.Round;
            _activePen.EndLineCap = PenLineCap.Round;
            _activePen.Freeze();

            Color dimTrack = Color.FromArgb(0x45, _accent.R, _accent.G, _accent.B);
            SolidColorBrush inactive = new SolidColorBrush(dimTrack);
            inactive.Freeze();
            _inactivePen = new Pen(inactive, 4.0);
            _inactivePen.StartLineCap = PenLineCap.Round;
            _inactivePen.EndLineCap = PenLineCap.Round;
            _inactivePen.Freeze();
        }

        private double ValueFromPoint(Point pt)
        {
            double pad = 6.0;
            double usable = Math.Max(1.0, ActualWidth - pad * 2.0);
            return Math.Max(0.0, Math.Min(1.0, (pt.X - pad) / usable));
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            _isDragging = true;
            CaptureMouse();
            _value = ValueFromPoint(e.GetPosition(this));
            _isMuted = false;
            InvalidateVisual();
            if (ValueChanged != null) ValueChanged(_value);
            e.Handled = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;
            _value = ValueFromPoint(e.GetPosition(this));
            _isMuted = false;
            InvalidateVisual();
            if (ValueChanged != null) ValueChanged(_value);
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            ReleaseMouseCapture();
            _value = ValueFromPoint(e.GetPosition(this));
            InvalidateVisual();
            if (ValueChanged != null) ValueChanged(_value);
            e.Handled = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 12 || h <= 0) return;

            double pad = 6.0;
            double midY = h / 2.0;
            double shown = _isMuted ? 0.0 : _value;
            double thumbX = pad + (w - pad * 2.0) * shown;

            dc.DrawLine(_inactivePen, new Point(pad, midY), new Point(w - pad, midY));
            if (thumbX > pad + 1.0)
                dc.DrawLine(_activePen, new Point(pad, midY), new Point(thumbX, midY));

            double radius = (_isHovering || _isDragging) ? 6.5 : 5.5;
            dc.DrawEllipse(Brushes.White, null, new Point(thumbX, midY), radius, radius);
        }
    }
}
