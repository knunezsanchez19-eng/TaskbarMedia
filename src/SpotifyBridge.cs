using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace TaskbarMedia
{
    internal sealed class QueueTrackItem
    {
        public string Title;
        public string Artist;
        public string Uri;
        public string ImageUrl;
        public int DurationSec;
    }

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
        private bool _hasPendingGetQueue;
        private string _pendingPlayUri;

        private List<QueueTrackItem> _queueItems = new List<QueueTrackItem>();
        private DateTime _queueUpdatedUtc = DateTime.MinValue;
        public event Action QueueUpdated;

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

        public void RequestQueue()
        {
            lock (_lock)
            {
                _hasPendingGetQueue = true;
                _cmdSignal.Set();
            }
        }

        public void PlayUri(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;
            lock (_lock)
            {
                _pendingPlayUri = uri;
                _hasPendingGetQueue = true;
                _cmdSignal.Set();
            }
        }

        public List<QueueTrackItem> GetQueueSnapshot()
        {
            lock (_lock)
            {
                return new List<QueueTrackItem>(_queueItems);
            }
        }

        public DateTime QueueUpdatedUtc
        {
            get { lock (_lock) { return _queueUpdatedUtc; } }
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
                    byte[] buf = new byte[4096];
                    int read = stream.Read(buf, 0, buf.Length);
                    if (read <= 0) return;

                    string req = Encoding.UTF8.GetString(buf, 0, read);
                    int headerEnd = req.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (headerEnd < 0)
                    {
                        headerEnd = req.IndexOf("\n\n", StringComparison.Ordinal);
                    }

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

                    if (method == "POST" && pathAndQuery.StartsWith("/queue", StringComparison.OrdinalIgnoreCase))
                    {
                        string headers = headerEnd >= 0 ? req.Substring(0, headerEnd) : req;
                        int contentLength = ParseContentLength(headers);
                        string body = "";
                        if (headerEnd >= 0)
                        {
                            // Compute exact byte offset of body start so UTF-8 multi-byte characters stay aligned
                            int bodyStartByte = FindBodyStartByte(buf, read);
                            if (bodyStartByte >= 0)
                            {
                                int haveBytes = read - bodyStartByte;
                                int targetBytes = contentLength > 0 ? Math.Min(contentLength, 65536) : haveBytes;
                                byte[] bodyBuf = new byte[Math.Max(haveBytes, targetBytes)];
                                Buffer.BlockCopy(buf, bodyStartByte, bodyBuf, 0, Math.Min(haveBytes, bodyBuf.Length));
                                int total = Math.Min(haveBytes, bodyBuf.Length);
                                while (total < targetBytes)
                                {
                                    int n = stream.Read(bodyBuf, total, targetBytes - total);
                                    if (n <= 0) break;
                                    total += n;
                                }
                                body = Encoding.UTF8.GetString(bodyBuf, 0, total);
                            }
                        }

                        List<QueueTrackItem> parsed = ParseQueueJson(body);
                        lock (_lock)
                        {
                            _lastSeenUtc = DateTime.UtcNow;
                            _queueItems = parsed;
                            _queueUpdatedUtc = DateTime.UtcNow;
                        }
                        Action handler = QueueUpdated;
                        if (handler != null) handler();
                        WriteResponse(stream, "200 OK", "application/json", "{\"ok\":true,\"count\":" + parsed.Count + "}");
                        return;
                    }

                    if (pathAndQuery.StartsWith("/queue", StringComparison.OrdinalIgnoreCase))
                    {
                        List<QueueTrackItem> snap = GetQueueSnapshot();
                        StringBuilder sb = new StringBuilder();
                        sb.Append("[");
                        for (int i = 0; i < snap.Count; i++)
                        {
                            if (i > 0) sb.Append(",");
                            sb.Append("{\"t\":\"").Append(EscapeJson(snap[i].Title));
                            sb.Append("\",\"a\":\"").Append(EscapeJson(snap[i].Artist));
                            sb.Append("\",\"u\":\"").Append(EscapeJson(snap[i].Uri));
                            sb.Append("\",\"i\":\"").Append(EscapeJson(snap[i].ImageUrl));
                            sb.Append("\",\"d\":").Append(snap[i].DurationSec).Append("}");
                        }
                        sb.Append("]");
                        WriteResponse(stream, "200 OK", "application/json", sb.ToString());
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
                bool hasQ = _hasPendingGetQueue;
                string playUri = _pendingPlayUri;
                bool hasP = !string.IsNullOrEmpty(playUri);
                if (!hasV && !hasM && !hasS && !hasQ && !hasP)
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
                    first = false;
                }
                if (hasP)
                {
                    if (!first) sb.Append(",");
                    sb.Append("\"playUri\":\"").Append(EscapeJson(playUri)).Append("\"");
                    _pendingPlayUri = null;
                    first = false;
                }
                if (hasQ)
                {
                    if (!first) sb.Append(",");
                    sb.Append("\"getQueue\":true");
                    _hasPendingGetQueue = false;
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
                "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
                "Access-Control-Allow-Headers: *\r\n" +
                "Access-Control-Allow-Private-Network: true\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (bodyBytes.Length > 0)
                stream.Write(bodyBytes, 0, bodyBytes.Length);
        }

        private static int FindBodyStartByte(byte[] buf, int length)
        {
            for (int i = 0; i <= length - 4; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                    return i + 4;
            }
            for (int i = 0; i <= length - 2; i++)
            {
                if (buf[i] == 10 && buf[i + 1] == 10)
                    return i + 2;
            }
            return -1;
        }

        private static int ParseContentLength(string headers)
        {
            string[] lines = headers.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    int val;
                    if (int.TryParse(lines[i].Substring(15).Trim(), out val) && val >= 0)
                        return val;
                }
            }
            return 0;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length + 4);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        // Minimal dependency-free JSON parser for [{"t":"...","a":"...","u":"...","d":123}, ...]
        private static List<QueueTrackItem> ParseQueueJson(string json)
        {
            List<QueueTrackItem> result = new List<QueueTrackItem>();
            if (string.IsNullOrEmpty(json)) return result;

            int i = 0;
            int len = json.Length;
            while (i < len)
            {
                int objStart = json.IndexOf('{', i);
                if (objStart < 0) break;
                int pos = objStart + 1;

                QueueTrackItem item = new QueueTrackItem();
                item.Title = "";
                item.Artist = "";
                item.Uri = "";
                item.ImageUrl = "";

                while (pos < len)
                {
                    SkipWs(json, ref pos);
                    if (pos >= len) break;
                    if (json[pos] == '}') { pos++; break; }
                    if (json[pos] == ',') { pos++; continue; }
                    if (json[pos] != '"') { pos++; continue; }

                    string key = ReadJsonString(json, ref pos);
                    SkipWs(json, ref pos);
                    if (pos < len && json[pos] == ':') pos++;
                    SkipWs(json, ref pos);

                    if (pos < len && json[pos] == '"')
                    {
                        string val = ReadJsonString(json, ref pos);
                        if (key == "t") item.Title = val;
                        else if (key == "a") item.Artist = val;
                        else if (key == "u") item.Uri = val;
                        else if (key == "i") item.ImageUrl = val;
                    }
                    else
                    {
                        int numStart = pos;
                        while (pos < len && (char.IsDigit(json[pos]) || json[pos] == '-' || json[pos] == '.'))
                            pos++;
                        if (key == "d")
                        {
                            double dv;
                            if (double.TryParse(json.Substring(numStart, pos - numStart),
                                NumberStyles.Float, CultureInfo.InvariantCulture, out dv))
                            {
                                item.DurationSec = (int)Math.Round(dv);
                            }
                        }
                    }
                }

                if (!string.IsNullOrEmpty(item.Title))
                    result.Add(item);

                i = pos;
                if (result.Count >= 16) break;
            }
            return result;
        }

        private static void SkipWs(string s, ref int pos)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
        }

        private static string ReadJsonString(string s, ref int pos)
        {
            if (pos >= s.Length || s[pos] != '"') return "";
            pos++;
            StringBuilder sb = new StringBuilder();
            while (pos < s.Length)
            {
                char c = s[pos++];
                if (c == '"') break;
                if (c == '\\' && pos < s.Length)
                {
                    char esc = s[pos++];
                    if (esc == '"') sb.Append('"');
                    else if (esc == '\\') sb.Append('\\');
                    else if (esc == '/') sb.Append('/');
                    else if (esc == 'n') sb.Append('\n');
                    else if (esc == 'r') sb.Append('\r');
                    else if (esc == 't') sb.Append('\t');
                    else if (esc == 'u' && pos + 3 < s.Length)
                    {
                        int code;
                        if (int.TryParse(s.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        {
                            sb.Append((char)code);
                            pos += 4;
                        }
                    }
                    else sb.Append(esc);
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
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
