using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TaskbarMedia
{
    internal sealed class MediaSessionItem
    {
        public string AppId;
        public string DisplayName;
        public string[] ProcessNames;
        public bool IsPlaying;
        public string Title;
        public string Artist;
    }

    internal sealed class MediaSnapshot
    {
        public bool HasMedia;
        public string AppId;
        public string SourceName;
        public string[] ProcessNames;
        public string Title;
        public string Artist;
        public string Album;
        public bool IsPlaying;
        public bool CanPlayPause;
        public bool CanPrevious;
        public bool CanNext;
        public bool CanSeek;
        public bool CanShuffle;
        public bool IsShuffleActive;
        public TimeSpan StartTime;
        public TimeSpan EndTime;
        public TimeSpan Position;
        public DateTime PositionTimestampUtc;
        public BitmapImage AlbumArt;
        public Color ExtractedAccent;
        public int SessionCount;
        public int ActiveSessionIndex;
        public List<MediaSessionItem> Sessions;

        public static MediaSnapshot Empty()
        {
            MediaSnapshot s = new MediaSnapshot();
            s.HasMedia = false;
            s.Title = "";
            s.Artist = "";
            s.Album = "";
            s.SourceName = "";
            s.AppId = "";
            s.ProcessNames = new string[0];
            s.ExtractedAccent = ColorExtractor.DefaultPink;
            s.Sessions = new List<MediaSessionItem>();
            return s;
        }

        public TimeSpan GetDuration()
        {
            TimeSpan d = EndTime - StartTime;
            return d > TimeSpan.Zero ? d : TimeSpan.Zero;
        }

        public TimeSpan GetInterpolatedPosition()
        {
            TimeSpan duration = GetDuration();
            TimeSpan pos = Position;
            if (IsPlaying && PositionTimestampUtc != DateTime.MinValue)
            {
                TimeSpan elapsed = DateTime.UtcNow - PositionTimestampUtc;
                if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromMinutes(30))
                    pos = pos + elapsed;
            }
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
            if (duration > TimeSpan.Zero && pos > duration) pos = duration;
            return pos;
        }
    }

    internal static class WinRtAsync
    {
        public static Task<T> Await<T>(IAsyncOperation<T> op)
        {
            TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
            if (op == null)
            {
                tcs.SetResult(default(T));
                return tcs.Task;
            }
            op.Completed = delegate(IAsyncOperation<T> info, AsyncStatus status)
            {
                if (status == AsyncStatus.Completed)
                {
                    try { tcs.SetResult(info.GetResults()); }
                    catch (Exception ex) { tcs.SetException(ex); }
                }
                else if (status == AsyncStatus.Canceled)
                {
                    tcs.TrySetCanceled();
                }
                else
                {
                    Exception err = info.ErrorCode;
                    tcs.TrySetException(err != null ? err : new Exception("WinRT operation failed: " + status));
                }
            };
            return tcs.Task;
        }

        public static byte[] ReadStreamBytes(IRandomAccessStreamWithContentType stream)
        {
            if (stream == null) return null;
            ulong size = stream.Size;
            if (size == 0 || size > 15UL * 1024UL * 1024UL) return null;

            DataReader reader = new DataReader(stream.GetInputStreamAt(0));
            try
            {
                uint loaded = Await<uint>(reader.LoadAsync((uint)size)).GetAwaiter().GetResult();
                byte[] buffer = new byte[loaded];
                reader.ReadBytes(buffer);
                return buffer;
            }
            finally
            {
                try { reader.DetachStream(); } catch { }
                reader.Dispose();
            }
        }
    }

    internal sealed class MediaController : IDisposable
    {
        private GlobalSystemMediaTransportControlsSessionManager _manager;
        private GlobalSystemMediaTransportControlsSession _hookedSession;
        private readonly object _sync = new object();
        private Timer _pollTimer;
        private bool _disposed;
        private bool _refreshRunning;
        private bool _refreshPending;

        private string _preferredAppId; // User-locked session AppId (null = auto)
        private string _lastArtKey = "";
        private string _lastPublishedKey = "";
        private BitmapImage _cachedArt;
        private Color _cachedAccent = ColorExtractor.DefaultPink;
        private MediaSnapshot _currentSnapshot = MediaSnapshot.Empty();
        private bool _forceMediaPropsRefresh = true;
        private Dictionary<string, GlobalSystemMediaTransportControlsSessionMediaProperties> _cachedPropsByApp =
            new Dictionary<string, GlobalSystemMediaTransportControlsSessionMediaProperties>(StringComparer.OrdinalIgnoreCase);

        private string _lastPlayingAppId = "";
        private Dictionary<string, DateTime> _lastPlaySeenUtc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public event Action<MediaSnapshot> SnapshotChanged;

        public MediaSnapshot CurrentSnapshot
        {
            get
            {
                lock (_sync)
                {
                    return _currentSnapshot;
                }
            }
        }

        public void Start()
        {
            Task.Run(new Action(InitializeAsync));
            _pollTimer = new Timer(OnPollTick, null, 5000, 5000);
        }

        private void InitializeAsync()
        {
            try
            {
                GlobalSystemMediaTransportControlsSessionManager mgr =
                    WinRtAsync.Await<GlobalSystemMediaTransportControlsSessionManager>(
                        GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).GetAwaiter().GetResult();

                if (_disposed) return;

                _manager = mgr;
                _manager.SessionsChanged += OnSessionsChanged;
                _manager.CurrentSessionChanged += OnCurrentSessionChanged;
                ScheduleRefresh();
            }
            catch (Exception ex)
            {
                AppSettings.LogError("MediaController.InitializeAsync", ex);
            }
        }

        private void OnPollTick(object state)
        {
            if (_disposed) return;
            if (_manager == null)
            {
                InitializeAsync();
                return;
            }
            ScheduleRefresh();
        }

        private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
        {
            ScheduleRefresh();
        }

        private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
        {
            ScheduleRefresh();
        }

        private void OnSessionMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
        {
            _forceMediaPropsRefresh = true;
            ScheduleRefresh();
        }

        private void OnSessionPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
        {
            ScheduleRefresh();
        }

        private void OnSessionTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
        {
            ScheduleRefresh();
        }

        public void ScheduleRefresh()
        {
            if (_disposed) return;
            lock (_sync)
            {
                if (_refreshRunning)
                {
                    _refreshPending = true;
                    return;
                }
                _refreshRunning = true;
            }
            Task.Run(new Action(RefreshLoop));
        }

        private void RefreshLoop()
        {
            while (!_disposed)
            {
                try
                {
                    DoRefresh();
                }
                catch (Exception ex)
                {
                    AppSettings.LogError("MediaController.DoRefresh", ex);
                }

                lock (_sync)
                {
                    if (!_refreshPending || _disposed)
                    {
                        _refreshRunning = false;
                        break;
                    }
                    _refreshPending = false;
                }
            }
        }

        private sealed class CandidateSession
        {
            public GlobalSystemMediaTransportControlsSession Session;
            public string AppId;
            public string DisplayName;
            public string[] ProcessNames;
            public GlobalSystemMediaTransportControlsSessionMediaProperties MediaProps;
            public GlobalSystemMediaTransportControlsSessionPlaybackInfo PlaybackInfo;
            public GlobalSystemMediaTransportControlsSessionTimelineProperties Timeline;
            public bool IsPlaying;
            public bool IsCurrentSystem;
        }

        private void DoRefresh()
        {
            GlobalSystemMediaTransportControlsSessionManager mgr = _manager;
            if (mgr == null) return;

            IReadOnlyList<GlobalSystemMediaTransportControlsSession> rawSessions;
            try
            {
                rawSessions = mgr.GetSessions();
            }
            catch
            {
                return;
            }

            GlobalSystemMediaTransportControlsSession sysCurrent = null;
            try { sysCurrent = mgr.GetCurrentSession(); } catch { }
            string sysCurrentAppId = sysCurrent != null ? (sysCurrent.SourceAppUserModelId ?? "") : "";

            List<CandidateSession> valid = new List<CandidateSession>();
            for (int i = 0; i < rawSessions.Count; i++)
            {
                GlobalSystemMediaTransportControlsSession s = rawSessions[i];
                if (s == null) continue;

                try
                {
                    string appId = s.SourceAppUserModelId ?? "";
                    if (string.IsNullOrEmpty(appId)) continue;

                    GlobalSystemMediaTransportControlsSessionPlaybackInfo pb = s.GetPlaybackInfo();
                    if (pb == null) continue;

                    if (pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed)
                        continue;

                    string displayName;
                    string[] procNames;
                    bool checkProcessAlive;
                    ResolveAppInfo(appId, out displayName, out procNames, out checkProcessAlive);

                    // Ensure Spotify / browser is actually running (no lingering ghost sessions after app closes)
                    if (checkProcessAlive && !IsAnyProcessRunning(procNames))
                        continue;

                    GlobalSystemMediaTransportControlsSessionMediaProperties props = null;
                    bool needProps = _forceMediaPropsRefresh || !_cachedPropsByApp.TryGetValue(appId, out props) || props == null;
                    if (needProps)
                    {
                        try
                        {
                            props = WinRtAsync.Await<GlobalSystemMediaTransportControlsSessionMediaProperties>(
                                s.TryGetMediaPropertiesAsync()).GetAwaiter().GetResult();
                            if (props != null)
                                _cachedPropsByApp[appId] = props;
                        }
                        catch { }
                    }

                    string title = props != null ? (props.Title ?? "").Trim() : "";
                    bool isPlaying = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

                    // Ignore empty/stopped sessions with no track title
                    if (string.IsNullOrEmpty(title) && !isPlaying)
                        continue;

                    if (isPlaying)
                    {
                        _lastPlaySeenUtc[appId] = DateTime.UtcNow;
                    }

                    GlobalSystemMediaTransportControlsSessionTimelineProperties tl = null;
                    try { tl = s.GetTimelineProperties(); } catch { }

                    CandidateSession c = new CandidateSession();
                    c.Session = s;
                    c.AppId = appId;
                    c.DisplayName = displayName;
                    c.ProcessNames = procNames;
                    c.MediaProps = props;
                    c.PlaybackInfo = pb;
                    c.Timeline = tl;
                    c.IsPlaying = isPlaying;
                    c.IsCurrentSystem = !string.IsNullOrEmpty(sysCurrentAppId) &&
                        string.Equals(appId, sysCurrentAppId, StringComparison.OrdinalIgnoreCase);
                    valid.Add(c);
                }
                catch { }
            }

            _forceMediaPropsRefresh = false;

            // Prune cached WinRT properties for apps that are no longer open
            if (_cachedPropsByApp.Count > 0)
            {
                List<string> staleKeys = null;
                foreach (string key in _cachedPropsByApp.Keys)
                {
                    bool alive = false;
                    for (int i = 0; i < valid.Count; i++)
                    {
                        if (string.Equals(valid[i].AppId, key, StringComparison.OrdinalIgnoreCase))
                        {
                            alive = true;
                            break;
                        }
                    }
                    if (!alive)
                    {
                        if (staleKeys == null) staleKeys = new List<string>();
                        staleKeys.Add(key);
                    }
                }
                if (staleKeys != null)
                {
                    for (int i = 0; i < staleKeys.Count; i++)
                    {
                        _cachedPropsByApp.Remove(staleKeys[i]);
                        _lastPlaySeenUtc.Remove(staleKeys[i]);
                    }
                }
            }

            if (valid.Count == 0)
            {
                HookSession(null);
                _preferredAppId = null;
                _lastArtKey = "";
                _cachedArt = null;
                _cachedPropsByApp.Clear();
                if (_lastPublishedKey != "EMPTY")
                {
                    _lastPublishedKey = "EMPTY";
                    PublishSnapshot(MediaSnapshot.Empty());
                }
                return;
            }

            // Pick active session:
            // 1. Respect manual selection if still open (unless another session actively started playing? keep manual choice!)
            // 2. Otherwise prefer Playing sessions (most recently playing first, then system current)
            // 3. Otherwise prefer most recently played paused session (or system current)
            CandidateSession chosen = null;

            if (!string.IsNullOrEmpty(_preferredAppId))
            {
                for (int i = 0; i < valid.Count; i++)
                {
                    if (string.Equals(valid[i].AppId, _preferredAppId, StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = valid[i];
                        break;
                    }
                }
                if (chosen == null)
                    _preferredAppId = null; // preferred app was closed
            }

            if (chosen == null)
            {
                // Auto-select best candidate
                int bestScore = int.MinValue;
                DateTime bestTime = DateTime.MinValue;

                for (int i = 0; i < valid.Count; i++)
                {
                    CandidateSession c = valid[i];
                    int score = 0;
                    if (c.IsPlaying) score += 1000;
                    if (c.IsCurrentSystem) score += 200;
                    if (!string.IsNullOrEmpty(_lastPlayingAppId) &&
                        string.Equals(c.AppId, _lastPlayingAppId, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 50;
                    }
                    if (c.DisplayName == "Spotify") score += 20;

                    DateTime seen;
                    if (!_lastPlaySeenUtc.TryGetValue(c.AppId, out seen))
                        seen = DateTime.MinValue;

                    if (score > bestScore || (score == bestScore && seen > bestTime))
                    {
                        bestScore = score;
                        bestTime = seen;
                        chosen = c;
                    }
                }
            }

            if (chosen == null) chosen = valid[0];
            // Stay locked on the chosen app (even when paused while a browser reel plays)
            // until the user switches manually or closes the app.
            _preferredAppId = chosen.AppId;
            if (chosen.IsPlaying) _lastPlayingAppId = chosen.AppId;

            HookSession(chosen.Session);

            string cTitle = chosen.MediaProps != null ? (chosen.MediaProps.Title ?? "").Trim() : "";
            string cArtist = chosen.MediaProps != null ? (chosen.MediaProps.Artist ?? "").Trim() : "";
            string cAlbum = chosen.MediaProps != null ? (chosen.MediaProps.AlbumTitle ?? "").Trim() : "";
            if (string.IsNullOrEmpty(cTitle)) cTitle = chosen.DisplayName;
            if (string.IsNullOrEmpty(cArtist)) cArtist = !string.IsNullOrEmpty(cAlbum) ? cAlbum : chosen.DisplayName;

            // Load album art only when track changes
            string artKey = chosen.AppId + "|" + cTitle + "|" + cArtist + "|" + cAlbum;
            BitmapImage art = _cachedArt;
            Color accent = _cachedAccent;

            bool needArtLoad = !string.Equals(artKey, _lastArtKey, StringComparison.Ordinal) ||
                               (_cachedArt == null && chosen.MediaProps != null && chosen.MediaProps.Thumbnail != null);

            if (needArtLoad)
            {
                BitmapImage loaded = LoadThumbnail(chosen.MediaProps != null ? chosen.MediaProps.Thumbnail : null);
                // If thumbnail wasn't ready yet during a quick track switch, keep old only if same track
                if (loaded != null)
                {
                    art = loaded;
                    accent = ColorExtractor.ExtractDominantVibrant(loaded);
                }
                else if (!string.Equals(artKey, _lastArtKey, StringComparison.Ordinal))
                {
                    art = null;
                    accent = ColorExtractor.DefaultPink;
                }
                _lastArtKey = artKey;
                _cachedArt = art;
                _cachedAccent = accent;
            }

            MediaSnapshot snap = new MediaSnapshot();
            snap.HasMedia = true;
            snap.AppId = chosen.AppId;
            snap.SourceName = chosen.DisplayName;
            snap.ProcessNames = chosen.ProcessNames;
            snap.Title = cTitle;
            snap.Artist = cArtist;
            snap.Album = cAlbum;
            snap.IsPlaying = chosen.IsPlaying;
            snap.IsShuffleActive = chosen.PlaybackInfo.IsShuffleActive.HasValue && chosen.PlaybackInfo.IsShuffleActive.Value;
            snap.AlbumArt = art;
            snap.ExtractedAccent = accent;
            snap.SessionCount = valid.Count;
            snap.ActiveSessionIndex = valid.IndexOf(chosen);

            GlobalSystemMediaTransportControlsSessionPlaybackControls controls = chosen.PlaybackInfo.Controls;
            if (controls != null)
            {
                snap.CanPlayPause = controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled;
                snap.CanPrevious = controls.IsPreviousEnabled;
                snap.CanNext = controls.IsNextEnabled;
                snap.CanSeek = controls.IsPlaybackPositionEnabled;
                snap.CanShuffle = controls.IsShuffleEnabled;
            }
            else
            {
                snap.CanPlayPause = true;
                snap.CanPrevious = true;
                snap.CanNext = true;
                snap.CanSeek = false;
                snap.CanShuffle = false;
            }

            if (chosen.Timeline != null)
            {
                snap.StartTime = chosen.Timeline.StartTime;
                snap.EndTime = chosen.Timeline.EndTime;
                snap.Position = chosen.Timeline.Position;
                snap.PositionTimestampUtc = chosen.Timeline.LastUpdatedTime.UtcDateTime;
                // Sanity check: some browsers report DateTime.MinValue or stale timestamp
                DateTime now = DateTime.UtcNow;
                if (snap.PositionTimestampUtc < now.AddMinutes(-60) || snap.PositionTimestampUtc > now.AddMinutes(5))
                    snap.PositionTimestampUtc = now;
            }
            else
            {
                snap.PositionTimestampUtc = DateTime.UtcNow;
            }

            List<MediaSessionItem> items = new List<MediaSessionItem>();
            for (int i = 0; i < valid.Count; i++)
            {
                CandidateSession c = valid[i];
                MediaSessionItem item = new MediaSessionItem();
                item.AppId = c.AppId;
                item.DisplayName = c.DisplayName;
                item.ProcessNames = c.ProcessNames;
                item.IsPlaying = c.IsPlaying;
                item.Title = c.MediaProps != null ? (c.MediaProps.Title ?? "").Trim() : "";
                item.Artist = c.MediaProps != null ? (c.MediaProps.Artist ?? "").Trim() : "";
                items.Add(item);
            }
            snap.Sessions = items;

            // Avoid pushing duplicate snapshots when nothing changed
            string publishKey = string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}",
                chosen.AppId, cTitle, cArtist, cAlbum, snap.IsPlaying ? 1 : 0,
                snap.IsShuffleActive ? 1 : 0,
                snap.CanShuffle ? 1 : 0,
                snap.SessionCount, snap.ActiveSessionIndex,
                (int)snap.GetDuration().TotalSeconds,
                (int)snap.Position.TotalSeconds,
                art != null ? 1 : 0);

            if (string.Equals(publishKey, _lastPublishedKey, StringComparison.Ordinal))
                return;
            _lastPublishedKey = publishKey;

            PublishSnapshot(snap);
        }

        private void HookSession(GlobalSystemMediaTransportControlsSession session)
        {
            if (object.ReferenceEquals(_hookedSession, session))
                return;

            if (_hookedSession != null)
            {
                try
                {
                    _hookedSession.MediaPropertiesChanged -= OnSessionMediaPropertiesChanged;
                    _hookedSession.PlaybackInfoChanged -= OnSessionPlaybackInfoChanged;
                    _hookedSession.TimelinePropertiesChanged -= OnSessionTimelinePropertiesChanged;
                }
                catch { }
            }

            _hookedSession = session;
            _forceMediaPropsRefresh = true;

            if (_hookedSession != null)
            {
                try
                {
                    _hookedSession.MediaPropertiesChanged += OnSessionMediaPropertiesChanged;
                    _hookedSession.PlaybackInfoChanged += OnSessionPlaybackInfoChanged;
                    _hookedSession.TimelinePropertiesChanged += OnSessionTimelinePropertiesChanged;
                }
                catch { }
            }
        }

        private void PublishSnapshot(MediaSnapshot snap)
        {
            lock (_sync)
            {
                _currentSnapshot = snap;
            }
            Action<MediaSnapshot> handler = SnapshotChanged;
            if (handler != null)
                handler(snap);
        }

        private static BitmapImage LoadThumbnail(IRandomAccessStreamReference thumbRef)
        {
            if (thumbRef == null) return null;
            try
            {
                IRandomAccessStreamWithContentType stream =
                    WinRtAsync.Await<IRandomAccessStreamWithContentType>(thumbRef.OpenReadAsync()).GetAwaiter().GetResult();
                if (stream == null) return null;

                byte[] bytes;
                using (stream)
                {
                    bytes = WinRtAsync.ReadStreamBytes(stream);
                }
                if (bytes == null || bytes.Length < 16) return null;

                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 300;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        private sealed class AppMatchRule
        {
            public readonly string[] Tokens;
            public readonly string DisplayName;
            public readonly string[] ProcessNames;
            public readonly bool CheckAlive;

            public AppMatchRule(string[] tokens, string displayName, string[] processNames, bool checkAlive)
            {
                Tokens = tokens;
                DisplayName = displayName;
                ProcessNames = processNames;
                CheckAlive = checkAlive;
            }
        }

        private static readonly AppMatchRule[] AppRules = new AppMatchRule[]
        {
            // Music & streaming desktop apps (checked before browsers so PWAs match by service name)
            new AppMatchRule(new[] { "spotify" }, "Spotify", new[] { "Spotify" }, true),
            new AppMatchRule(new[] { "applemusic", "appleinc.applemusic" }, "Apple Music", new[] { "AppleMusic" }, false),
            new AppMatchRule(new[] { "itunes" }, "iTunes", new[] { "iTunes" }, true),
            new AppMatchRule(new[] { "cider" }, "Cider", new[] { "Cider" }, true),
            new AppMatchRule(new[] { "youtubemusic", "youtube music", "music.youtube" }, "YouTube Music", new[] { "YouTube Music", "chrome", "msedge", "brave" }, false),
            new AppMatchRule(new[] { "tidal" }, "TIDAL", new[] { "TIDAL" }, false),
            new AppMatchRule(new[] { "deezer" }, "Deezer", new[] { "Deezer" }, false),
            new AppMatchRule(new[] { "amazonmusic", "amazon.music" }, "Amazon Music", new[] { "Amazon Music" }, false),
            new AppMatchRule(new[] { "soundcloud" }, "SoundCloud", new[] { "SoundCloud" }, false),
            new AppMatchRule(new[] { "qobuz" }, "Qobuz", new[] { "Qobuz" }, false),
            new AppMatchRule(new[] { "microsoft.zunemusic", "microsoft.media.player" }, "Media Player", new[] { "Microsoft.Media.Player", "Music.UI" }, false),
            new AppMatchRule(new[] { "vlc" }, "VLC", new[] { "vlc" }, true),
            new AppMatchRule(new[] { "foobar2000", "foobar" }, "foobar2000", new[] { "foobar2000" }, true),
            new AppMatchRule(new[] { "musicbee" }, "MusicBee", new[] { "MusicBee" }, true),
            new AppMatchRule(new[] { "aimp" }, "AIMP", new[] { "AIMP" }, true),
            new AppMatchRule(new[] { "winamp" }, "Winamp", new[] { "winamp" }, true),

            // Web browsers (Chromium, Gecko, and derivatives)
            new AppMatchRule(new[] { "brave" }, "Brave", new[] { "brave" }, true),
            new AppMatchRule(new[] { "opera_gx", "operagx" }, "Opera GX", new[] { "opera", "opera_gx" }, true),
            new AppMatchRule(new[] { "opera" }, "Opera", new[] { "opera", "opera_gx" }, true),
            new AppMatchRule(new[] { "vivaldi" }, "Vivaldi", new[] { "vivaldi" }, true),
            new AppMatchRule(new[] { "msedge", "microsoft.microsoftedge", "edge.exe" }, "Edge", new[] { "msedge" }, true),
            new AppMatchRule(new[] { "chrome" }, "Chrome", new[] { "chrome" }, true),
            new AppMatchRule(new[] { "chromium" }, "Chromium", new[] { "chrome", "chromium" }, true),
            new AppMatchRule(new[] { "thorium" }, "Thorium", new[] { "thorium" }, true),
            new AppMatchRule(new[] { "thebrowser.arc", "arc.exe", "\\arc" }, "Arc", new[] { "Arc" }, true),
            new AppMatchRule(new[] { "librewolf" }, "LibreWolf", new[] { "librewolf" }, true),
            new AppMatchRule(new[] { "waterfox" }, "Waterfox", new[] { "waterfox" }, true),
            new AppMatchRule(new[] { "floorp" }, "Floorp", new[] { "floorp" }, true),
            new AppMatchRule(new[] { "zen.exe", "zenbrowser", "zen-browser" }, "Zen", new[] { "zen" }, true),
            new AppMatchRule(new[] { "firefox" }, "Firefox", new[] { "firefox" }, true),
            new AppMatchRule(new[] { "yandex" }, "Yandex", new[] { "browser" }, true),
            new AppMatchRule(new[] { "duckduckgo" }, "DuckDuckGo", new[] { "DuckDuckGo" }, false),
            new AppMatchRule(new[] { "helium" }, "Helium", new[] { "helium" }, false),
            new AppMatchRule(new[] { "comet" }, "Comet", new[] { "comet" }, false)
        };

        private static void ResolveAppInfo(string appId, out string displayName, out string[] processNames, out bool checkProcessAlive)
        {
            string lower = (appId ?? "").ToLowerInvariant();
            for (int i = 0; i < AppRules.Length; i++)
            {
                AppMatchRule rule = AppRules[i];
                for (int j = 0; j < rule.Tokens.Length; j++)
                {
                    if (lower.Contains(rule.Tokens[j]))
                    {
                        displayName = rule.DisplayName;
                        processNames = rule.ProcessNames;
                        checkProcessAlive = rule.CheckAlive;
                        return;
                    }
                }
            }

            // Clean fallback for any other GSMTC media app
            checkProcessAlive = false;
            string clean = appId ?? "";
            int exIdx = clean.IndexOf('!');
            if (exIdx > 0) clean = clean.Substring(0, exIdx);
            int dotIdx = clean.LastIndexOf('.');
            if (dotIdx >= 0 && dotIdx < clean.Length - 1) clean = clean.Substring(dotIdx + 1);
            if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                clean = clean.Substring(0, clean.Length - 4);
            if (clean.Length > 18) clean = clean.Substring(0, 18);
            displayName = clean.Length > 0 ? char.ToUpper(clean[0]) + clean.Substring(1) : "Media";
            processNames = new string[] { clean };
        }

        private static bool IsAnyProcessRunning(string[] processNames)
        {
            if (processNames == null || processNames.Length == 0) return true;
            for (int i = 0; i < processNames.Length; i++)
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(processNames[i]);
                    bool any = procs != null && procs.Length > 0;
                    if (procs != null)
                    {
                        for (int j = 0; j < procs.Length; j++)
                        {
                            try { procs[j].Dispose(); } catch { }
                        }
                    }
                    if (any)
                        return true;
                }
                catch { }
            }
            return false;
        }

        public void SelectSession(string appId)
        {
            _preferredAppId = appId;
            ScheduleRefresh();
        }

        public void CycleSession()
        {
            MediaSnapshot snap = CurrentSnapshot;
            if (snap.Sessions == null || snap.Sessions.Count < 2) return;
            int nextIdx = (snap.ActiveSessionIndex + 1) % snap.Sessions.Count;
            _preferredAppId = snap.Sessions[nextIdx].AppId;
            ScheduleRefresh();
        }

        public void TogglePlayPause()
        {
            GlobalSystemMediaTransportControlsSession session = _hookedSession;
            if (session == null) return;
            Task.Run(delegate()
            {
                try
                {
                    WinRtAsync.Await<bool>(session.TryTogglePlayPauseAsync()).GetAwaiter().GetResult();
                    Thread.Sleep(120);
                    ScheduleRefresh();
                }
                catch (Exception ex) { AppSettings.LogError("TogglePlayPause", ex); }
            });
        }

        public void SkipPrevious()
        {
            GlobalSystemMediaTransportControlsSession session = _hookedSession;
            if (session == null) return;
            Task.Run(delegate()
            {
                try
                {
                    WinRtAsync.Await<bool>(session.TrySkipPreviousAsync()).GetAwaiter().GetResult();
                    Thread.Sleep(220);
                    ScheduleRefresh();
                }
                catch (Exception ex) { AppSettings.LogError("SkipPrevious", ex); }
            });
        }

        public void SkipNext()
        {
            GlobalSystemMediaTransportControlsSession session = _hookedSession;
            if (session == null) return;
            Task.Run(delegate()
            {
                try
                {
                    WinRtAsync.Await<bool>(session.TrySkipNextAsync()).GetAwaiter().GetResult();
                    Thread.Sleep(220);
                    ScheduleRefresh();
                }
                catch (Exception ex) { AppSettings.LogError("SkipNext", ex); }
            });
        }

        public void SeekTo(TimeSpan position)
        {
            GlobalSystemMediaTransportControlsSession session = _hookedSession;
            if (session == null) return;
            long ticks = Math.Max(0, position.Ticks);
            Task.Run(delegate()
            {
                try
                {
                    WinRtAsync.Await<bool>(session.TryChangePlaybackPositionAsync(ticks)).GetAwaiter().GetResult();
                    Thread.Sleep(100);
                    ScheduleRefresh();
                }
                catch (Exception ex) { AppSettings.LogError("SeekTo", ex); }
            });
        }

        public void ToggleShuffle()
        {
            GlobalSystemMediaTransportControlsSession session = _hookedSession;
            if (session == null) return;
            bool target = !CurrentSnapshot.IsShuffleActive;
            Task.Run(delegate()
            {
                try
                {
                    WinRtAsync.Await<bool>(session.TryChangeShuffleActiveAsync(target)).GetAwaiter().GetResult();
                    Thread.Sleep(150);
                    ScheduleRefresh();
                }
                catch (Exception ex) { AppSettings.LogError("ToggleShuffle", ex); }
            });
        }

        public void BringActiveAppToFront()
        {
            MediaSnapshot snap = CurrentSnapshot;
            if (!snap.HasMedia) return;
            NativeMethods.BringProcessWindowToFront(snap.ProcessNames);
        }

        public void Dispose()
        {
            _disposed = true;
            if (_pollTimer != null)
            {
                _pollTimer.Dispose();
                _pollTimer = null;
            }
            HookSession(null);
            if (_manager != null)
            {
                try
                {
                    _manager.SessionsChanged -= OnSessionsChanged;
                    _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
                }
                catch { }
                _manager = null;
            }
        }
    }
}
