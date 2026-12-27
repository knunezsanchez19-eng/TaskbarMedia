using System;
using System.Collections.Generic;
using System.Globalization;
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

    internal sealed class BridgeSourceState
    {
        public readonly object LockObj = new object();
        public readonly ManualResetEvent CmdSignal = new ManualResetEvent(false);

        public float Volume = 1f;
        public bool Muted;
        public bool Shuffle;
        public bool HasQueueSupport;
        public bool HasShuffleSupport;
        public string ArtUrl = "";
        public DateTime LastSeenUtc = DateTime.MinValue;

        public bool HasPendingVolume;
        public float PendingVolume;
        public bool HasPendingMute;
        public bool PendingToggleMute;
        public bool PendingMuteValue;
        public bool UseExplicitMuteValue;
        public bool HasPendingShuffle;
        public bool HasPendingGetQueue;
        public string PendingPlayUri;

        public List<QueueTrackItem> QueueItems = new List<QueueTrackItem>();
        public DateTime QueueUpdatedUtc = DateTime.MinValue;
    }

    // Lightweight loopback-only multi-source HTTP bridge (127.0.0.1:48621).
    // Supports Spotify desktop (src=spotify, default) AND browser web players (src=browser)
    // simultaneously without clobbering each other's volume, shuffle, or queue state.
    internal sealed class SpotifyBridge : IDisposable
    {
        public const int Port = 48621;
        public const string SourceSpotify = "spotify";
        public const string SourceBrowser = "browser";
        private const double ConnectedTimeoutSec = 8.0;

        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;

        private readonly object _sourcesLock = new object();
        private readonly Dictionary<string, BridgeSourceState> _sources =
            new Dictionary<string, BridgeSourceState>(StringComparer.OrdinalIgnoreCase);

        public event Action QueueUpdated;

        private BridgeSourceState GetOrCreateSource(string sourceKey)
        {
            string key = NormalizeSource(sourceKey);
            lock (_sourcesLock)
            {
                BridgeSourceState st;
                if (!_sources.TryGetValue(key, out st))
                {
                    st = new BridgeSourceState();
                    _sources[key] = st;
                }
                return st;
            }
        }

        private BridgeSourceState TryGetSource(string sourceKey)
        {
            string key = NormalizeSource(sourceKey);
            lock (_sourcesLock)
            {
                BridgeSourceState st;
                _sources.TryGetValue(key, out st);
                return st;
            }
        }

        private static string NormalizeSource(string sourceKey)
        {
            if (string.IsNullOrEmpty(sourceKey)) return SourceSpotify;
            string lower = sourceKey.Trim().ToLowerInvariant();
            if (lower == SourceBrowser) return SourceBrowser;
            return SourceSpotify;
        }

        public bool IsSourceConnected(string sourceKey)
        {
            BridgeSourceState st = TryGetSource(sourceKey);
            if (st == null) return false;
            lock (st.LockObj)
            {
                return st.LastSeenUtc != DateTime.MinValue &&
                       (DateTime.UtcNow - st.LastSeenUtc).TotalSeconds < ConnectedTimeoutSec;
            }
        }

        public bool IsConnected { get { return IsSourceConnected(SourceSpotify); } }

        public bool SourceHasQueue(string sourceKey)
        {
            BridgeSourceState st = TryGetSource(sourceKey);
            if (st == null) return false;
            lock (st.LockObj)
            {
                bool alive = st.LastSeenUtc != DateTime.MinValue &&
                             (DateTime.UtcNow - st.LastSeenUtc).TotalSeconds < ConnectedTimeoutSec;
                if (!alive) return false;
                if (NormalizeSource(sourceKey) == SourceSpotify) return true;
                return st.HasQueueSupport;
            }
        }

        public bool SourceHasShuffle(string sourceKey)
        {
            BridgeSourceState st = TryGetSource(sourceKey);
            if (st == null) return false;
            lock (st.LockObj)
            {
                bool alive = st.LastSeenUtc != DateTime.MinValue &&
                             (DateTime.UtcNow - st.LastSeenUtc).TotalSeconds < ConnectedTimeoutSec;
                if (!alive) return false;
                if (NormalizeSource(sourceKey) == SourceSpotify) return true;
                return st.HasShuffleSupport;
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
                _acceptThread.Name = "MediaBridgeAccept";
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
            return TryGetVolume(SourceSpotify, out level, out muted);
        }

        public bool TryGetVolume(string sourceKey, out float level, out bool muted)
        {
            BridgeSourceState st = TryGetSource(sourceKey);
            if (st != null)
            {
                lock (st.LockObj)
                {
                    if (st.LastSeenUtc != DateTime.MinValue &&
                        (DateTime.UtcNow - st.LastSeenUtc).TotalSeconds < ConnectedTimeoutSec)
                    {
                        level = st.Volume;
                        muted = st.Muted;
                        return true;
                    }
                }
            }
            level = 1f;
            muted = false;
            return false;
        }

        public void SetVolume(float level) { SetVolume(SourceSpotify, level); }

        public void SetVolume(string sourceKey, float level)
        {
            level = Math.Max(0f, Math.Min(1f, level));
            BridgeSourceState st = GetOrCreateSource(sourceKey);
            lock (st.LockObj)
            {
                st.Volume = level;
                st.PendingVolume = level;
                st.HasPendingVolume = true;
                if (level > 0.005f && st.Muted)
                {
                    st.Muted = false;
                    st.HasPendingMute = true;
                    st.PendingToggleMute = false;
                    st.UseExplicitMuteValue = true;
                    st.PendingMuteValue = false;
                }
                st.CmdSignal.Set();
            }
        }

        public void ToggleMute() { ToggleMute(SourceSpotify); }

        public void ToggleMute(string sourceKey)
        {
            BridgeSourceState st = GetOrCreateSource(sourceKey);
            lock (st.LockObj)
            {
                st.Muted = !st.Muted;
                st.HasPendingMute = true;
                st.PendingToggleMute = true;
                st.UseExplicitMuteValue = false;
                st.CmdSignal.Set();
            }
        }

        public bool TryGetShuffle(out bool isShuffle) { return TryGetShuffle(SourceSpotify, out isShuffle); }

        public bool TryGetShuffle(string sourceKey, out bool isShuffle)
        {
            BridgeSourceState st = TryGetSource(sourceKey);
            if (st != null)
            {
                lock (st.LockObj)
                {
                    if (st.LastSeenUtc != DateTime.MinValue &&
                        (DateTime.UtcNow - st.LastSeenUtc).TotalSeconds < ConnectedTimeoutSec)
                    {
                        isShuffle = st.Shuffle;
                        return true;
                    }
                }
            }
            isShuffle = false;
            return false;
        }

        public void ToggleShuffle() { ToggleShuffle(SourceSpotify); }

        public void ToggleShuffle(string sourceKey)
        {
            BridgeSourceState st = GetOrCreateSource(sourceKey);
            lock (st.LockObj)
            {
                st.Shuffle = !st.Shuffle;
                st.HasPendingShuffle = true;
                st.CmdSignal.Set();
            }
        }

        public void RequestQueue() { RequestQueue(SourceSpotify); }

        public void RequestQueue(string sourceKey)
        {
            BridgeSourceState st = GetOrCreateSource(sourceKey);
            lock (st.LockObj)
            {
                st.HasPendingGetQueue = true;
                st.CmdSignal.Set();
            }
        }

        public void PlayUri(string uri) { PlayUri(SourceSpotify, uri); }

        public void PlayUri(string sourceKey, string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;
            BridgeSourceState st = GetOrCreateSource(sourceKey);
            lock (st.LockObj)
            {
                st.PendingPlayUri = uri;
                st.HasPendingGetQueue = true;
                st.CmdSignal.Set();
            }
        }

        public List<QueueTrackItem> GetQueueSnapshot() { return GetQueueSnapshot(SourceSpotify); }

        public List<QueueTrackItem> GetQueueSnapshot(string sourceKey)
        {
            BridgeSourceState st = TryGetSource(sourceKey);
            if (st == null) return new List<QueueTrackItem>();
            lock (st.LockObj)
            {
                return new List<QueueTrackItem>(st.QueueItems);
            }
        }

        public bool TryGetArtUrl(string sourceKey, out string artUrl)
        {
            BridgeSourceState st = TryGetSource(sourceKey);
            if (st != null)
            {
                lock (st.LockObj)
                {
                    if (st.LastSeenUtc != DateTime.MinValue &&
                        (DateTime.UtcNow - st.LastSeenUtc).TotalSeconds < ConnectedTimeoutSec &&
                        !string.IsNullOrEmpty(st.ArtUrl))
                    {
                        artUrl = st.ArtUrl;
                        return true;
                    }
                }
            }
            artUrl = "";
            return false;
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
                        headerEnd = req.IndexOf("\n\n", StringComparison.Ordinal);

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

                    string srcKey = ExtractQueryParam(pathAndQuery, "src");
                    if (string.IsNullOrEmpty(srcKey)) srcKey = SourceSpotify;

                    if (method == "POST" && pathAndQuery.StartsWith("/queue", StringComparison.OrdinalIgnoreCase))
                    {
                        string headers = headerEnd >= 0 ? req.Substring(0, headerEnd) : req;
                        int contentLength = ParseContentLength(headers);
                        string body = "";
                        if (headerEnd >= 0)
                        {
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
                        BridgeSourceState st = GetOrCreateSource(srcKey);
                        lock (st.LockObj)
                        {
                            st.LastSeenUtc = DateTime.UtcNow;
                            st.QueueItems = parsed;
                            st.QueueUpdatedUtc = DateTime.UtcNow;
                            if (parsed.Count > 0) st.HasQueueSupport = true;
                        }
                        Action handler = QueueUpdated;
                        if (handler != null) handler();
                        WriteResponse(stream, "200 OK", "application/json", "{\"ok\":true,\"count\":" + parsed.Count + "}");
                        return;
                    }

                    if (pathAndQuery.StartsWith("/queue", StringComparison.OrdinalIgnoreCase))
                    {
                        List<QueueTrackItem> snap = GetQueueSnapshot(srcKey);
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
                        string statusJson = BuildStatusJson(srcKey);
                        WriteResponse(stream, "200 OK", "application/json", statusJson);
                        return;
                    }

                    if (pathAndQuery.StartsWith("/wait", StringComparison.OrdinalIgnoreCase) ||
                        pathAndQuery.StartsWith("/sync", StringComparison.OrdinalIgnoreCase))
                    {
                        bool immediate;
                        BridgeSourceState st = GetOrCreateSource(srcKey);
                        ParseSyncQuery(st, pathAndQuery, out immediate);

                        string cmdJson;
                        bool hasCmd = TryDequeueCommand(st, out cmdJson);

                        if (!hasCmd && !immediate && pathAndQuery.StartsWith("/wait", StringComparison.OrdinalIgnoreCase))
                        {
                            st.CmdSignal.WaitOne(3000);
                            if (!_running) return;
                            hasCmd = TryDequeueCommand(st, out cmdJson);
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

        private string BuildStatusJson(string srcKey)
        {
            BridgeSourceState st = TryGetSource(srcKey);
            float v = 1f;
            bool m = false;
            bool sh = false;
            bool conn = false;
            if (st != null)
            {
                lock (st.LockObj)
                {
                    v = st.Volume;
                    m = st.Muted;
                    sh = st.Shuffle;
                    conn = st.LastSeenUtc != DateTime.MinValue &&
                           (DateTime.UtcNow - st.LastSeenUtc).TotalSeconds < ConnectedTimeoutSec;
                }
            }
            bool spConn = IsSourceConnected(SourceSpotify);
            bool brConn = IsSourceConnected(SourceBrowser);
            return string.Format(
                CultureInfo.InvariantCulture,
                "{{\"connected\":{0},\"volume\":{1:0.###},\"muted\":{2},\"shuffle\":{3},\"sources\":{{\"spotify\":{4},\"browser\":{5}}}}}",
                conn ? "true" : "false", v, m ? "true" : "false", sh ? "true" : "false",
                spConn ? "true" : "false", brConn ? "true" : "false");
        }

        private static string ExtractQueryParam(string pathAndQuery, string key)
        {
            int qIdx = pathAndQuery.IndexOf('?');
            if (qIdx < 0 || qIdx + 1 >= pathAndQuery.Length) return null;
            string[] pairs = pathAndQuery.Substring(qIdx + 1).Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(pairs[i].Substring(0, eq), key, StringComparison.OrdinalIgnoreCase))
                    return pairs[i].Substring(eq + 1);
            }
            return null;
        }

        private static void ParseSyncQuery(BridgeSourceState st, string pathAndQuery, out bool immediate)
        {
            immediate = false;
            int qIdx = pathAndQuery.IndexOf('?');
            if (qIdx < 0 || qIdx + 1 >= pathAndQuery.Length)
            {
                lock (st.LockObj) { st.LastSeenUtc = DateTime.UtcNow; }
                return;
            }

            string query = pathAndQuery.Substring(qIdx + 1);
            string[] pairs = query.Split('&');
            float? parsedVol = null;
            bool? parsedMute = null;
            bool? parsedShuffle = null;
            bool? parsedCanShuffle = null;
            bool? parsedCanQueue = null;
            string parsedArtUrl = null;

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
                        parsedVol = Math.Max(0f, Math.Min(1f, fv));
                }
                else if (k == "m")
                {
                    parsedMute = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                }
                else if (k == "sh")
                {
                    parsedShuffle = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                }
                else if (k == "cansh")
                {
                    parsedCanShuffle = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                }
                else if (k == "canq")
                {
                    parsedCanQueue = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                }
                else if (k == "art")
                {
                    try
                    {
                        string decoded = Uri.UnescapeDataString(val);
                        if (decoded.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                            decoded.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        {
                            parsedArtUrl = decoded;
                        }
                    }
                    catch { }
                }
                else if (k == "now" && val == "1")
                {
                    immediate = true;
                }
            }

            lock (st.LockObj)
            {
                st.LastSeenUtc = DateTime.UtcNow;
                if (!st.HasPendingVolume && parsedVol.HasValue)
                    st.Volume = parsedVol.Value;
                if (!st.HasPendingMute && parsedMute.HasValue)
                    st.Muted = parsedMute.Value;
                if (!st.HasPendingShuffle && parsedShuffle.HasValue)
                    st.Shuffle = parsedShuffle.Value;
                if (parsedCanShuffle.HasValue)
                    st.HasShuffleSupport = parsedCanShuffle.Value;
                if (parsedCanQueue.HasValue)
                    st.HasQueueSupport = parsedCanQueue.Value;
                if (parsedArtUrl != null)
                    st.ArtUrl = parsedArtUrl;
            }
        }

        private static bool TryDequeueCommand(BridgeSourceState st, out string json)
        {
            lock (st.LockObj)
            {
                bool hasV = st.HasPendingVolume;
                bool hasM = st.HasPendingMute;
                bool hasS = st.HasPendingShuffle;
                bool hasQ = st.HasPendingGetQueue;
                string playUri = st.PendingPlayUri;
                bool hasP = !string.IsNullOrEmpty(playUri);
                if (!hasV && !hasM && !hasS && !hasQ && !hasP)
                {
                    st.CmdSignal.Reset();
                    json = "{}";
                    return false;
                }

                StringBuilder sb = new StringBuilder();
                sb.Append("{");
                bool first = true;
                if (hasV)
                {
                    sb.Append("\"setVolume\":");
                    sb.Append(st.PendingVolume.ToString("0.###", CultureInfo.InvariantCulture));
                    st.HasPendingVolume = false;
                    first = false;
                }
                if (hasM)
                {
                    if (!first) sb.Append(",");
                    if (st.UseExplicitMuteValue)
                    {
                        sb.Append("\"setMute\":");
                        sb.Append(st.PendingMuteValue ? "true" : "false");
                    }
                    else if (st.PendingToggleMute)
                    {
                        sb.Append("\"toggleMute\":true");
                    }
                    st.HasPendingMute = false;
                    first = false;
                }
                if (hasS)
                {
                    if (!first) sb.Append(",");
                    sb.Append("\"toggleShuffle\":true");
                    st.HasPendingShuffle = false;
                    first = false;
                }
                if (hasP)
                {
                    if (!first) sb.Append(",");
                    sb.Append("\"playUri\":\"").Append(EscapeJson(playUri)).Append("\"");
                    st.PendingPlayUri = null;
                    first = false;
                }
                if (hasQ)
                {
                    if (!first) sb.Append(",");
                    sb.Append("\"getQueue\":true");
                    st.HasPendingGetQueue = false;
                }
                sb.Append("}");
                st.CmdSignal.Reset();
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

        // Minimal dependency-free JSON parser for [{"t":"...","a":"...","u":"...","i":"...","d":123}, ...]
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
            lock (_sourcesLock)
            {
                foreach (BridgeSourceState st in _sources.Values)
                {
                    try { st.CmdSignal.Set(); } catch { }
                }
            }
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
