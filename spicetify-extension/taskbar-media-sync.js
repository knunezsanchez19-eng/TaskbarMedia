// TaskbarMedia Sync — Spicetify extension
// Links Spotify's internal volume slider, shuffle toggle, HD cover, and live playback queue 2-way with TaskbarMedia via 127.0.0.1:48621.
(function TaskbarMediaSync() {
    if (!window.Spicetify || !Spicetify.Player || !Spicetify.Platform) {
        setTimeout(TaskbarMediaSync, 300);
        return;
    }

    const BASE_URL = "http://127.0.0.1:48621";
    let stopped = false;
    let lastReportedVol = -1;
    let lastReportedMute = null;
    let lastReportedShuffle = null;
    let lastReportedArt = "";
    let suppressEchoUntil = 0;

    let lastPushedQueueHash = "__init__";
    let lastSeenQueueRev = null;
    let lastQueueCheckMs = 0;
    let queuePushTimer = null;
    let queuePushInFlight = false;
    let queuePushPendingForce = false;

    function getCurrentArtUrl() {
        try {
            const item = Spicetify.Player.data && Spicetify.Player.data.item;
            const md = (item && item.metadata) || {};
            let img = md.image_xlarge_url || md.image_large_url || md.image_url || md.image_small_url || "";
            if (img && img.indexOf("spotify:image:") === 0) {
                img = "https://i.scdn.co/image/" + img.slice("spotify:image:".length);
            }
            if (img && img.indexOf("http") === 0) return img;
        } catch (_) {}
        return "";
    }

    function getState() {
        let v = 1;
        let m = false;
        let sh = false;
        try {
            const rawV = Spicetify.Player.getVolume();
            if (typeof rawV === "number" && isFinite(rawV)) {
                v = Math.max(0, Math.min(1, rawV));
            }
        } catch (_) {}
        try {
            m = !!Spicetify.Player.getMute();
        } catch (_) {}
        try {
            sh = !!Spicetify.Player.getShuffle();
        } catch (_) {}
        return { v, m, sh, art: getCurrentArtUrl() };
    }

    function extractTrackInfo(raw) {
        if (!raw) return null;
        const ct = raw.contextTrack || raw.track || raw;
        const md = ct.metadata || raw.metadata || {};
        const title = md.title || raw.name || ct.name || "";
        if (!title) return null;

        let artist = md.artist_name || "";
        if (!artist && Array.isArray(raw.artists) && raw.artists.length > 0) {
            artist = raw.artists.map((a) => a.name).filter(Boolean).join(", ");
        }
        if (!artist && Array.isArray(ct.artists) && ct.artists.length > 0) {
            artist = ct.artists.map((a) => a.name).filter(Boolean).join(", ");
        }
        if (!artist && md.album_title) artist = md.album_title;

        const uri = ct.uri || raw.uri || "";
        if (uri && (uri.indexOf("spotify:delimiter") === 0 || uri.indexOf("spotify:ad:") === 0)) {
            return null;
        }

        const uid = ct.uid || raw.uid || "";

        let durSec = 0;
        const rawDur = md.duration || raw.duration || (raw.duration && raw.duration.milliseconds) || 0;
        if (typeof rawDur === "object" && rawDur && typeof rawDur.milliseconds === "number") {
            durSec = Math.round(rawDur.milliseconds / 1000);
        } else {
            const num = Number(rawDur);
            if (isFinite(num) && num > 0) {
                durSec = num > 1000 ? Math.round(num / 1000) : Math.round(num);
            }
        }

        // Prefer smaller thumbnail first so all queue covers load near-instantly with minimal RAM
        let img = md.image_small_url || md.image_url || md.image_large_url || md.image_xlarge_url || "";
        if (!img && raw.album && Array.isArray(raw.album.images) && raw.album.images.length > 0) {
            img = raw.album.images[raw.album.images.length - 1].url || raw.album.images[0].url || "";
        }
        if (img && img.indexOf("spotify:image:") === 0) {
            img = "https://i.scdn.co/image/" + img.slice("spotify:image:".length);
        } else if (img && img.indexOf("http") !== 0) {
            img = "";
        }

        return {
            _uid: String(uid),
            t: String(title),
            a: String(artist),
            u: String(uri),
            d: durSec,
            i: String(img || "")
        };
    }

    function flattenQueueLists(lists, currentUid) {
        const out = [];
        const seen = new Set();
        for (const list of lists) {
            if (!Array.isArray(list)) continue;
            for (let i = 0; i < list.length && out.length < 12; i++) {
                const info = extractTrackInfo(list[i]);
                if (!info) continue;
                // Avoid echoing the currently playing item if Spotify includes it during transitions
                if (currentUid && info._uid && info._uid === currentUid) continue;
                const key = info._uid
                    ? "uid:" + info._uid
                    : "k:" + (info.u || "") + "|" + info.t + "|" + info.a;
                if (seen.has(key)) continue;
                seen.add(key);
                out.push({ t: info.t, a: info.a, u: info.u, d: info.d, i: info.i });
            }
        }
        return out;
    }

    async function getQueueSnapshot() {
        let currentUid = "";
        try {
            const cur = Spicetify.Player.data && Spicetify.Player.data.item;
            if (cur && cur.uid) currentUid = String(cur.uid);
        } catch (_) {}

        // 1. Prefer live internal PlayerAPI queue (always reflects manual "Add to queue" & shuffle jumps)
        try {
            const api = Spicetify.Platform && Spicetify.Platform.PlayerAPI;
            let live = null;
            if (api && api._queue && typeof api._queue.getQueue === "function") {
                live = await api._queue.getQueue();
            } else if (api && typeof api.getQueue === "function") {
                live = await api.getQueue();
            }
            if (live) {
                const queued = Array.isArray(live.queued) ? live.queued : [];
                const nextUp = Array.isArray(live.nextUp) ? live.nextUp : [];
                if (live.current && live.current.contextTrack && live.current.contextTrack.uid) {
                    currentUid = String(live.current.contextTrack.uid);
                }
                const combined = flattenQueueLists([queued, nextUp], currentUid);
                if (combined.length > 0 || (queued.length === 0 && nextUp.length === 0 && (!Spicetify.Queue || !Array.isArray(Spicetify.Queue.nextTracks) || Spicetify.Queue.nextTracks.length === 0))) {
                    return combined;
                }
            }
        } catch (_) {}

        // 2. Fallback to Spicetify.Queue — ALWAYS include BOTH queuedTracks AND nextTracks
        try {
            const q = Spicetify.Queue;
            if (q) {
                const sources = [];
                if (Array.isArray(q.queuedTracks)) sources.push(q.queuedTracks);
                if (Array.isArray(q.nextTracks)) sources.push(q.nextTracks);
                const combined = flattenQueueLists(sources, currentUid);
                if (combined.length > 0) return combined;
            }
        } catch (_) {}

        // 3. Final fallback to Player.data.nextItems
        try {
            const nextItems = Spicetify.Player.data && Spicetify.Player.data.nextItems;
            if (Array.isArray(nextItems)) {
                return flattenQueueLists([nextItems], currentUid);
            }
        } catch (_) {}

        return [];
    }

    function hashQueue(items) {
        let h = "";
        for (let i = 0; i < items.length; i++) {
            const x = items[i];
            h += `${x.u}|${x.t}|${x.a}|${x.d}\n`;
        }
        return h;
    }

    async function pushQueue(force) {
        if (queuePushInFlight) {
            if (force) queuePushPendingForce = true;
            return;
        }
        queuePushInFlight = true;
        try {
            const items = await getQueueSnapshot();
            const h = hashQueue(items);
            if (!force && h === lastPushedQueueHash) return;

            const prevHash = lastPushedQueueHash;
            lastPushedQueueHash = h;
            try {
                const res = await fetch(`${BASE_URL}/queue`, {
                    method: "POST",
                    headers: { "Content-Type": "application/json; charset=utf-8" },
                    body: JSON.stringify(items),
                    cache: "no-store"
                });
                if (!res.ok) lastPushedQueueHash = prevHash;
            } catch (_) {
                lastPushedQueueHash = prevHash;
            }
        } catch (_) {
        } finally {
            queuePushInFlight = false;
            if (queuePushPendingForce) {
                queuePushPendingForce = false;
                pushQueue(true);
            }
        }
    }

    function scheduleQueuePush(delayMs, force) {
        if (queuePushTimer != null) clearTimeout(queuePushTimer);
        queuePushTimer = setTimeout(() => {
            queuePushTimer = null;
            pushQueue(!!force);
        }, delayMs);
    }

    function checkQueueRevisionAndSync(now) {
        let rev = null;
        try {
            if (Spicetify.Queue && Spicetify.Queue.queueRevision != null) {
                rev = String(Spicetify.Queue.queueRevision);
            }
        } catch (_) {}

        if (rev !== null && rev !== lastSeenQueueRev) {
            lastSeenQueueRev = rev;
            lastQueueCheckMs = now;
            scheduleQueuePush(120, false);
            return;
        }

        if (now - lastQueueCheckMs >= 1200) {
            lastQueueCheckMs = now;
            pushQueue(false);
        }
    }

    async function playUri(uri) {
        if (!uri) return;
        try {
            if (typeof Spicetify.Player.playUri === "function") {
                await Spicetify.Player.playUri(uri);
            } else if (Spicetify.Platform && Spicetify.Platform.PlayerAPI && typeof Spicetify.Platform.PlayerAPI.play === "function") {
                await Spicetify.Platform.PlayerAPI.play({ uri });
            }
        } catch (_) {}
        scheduleQueuePush(300, true);
        setTimeout(() => pushQueue(false), 850);
    }

    function applyCommand(cmd) {
        if (!cmd || typeof cmd !== "object") return;
        if (typeof cmd.setVolume === "number" && isFinite(cmd.setVolume)) {
            const target = Math.max(0, Math.min(1, cmd.setVolume));
            suppressEchoUntil = Date.now() + 250;
            try {
                if (typeof Spicetify.Player.setVolume === "function") {
                    Spicetify.Player.setVolume(target);
                }
            } catch (_) {}
            lastReportedVol = target;
        }
        if (typeof cmd.setMute === "boolean") {
            suppressEchoUntil = Date.now() + 250;
            try {
                if (typeof Spicetify.Player.setMute === "function") {
                    Spicetify.Player.setMute(cmd.setMute);
                } else if (Spicetify.Player.getMute() !== cmd.setMute) {
                    Spicetify.Player.toggleMute();
                }
            } catch (_) {}
            lastReportedMute = cmd.setMute;
        } else if (cmd.toggleMute === true) {
            suppressEchoUntil = Date.now() + 250;
            try {
                Spicetify.Player.toggleMute();
            } catch (_) {}
            lastReportedMute = getState().m;
        }
        if (cmd.toggleShuffle === true) {
            suppressEchoUntil = Date.now() + 300;
            try {
                if (typeof Spicetify.Player.toggleShuffle === "function") {
                    Spicetify.Player.toggleShuffle();
                } else if (typeof Spicetify.Player.setShuffle === "function") {
                    Spicetify.Player.setShuffle(!getState().sh);
                }
            } catch (_) {}
            lastReportedShuffle = getState().sh;
            scheduleQueuePush(250, true);
            setTimeout(() => pushQueue(false), 800);
        }
        if (typeof cmd.playUri === "string" && cmd.playUri) {
            playUri(cmd.playUri);
        }
        if (cmd.getQueue === true) {
            pushQueue(true);
        }
    }

    async function pushImmediate() {
        const now = Date.now();
        checkQueueRevisionAndSync(now);

        if (now < suppressEchoUntil) return;
        const st = getState();
        if (Math.abs(st.v - lastReportedVol) < 0.004 &&
            st.m === lastReportedMute &&
            st.sh === lastReportedShuffle &&
            st.art === lastReportedArt) return;
        const shuffleChanged = (lastReportedShuffle !== null && st.sh !== lastReportedShuffle);
        lastReportedVol = st.v;
        lastReportedMute = st.m;
        lastReportedShuffle = st.sh;
        lastReportedArt = st.art;
        if (shuffleChanged) {
            scheduleQueuePush(220, false);
            setTimeout(() => pushQueue(false), 750);
        }
        try {
            const artParam = st.art ? `&art=${encodeURIComponent(st.art)}` : "";
            const url = `${BASE_URL}/sync?v=${st.v.toFixed(3)}&m=${st.m ? 1 : 0}&sh=${st.sh ? 1 : 0}${artParam}&now=1`;
            const res = await fetch(url, { cache: "no-store" });
            if (res.ok) {
                const cmd = await res.json();
                applyCommand(cmd);
            }
        } catch (_) {}
    }

    function hookEvents() {
        try {
            if (typeof Spicetify.Player.addEventListener === "function") {
                Spicetify.Player.addEventListener("songchange", () => {
                    pushImmediate();
                    scheduleQueuePush(180, false);
                    setTimeout(() => pushQueue(false), 650);
                });
                Spicetify.Player.addEventListener("onplaypause", () => {
                    scheduleQueuePush(250, false);
                });
            }
        } catch (_) {}

        try {
            const api = Spicetify.Platform && Spicetify.Platform.PlayerAPI;
            if (api && api._events && typeof api._events.addListener === "function") {
                api._events.addListener("queue_update", () => {
                    scheduleQueuePush(120, false);
                    setTimeout(() => pushQueue(false), 550);
                });
                api._events.addListener("update", () => {
                    checkQueueRevisionAndSync(Date.now());
                });
            }
            if (api && api._queue && api._queue._events && typeof api._queue._events.addListener === "function") {
                api._queue._events.addListener("queue_update", () => {
                    scheduleQueuePush(120, false);
                    setTimeout(() => pushQueue(false), 550);
                });
            }
        } catch (_) {}
    }

    async function pollLoop() {
        while (!stopped) {
            const st = getState();
            lastReportedVol = st.v;
            lastReportedMute = st.m;
            lastReportedShuffle = st.sh;
            lastReportedArt = st.art;
            try {
                const artParam = st.art ? `&art=${encodeURIComponent(st.art)}` : "";
                const url = `${BASE_URL}/wait?v=${st.v.toFixed(3)}&m=${st.m ? 1 : 0}&sh=${st.sh ? 1 : 0}${artParam}`;
                const res = await fetch(url, { cache: "no-store" });
                if (res.ok) {
                    const cmd = await res.json();
                    applyCommand(cmd);
                } else {
                    await new Promise((r) => setTimeout(r, 1500));
                }
            } catch (_) {
                // TaskbarMedia is not running right now — retry gently
                await new Promise((r) => setTimeout(r, 2000));
            }
        }
    }

    hookEvents();
    // Detect changes when the user moves Spotify's own volume slider, toggles shuffle, jumps tracks, or adds to queue
    setInterval(pushImmediate, 200);
    scheduleQueuePush(450, true);
    pollLoop();
})();
