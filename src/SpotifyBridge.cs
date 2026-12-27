using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace TaskbarMedia
{
    // Lightweight loopback-only HTTP bridge (127.0.0.1:48621) for 2-way sync
    // with Spotify's internal volume slider via the optional Spicetify extension.
    // Falls back seamlessly to Windows CoreAudio per-app volume when not connected.
    internal sealed class SpotifyBridge : IDisposable
    {
        public const int Port = 48621;

        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;

        private readonly object _lock = new object();
        private readonly ManualResetEvent _cmdSignal = new ManualResetEvent(false);

        private float _volume = 1f;
        private bool _muted;
        private bool _shuffle;
        private DateTime _lastSeenUtc = DateTime.MinValue;

        private bool _hasPendingVolume;
        private float _pendingVolume;
        private bool _hasPendingMute;
        private bool _pendingToggleMute;
        private bool _pendingMuteValue;
        private bool _useExplicitMuteValue;
        private bool _hasPendingShuffle;

        private const double ConnectedTimeoutSec = 8.0;

        public bool IsConnected
        {
            get
            {
                lock (_lock)
                {
                    return _lastSeenUtc != DateTime.MinValue &&
                           (DateTime.UtcNow - _lastSeenUtc).TotalSeconds < ConnectedTimeoutSec;
                }
            }
        }

        public void Start()
        {
            if (_running) return;
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, Port);
                _listener.Start();
                _running = true;
                _acceptThread = new Thread(AcceptLoop);
                _acceptThread.IsBackground = true;
                _acceptThread.Name = "SpotifyBridgeAccept";
                _acceptThread.Start();
            }
            catch (Exception ex)
            {
                _running = false;
                AppSettings.LogError("SpotifyBridge.Start", ex);
            }
        }

        public bool TryGetVolume(out float level, out bool muted)
        {
            lock (_lock)
            {
                if (_lastSeenUtc != DateTime.MinValue &&
                    (DateTime.UtcNow - _lastSeenUtc).TotalSeconds < ConnectedTimeoutSec)
                {
                    level = _volume;
                    muted = _muted;
                    return true;
                }
            }
            level = 1f;
            muted = false;
            return false;
        }

        public void SetVolume(float level)
        {
            level = Math.Max(0f, Math.Min(1f, level));
            lock (_lock)
            {
                _volume = level;
                _pendingVolume = level;
                _hasPendingVolume = true;
                if (level > 0.005f && _muted)
                {
                    _muted = false;
                    _hasPendingMute = true;
                    _pendingToggleMute = false;
                    _useExplicitMuteValue = true;
                    _pendingMuteValue = false;
                }
                _cmdSignal.Set();
            }
        }

        public void ToggleMute()
        {
            lock (_lock)
            {
                _muted = !_muted;
                _hasPendingMute = true;
                _pendingToggleMute = true;
                _useExplicitMuteValue = false;
                _cmdSignal.Set();
            }
        }

        public bool TryGetShuffle(out bool isShuffle)
        {
            lock (_lock)
            {
                if (_lastSeenUtc != DateTime.MinValue &&
                    (DateTime.UtcNow - _lastSeenUtc).TotalSeconds < ConnectedTimeoutSec)
                {
                    isShuffle = _shuffle;
                    return true;
                }
            }
            isShuffle = false;
            return false;
        }

        public void ToggleShuffle()
        {
            lock (_lock)
            {
                _shuffle = !_shuffle;
                _hasPendingShuffle = true;
                _cmdSignal.Set();
            }
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(100);
                }
            }
        }

        private void HandleClient(object state)
        {
            TcpClient client = (TcpClient)state;
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 2000;

                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    byte[] buf = new byte[2048];
                    int read = stream.Read(buf, 0, buf.Length);
                    if (read <= 0) return;

                    string req = Encoding.ASCII.GetString(buf, 0, read);
                    int lineEnd = req.IndexOf("\r\n", StringComparison.Ordinal);
                    if (lineEnd <= 0) lineEnd = req.IndexOf('\n');
                    if (lineEnd <= 0) return;

                    string requestLine = req.Substring(0, lineEnd);
                    string[] parts = requestLine.Split(' ');
                    if (parts.Length < 2) return;

                    string method = parts[0].ToUpperInvariant();
                    string pathAndQuery = parts[1];

                    if (method == "OPTIONS")
                    {
                        WriteResponse(stream, "204 No Content", "text/plain", "");
                        return;
                    }

                    if (pathAndQuery.StartsWith("/status", StringComparison.OrdinalIgnoreCase))
                    {
                        float v;
                        bool m;
                        bool sh;
                        bool conn;
                        lock (_lock)
                        {
                            v = _volume;
                            m = _muted;
                            sh = _shuffle;
                            conn = _lastSeenUtc != DateTime.MinValue &&
                                   (DateTime.UtcNow - _lastSeenUtc).TotalSeconds < ConnectedTimeoutSec;
                        }
                        string statusJson = string.Format(
                            CultureInfo.InvariantCulture,
                            "{{\"connected\":{0},\"volume\":{1:0.###},\"muted\":{2},\"shuffle\":{3}}}",
                            conn ? "true" : "false", v, m ? "true" : "false", sh ? "true" : "false");
                        WriteResponse(stream, "200 OK", "application/json", statusJson);
                        return;
                    }

                    if (pathAndQuery.StartsWith("/wait", StringComparison.OrdinalIgnoreCase) ||
                        pathAndQuery.StartsWith("/sync", StringComparison.OrdinalIgnoreCase))
                    {
                        bool immediate = false;
                        ParseSyncQuery(pathAndQuery, out immediate);

                        string cmdJson = "{}";
                        bool hasCmd = TryDequeueCommand(out cmdJson);

                        // Long-poll gently (up to 3 s) so idle traffic drops ~60% while drags arrive in < 2 ms
                        if (!hasCmd && !immediate && pathAndQuery.StartsWith("/wait", StringComparison.OrdinalIgnoreCase))
                        {
                            _cmdSignal.WaitOne(3000);
                            if (!_running) return;
                            hasCmd = TryDequeueCommand(out cmdJson);
                        }

                        WriteResponse(stream, "200 OK", "application/json", hasCmd ? cmdJson : "{}");
                        return;
                    }

                    WriteResponse(stream, "404 Not Found", "text/plain", "not found");
                }
            }
            catch
            {
                // Ignore disconnected sockets cleanly
            }
        }

        private void ParseSyncQuery(string pathAndQuery, out bool immediate)
        {
            immediate = false;
            int qIdx = pathAndQuery.IndexOf('?');
            if (qIdx < 0 || qIdx + 1 >= pathAndQuery.Length)
            {
                lock (_lock) { _lastSeenUtc = DateTime.UtcNow; }
                return;
            }

            string query = pathAndQuery.Substring(qIdx + 1);
            string[] pairs = query.Split('&');
            float? parsedVol = null;
            bool? parsedMute = null;
            bool? parsedShuffle = null;

            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = pairs[i].Substring(0, eq);
                string val = pairs[i].Substring(eq + 1);
                if (k == "v")
                {
                    float fv;
                    if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out fv))
                    {
                        parsedVol = Math.Max(0f, Math.Min(1f, fv));
                    }
                }
                else if (k == "m")
                {
                    parsedMute = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                }
                else if (k == "sh")
                {
                    parsedShuffle = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                }
                else if (k == "now" && val == "1")
                {
                    immediate = true;
                }
            }

            lock (_lock)
            {
                _lastSeenUtc = DateTime.UtcNow;
                // Do not clobber our optimistic value while a local command is still waiting to be sent
                if (!_hasPendingVolume && parsedVol.HasValue)
                    _volume = parsedVol.Value;
                if (!_hasPendingMute && parsedMute.HasValue)
                    _muted = parsedMute.Value;
                if (!_hasPendingShuffle && parsedShuffle.HasValue)
                    _shuffle = parsedShuffle.Value;
            }
        }

        private bool TryDequeueCommand(out string json)
        {
            lock (_lock)
            {
                bool hasV = _hasPendingVolume;
                bool hasM = _hasPendingMute;
                bool hasS = _hasPendingShuffle;
                if (!hasV && !hasM && !hasS)
                {
                    _cmdSignal.Reset();
                    json = "{}";
                    return false;
                }

                StringBuilder sb = new StringBuilder();
                sb.Append("{");
                bool first = true;
                if (hasV)
                {
                    sb.Append("\"setVolume\":");
                    sb.Append(_pendingVolume.ToString("0.###", CultureInfo.InvariantCulture));
                    _hasPendingVolume = false;
                    first = false;
                }
                if (hasM)
                {
                    if (!first) sb.Append(",");
                    if (_useExplicitMuteValue)
                    {
                        sb.Append("\"setMute\":");
                        sb.Append(_pendingMuteValue ? "true" : "false");
                    }
                    else if (_pendingToggleMute)
                    {
                        sb.Append("\"toggleMute\":true");
                    }
                    _hasPendingMute = false;
                    first = false;
                }
                if (hasS)
                {
                    if (!first) sb.Append(",");
                    sb.Append("\"toggleShuffle\":true");
                    _hasPendingShuffle = false;
                }
                sb.Append("}");
                _cmdSignal.Reset();
                json = sb.ToString();
                return true;
            }
        }

        private static void WriteResponse(NetworkStream stream, string status, string contentType, string body)
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(body ?? "");
            string header =
                "HTTP/1.1 " + status + "\r\n" +
                "Content-Type: " + contentType + "\r\n" +
                "Content-Length: " + bodyBytes.Length + "\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Access-Control-Allow-Methods: GET, OPTIONS\r\n" +
                "Access-Control-Allow-Headers: *\r\n" +
                "Access-Control-Allow-Private-Network: true\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (bodyBytes.Length > 0)
                stream.Write(bodyBytes, 0, bodyBytes.Length);
        }

        public void Dispose()
        {
            _running = false;
            try { _cmdSignal.Set(); } catch { }
            try
            {
                if (_listener != null)
                {
                    _listener.Stop();
                    _listener = null;
                }
            }
            catch { }
        }
    }
}
