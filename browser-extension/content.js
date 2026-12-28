// TaskbarMedia Sync — Universal browser content script
// Supports YouTube Music, YouTube, Apple Music Web, Spotify Web, Deezer, SoundCloud, and TIDAL Web.
(function TaskbarMediaBrowserContent() {
    if (window.__taskbarMediaContentLoaded) return;
    window.__taskbarMediaContentLoaded = true;

    const host = location.hostname.toLowerCase();

    function getSite() {
        if (host === "music.youtube.com") return "ytmusic";
        if (host === "youtube.com" || host.endsWith(".youtube.com")) return "youtube";
        if (host === "music.apple.com") return "applemusic";
        if (host === "open.spotify.com") return "spotifyweb";
        if (host === "deezer.com" || host.endsWith(".deezer.com")) return "deezer";
        if (host === "soundcloud.com" || host.endsWith(".soundcloud.com")) return "soundcloud";
        if (host === "tidal.com" || host.endsWith(".tidal.com")) return "tidal";
        return "other";
    }

    const site = getSite();
    const isKnownSite = site !== "other";
    let hadActiveMedia = false;

    function isMeaningfulMediaEl(el) {
        if (!el) return false;
        if (isKnownSite) return true;
        if (hadActiveMedia) return true;
        if (el.tagName === "AUDIO") return true;
        if (!el.muted && el.volume > 0) return true;
        try {
            if (navigator.mediaSession && navigator.mediaSession.metadata) return true;
        } catch (_) {}
        return false;
    }

    function getPrimaryMediaEl() {
        const els = Array.from(document.querySelectorAll("video, audio"));
        if (els.length === 0) return null;
        // Prefer actively playing & unmuted element (avoids hidden muted preview videos)
        const playingUnmuted = els.find((el) => !el.paused && !el.ended && !el.muted && el.volume > 0 && el.readyState >= 2);
        if (playingUnmuted) return playingUnmuted;
        const playing = els.find((el) => !el.paused && !el.ended && el.readyState >= 2);
        if (playing) return playing;
        const withSrc = els.find((el) => (el.src || el.currentSrc) && el.tagName === "AUDIO");
        if (withSrc) return withSrc;
        return els.find((el) => el.src || el.currentSrc) || els[0];
    }

    function getShuffleButton() {
        if (site === "ytmusic") {
            return document.querySelector("ytmusic-player-bar tp-yt-paper-icon-button.shuffle");
        }
        if (site === "applemusic") {
            return document.querySelector('button[aria-label*="Shuffle" i], button[aria-label*="Aleatorio" i]');
        }
        if (site === "spotifyweb") {
            return document.querySelector('button[data-testid="control-button-shuffle"]');
        }
        if (site === "deezer") {
            return document.querySelector('button[aria-label*="shuffle" i], button[aria-label*="aleatorio" i], button[data-testid="shuffle_button"]');
        }
        if (site === "soundcloud") {
            return document.querySelector("button.shuffleControl");
        }
        if (site === "tidal") {
            return document.querySelector('button[data-test="shuffle"]');
        }
        return null;
    }

    function isShuffleActive(btn) {
        if (!btn) return false;
        const pressed = btn.getAttribute("aria-pressed");
        if (pressed === "true") return true;
        if (pressed === "false") return false;
        if (btn.classList.contains("m-shuffling") || btn.classList.contains("active")) return true;
        if (site === "ytmusic") {
            const label = (btn.getAttribute("aria-label") || "").toLowerCase();
            if (label.includes("off") || label.includes("desactiv")) return true;
        }
        return false;
    }

    function parseDurationSec(text) {
        if (!text) return 0;
        const parts = text.trim().split(":").map((n) => parseInt(n, 10));
        if (parts.some((n) => isNaN(n))) return 0;
        if (parts.length === 2) return parts[0] * 60 + parts[1];
        if (parts.length === 3) return parts[0] * 3600 + parts[1] * 60 + parts[2];
        return 0;
    }

    let queueClickTargets = {};

    function readQueue() {
        const items = [];
        queueClickTargets = {};

        try {
            if (site === "ytmusic") {
                const nodes = Array.from(document.querySelectorAll("ytmusic-player-queue-item"));
                let pastSelected = false;
                for (let i = 0; i < nodes.length && items.length < 12; i++) {
                    const n = nodes[i];
                    if (n.hasAttribute("selected")) {
                        pastSelected = true;
                        continue;
                    }
                    if (!pastSelected && nodes.some((x) => x.hasAttribute("selected"))) continue;
                    const titleEl = n.querySelector(".song-title");
                    const artistEl = n.querySelector(".byline");
                    const durEl = n.querySelector(".duration");
                    const imgEl = n.querySelector("img");
                    const t = titleEl ? titleEl.textContent.trim() : "";
                    if (!t) continue;
                    const a = artistEl ? artistEl.textContent.trim() : "";
                    const d = durEl ? parseDurationSec(durEl.textContent) : 0;
                    const img = imgEl && imgEl.src && imgEl.src.startsWith("http") ? imgEl.src : "";
                    const key = `ytm:${i}`;
                    queueClickTargets[key] = () => {
                        const playBtn = n.querySelector("ytmusic-play-button-renderer") || n;
                        playBtn.click();
                    };
                    items.push({ t, a, u: key, d, i: img });
                }
            } else if (site === "spotifyweb") {
                // First look inside the actual Queue / Cola panel; otherwise fall back to visible tracklist rows
                const queueContainer = document.querySelector(
                    '[aria-label="Queue"], [aria-label="Cola"], [data-testid="queue-list"], aside [data-testid="now-playing-bar"]'
                );
                let rows = [];
                if (queueContainer) {
                    rows = Array.from(queueContainer.querySelectorAll('[data-testid="tracklist-row"]'));
                }
                if (rows.length === 0) {
                    rows = Array.from(document.querySelectorAll('aside [data-testid="tracklist-row"], [role="complementary"] [data-testid="tracklist-row"]'));
                }
                if (rows.length === 0) {
                    rows = Array.from(document.querySelectorAll('[data-testid="tracklist-row"]'));
                }

                for (let i = 0; i < rows.length && items.length < 12; i++) {
                    const r = rows[i];
                    const tEl =
                        r.querySelector('a[data-testid="internal-track-link"] div') ||
                        r.querySelector('a[data-testid="internal-track-link"]') ||
                        r.querySelector('[dir="auto"]');
                    const aEls = Array.from(r.querySelectorAll('a[href*="/artist/"]'));
                    const imgEl = r.querySelector('img[src*="i.scdn.co"], img');
                    const t = tEl ? tEl.textContent.trim() : "";
                    if (!t) continue;
                    const a = aEls.map((x) => x.textContent.trim()).filter(Boolean).join(", ");
                    const img = imgEl && imgEl.src && imgEl.src.startsWith("http") ? imgEl.src : "";
                    const durMatch = (r.textContent || "").match(/\b(\d{1,2}:\d{2})\b/);
                    const d = durMatch ? parseDurationSec(durMatch[1]) : 0;
                    const key = `spw:${i}`;
                    queueClickTargets[key] = () => {
                        const playBtn =
                            r.querySelector('button[aria-label*="Play" i], button[aria-label*="Reproduc" i]') ||
                            r.querySelector("button") ||
                            r;
                        if (playBtn.tagName === "BUTTON") {
                            playBtn.click();
                        } else {
                            r.dispatchEvent(new MouseEvent("dblclick", { bubbles: true }));
                        }
                    };
                    items.push({ t, a, u: key, d, i: img });
                }
            } else if (site === "applemusic") {
                const rows = Array.from(document.querySelectorAll(".queue-list__item, amp-lcd .up-next-item"));
                for (let i = 0; i < rows.length && items.length < 12; i++) {
                    const r = rows[i];
                    const tEl = r.querySelector(".title, .songs-list-row__song-name");
                    const aEl = r.querySelector(".subtitle, .songs-list-row__by-line");
                    const imgEl = r.querySelector("img");
                    const t = tEl ? tEl.textContent.trim() : "";
                    if (!t) continue;
                    const a = aEl ? aEl.textContent.trim() : "";
                    const img = imgEl && imgEl.src && imgEl.src.startsWith("http") ? imgEl.src : "";
                    const key = `am:${i}`;
                    queueClickTargets[key] = () => r.click();
                    items.push({ t, a, u: key, d: 0, i: img });
                }
            }
        } catch (_) {}

        return items;
    }

    function getHdArtUrl() {
        try {
            // 1. Prefer highest-resolution artwork from MediaSession metadata
            if (navigator.mediaSession && navigator.mediaSession.metadata && Array.isArray(navigator.mediaSession.metadata.artwork)) {
                const arts = navigator.mediaSession.metadata.artwork;
                let best = "";
                let bestSize = 0;
                for (const a of arts) {
                    if (!a || !a.src || !a.src.startsWith("http")) continue;
                    const m = (a.sizes || "").match(/(\d+)/);
                    const sz = m ? parseInt(m[1], 10) : 0;
                    if (sz >= bestSize || !best) {
                        bestSize = sz;
                        best = a.src;
                    }
                }
                if (best) return best;
            }
            // 2. Fallback for YouTube videos: clean HQ thumbnail
            if (site === "youtube" || site === "ytmusic") {
                const v = new URLSearchParams(location.search).get("v");
                if (v) return `https://i.ytimg.com/vi/${v}/hqdefault.jpg`;
            }
        } catch (_) {}
        return "";
    }

    function readState() {
        const media = getPrimaryMediaEl();
        const shBtn = getShuffleButton();
        const hasQueue = site === "ytmusic" || site === "spotifyweb" || site === "applemusic";
        return {
            site,
            playing: media ? (!media.paused && !media.ended) : false,
            v: media ? Math.max(0, Math.min(1, media.volume)) : 1,
            m: media ? !!media.muted : false,
            sh: isShuffleActive(shBtn),
            canSh: !!shBtn,
            canQ: hasQueue,
            art: getHdArtUrl()
        };
    }

    function applyCommand(cmd) {
        if (!cmd || typeof cmd !== "object") return;
        const media = getPrimaryMediaEl();

        if (typeof cmd.setVolume === "number" && isFinite(cmd.setVolume) && media) {
            const target = Math.max(0, Math.min(1, cmd.setVolume));
            media.volume = target;
            if (target > 0.005 && media.muted) media.muted = false;
        }
        if (typeof cmd.setMute === "boolean" && media) {
            media.muted = cmd.setMute;
        } else if (cmd.toggleMute === true && media) {
            media.muted = !media.muted;
        }
        if (cmd.toggleShuffle === true) {
            const shBtn = getShuffleButton();
            if (shBtn) shBtn.click();
        }
        if (typeof cmd.playUri === "string" && cmd.playUri && queueClickTargets[cmd.playUri]) {
            queueClickTargets[cmd.playUri]();
        }
        if (cmd.getQueue === true) {
            const items = readQueue();
            safeSend({ type: "queue", items });
        }
    }

    function safeSend(msg) {
        try {
            chrome.runtime.sendMessage(msg, (resp) => {
                if (chrome.runtime.lastError) return;
                if (resp && resp.cmd) applyCommand(resp.cmd);
            });
        } catch (_) {}
    }

    chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
        if (msg && msg.type === "cmd") {
            applyCommand(msg.cmd);
            sendResponse({ ok: true });
        } else if (msg && msg.type === "getState") {
            sendResponse(readState());
        } else if (msg && msg.type === "requestQueue") {
            sendResponse({ items: readQueue() });
        }
        return false;
    });

    // Report state smoothly when playing or when local volume/shuffle changes.
    // On unknown websites, stay completely quiet until real media plays to avoid noise/overhead.
    let lastHash = "";
    let lastQueuePush = 0;
    let pollTimer = null;

    function ensurePollTimer() {
        if (pollTimer != null) return;
        pollTimer = setInterval(tick, isKnownSite ? 400 : 800);
    }

    function stopPollTimerIfIdle() {
        if (isKnownSite || pollTimer == null) return;
        const media = getPrimaryMediaEl();
        const playing = media ? (!media.paused && !media.ended) : false;
        if (!playing) {
            clearInterval(pollTimer);
            pollTimer = null;
        }
    }

    function tick() {
        const media = getPrimaryMediaEl();
        if (!isKnownSite) {
            if (media && !media.paused && !media.ended && isMeaningfulMediaEl(media)) {
                hadActiveMedia = true;
            }
            if (!hadActiveMedia) {
                stopPollTimerIfIdle();
                return;
            }
        }

        const st = readState();
        const hash = `${st.playing ? 1 : 0}|${st.v.toFixed(2)}|${st.m ? 1 : 0}|${st.sh ? 1 : 0}|${st.canSh ? 1 : 0}|${st.canQ ? 1 : 0}|${st.art || ""}`;
        if (hash !== lastHash || st.playing) {
            lastHash = hash;
            safeSend({ type: "state", state: st });
        }
        if (st.playing) {
            ensurePollTimer();
        } else {
            stopPollTimerIfIdle();
        }
        // Keep queue fresh on Spotify Web / YouTube Music / Apple Music Web while open
        const now = Date.now();
        if (st.canQ && now - lastQueuePush > 2500) {
            lastQueuePush = now;
            const items = readQueue();
            if (items.length > 0) {
                safeSend({ type: "queue", items });
            }
        }
    }

    function onMediaEvent(e) {
        const t = e && e.target;
        if (!t || (t.tagName !== "AUDIO" && t.tagName !== "VIDEO")) return;
        if (!isKnownSite && !t.paused && !t.ended && isMeaningfulMediaEl(t)) {
            hadActiveMedia = true;
            ensurePollTimer();
        }
        tick();
    }

    ["play", "playing", "pause", "ended", "volumechange"].forEach((evt) => {
        document.addEventListener(evt, onMediaEvent, true);
    });

    if (isKnownSite) {
        ensurePollTimer();
    }
    tick();
})();
