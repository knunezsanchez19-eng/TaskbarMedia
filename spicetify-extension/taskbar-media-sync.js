// TaskbarMedia Sync — Spicetify extension
// Links Spotify's internal volume slider 2-way with TaskbarMedia via 127.0.0.1:48621.
(function TaskbarMediaSync() {
    if (!window.Spicetify || !Spicetify.Player || !Spicetify.Platform) {
        setTimeout(TaskbarMediaSync, 300);
        return;
    }

    const BASE_URL = "http://127.0.0.1:48621";
    let stopped = false;
    let lastReportedVol = -1;
    let lastReportedMute = null;
    let suppressEchoUntil = 0;

    function getState() {
        let v = 1;
        let m = false;
        try {
            const rawV = Spicetify.Player.getVolume();
            if (typeof rawV === "number" && isFinite(rawV)) {
                v = Math.max(0, Math.min(1, rawV));
            }
        } catch (_) {}
        try {
            m = !!Spicetify.Player.getMute();
        } catch (_) {}
        return { v, m };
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
    }

    async function pushImmediate() {
        if (Date.now() < suppressEchoUntil) return;
        const st = getState();
        if (Math.abs(st.v - lastReportedVol) < 0.004 && st.m === lastReportedMute) return;
        lastReportedVol = st.v;
        lastReportedMute = st.m;
        try {
            const url = `${BASE_URL}/sync?v=${st.v.toFixed(3)}&m=${st.m ? 1 : 0}&now=1`;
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
            try {
                const url = `${BASE_URL}/wait?v=${st.v.toFixed(3)}&m=${st.m ? 1 : 0}`;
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

    // Detect changes when the user moves Spotify's own volume slider
    setInterval(pushImmediate, 200);
    pollLoop();
})();
