// TaskbarMedia Sync — Spicetify extension
// Links Spotify's internal volume slider, shuffle toggle, and playback queue 2-way with TaskbarMedia via 127.0.0.1:48621.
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
        const ct = raw.contextTrack || raw;
        const md = ct.metadata || raw.metadata || {};
        const title = md.title || raw.name || ct.name || "";
        if (!title) return null;

        let artist = md.artist_name || "";
        if (!artist && Array.isArray(raw.artists) && raw.artists.length > 0) {
            artist = raw.artists.map((a) => a.name).filter(Boolean).join(", ");
        }
        if (!artist && md.album_title) artist = md.album_title;

        const uri = ct.uri || raw.uri || "";
        if (uri && (uri.indexOf("spotify:delimiter") === 0 || uri.indexOf("spotify:ad:") === 0)) {
            return null;
        }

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

        return { t: String(title), a: String(artist), u: String(uri), d: durSec, i: String(img || "") };
    }

    function getQueueSnapshot() {
        const out = [];
        const seen = new Set();
        try {
            const q = Spicetify.Queue || (Spicetify.Player.data && Spicetify.Player.data.nextItems ? { nextTracks: Spicetify.Player.data.nextItems } : null);
            const sources = [];
            if (q) {
                if (Array.isArray(q.nextTracks)) sources.push(q.nextTracks);
                else if (Array.isArray(q.queuedTracks)) sources.push(q.queuedTracks);
            }
            for (const list of sources) {
                for (let i = 0; i < list.length && out.length < 12; i++) {
                    const info = extractTrackInfo(list[i]);
                    if (!info) continue;
                    const key = (info.u || "") + "|" + info.t + "|" + info.a;
                    if (seen.has(key)) continue;
                    seen.add(key);
                    out.push(info);
                }
            }
        } catch (_) {}
        return out;
    }

    async function pushQueue() {
        try {
            const items = getQueueSnapshot();
            await fetch(`${BASE_URL}/queue`, {
                method: "POST",
                headers: { "Content-Type": "application/json; charset=utf-8" },
                body: JSON.stringify(items),
                cache: "no-store"
            });
        } catch (_) {}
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
        setTimeout(pushQueue, 450);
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
            setTimeout(pushQueue, 350);
        }
        if (typeof cmd.playUri === "string" && cmd.playUri) {
            playUri(cmd.playUri);
        }
        if (cmd.getQueue === true) {
            pushQueue();
        }
    }

    async function pushImmediate() {
        if (Date.now() < suppressEchoUntil) return;
        const st = getState();
        if (Math.abs(st.v - lastReportedVol) < 0.004 &&
            st.m === lastReportedMute &&
            st.sh === lastReportedShuffle &&
            st.art === lastReportedArt) return;
        lastReportedVol = st.v;
        lastReportedMute = st.m;
        lastReportedShuffle = st.sh;
        lastReportedArt = st.art;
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

    // Detect changes when the user moves Spotify's own volume slider or toggles shuffle
    setInterval(pushImmediate, 200);
    pollLoop();
})();
