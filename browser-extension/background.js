// TaskbarMedia Sync — Universal browser background service worker
// Bridges the active/playing streaming tab to TaskbarMedia's loopback server (127.0.0.1:48621?src=browser).
const BASE_URL = "http://127.0.0.1:48621";
const SRC = "browser";

let activeTabId = null;
let latestState = { v: 1, m: false, sh: false, canSh: false, canQ: false, playing: false };
let lastPushUtc = 0;
let pollRunning = false;

async function pushQueueToBridge(items) {
    try {
        await fetch(`${BASE_URL}/queue?src=${SRC}`, {
            method: "POST",
            headers: { "Content-Type": "application/json; charset=utf-8" },
            body: JSON.stringify(Array.isArray(items) ? items : []),
            cache: "no-store"
        });
    } catch (_) {}
}

async function handleBridgeCommand(cmd) {
    if (!cmd || typeof cmd !== "object" || Object.keys(cmd).length === 0) return;
    if (activeTabId == null) return;

    try {
        if (cmd.getQueue === true) {
            chrome.tabs.sendMessage(activeTabId, { type: "requestQueue" }, (resp) => {
                if (!chrome.runtime.lastError && resp && Array.isArray(resp.items)) {
                    pushQueueToBridge(resp.items);
                }
            });
        }
        const rest = Object.assign({}, cmd);
        delete rest.getQueue;
        if (Object.keys(rest).length > 0) {
            chrome.tabs.sendMessage(activeTabId, { type: "cmd", cmd: rest }, () => {
                void chrome.runtime.lastError;
            });
        }
    } catch (_) {}
}

async function syncImmediate() {
    if (activeTabId == null) return;
    const now = Date.now();
    if (now - lastPushUtc < 150) return;
    lastPushUtc = now;
    try {
        const artParam = latestState.art ? `&art=${encodeURIComponent(latestState.art)}` : "";
        const url =
            `${BASE_URL}/sync?src=${SRC}` +
            `&v=${latestState.v.toFixed(3)}` +
            `&m=${latestState.m ? 1 : 0}` +
            `&sh=${latestState.sh ? 1 : 0}` +
            `&cansh=${latestState.canSh ? 1 : 0}` +
            `&canq=${latestState.canQ ? 1 : 0}${artParam}&now=1`;
        const res = await fetch(url, { cache: "no-store" });
        if (res.ok) {
            const cmd = await res.json();
            await handleBridgeCommand(cmd);
        }
    } catch (_) {}
}

async function pollLoop() {
    if (pollRunning) return;
    pollRunning = true;
    while (true) {
        if (activeTabId == null) {
            await new Promise((r) => setTimeout(r, 1500));
            continue;
        }
        try {
            const artParam = latestState.art ? `&art=${encodeURIComponent(latestState.art)}` : "";
            const url =
                `${BASE_URL}/wait?src=${SRC}` +
                `&v=${latestState.v.toFixed(3)}` +
                `&m=${latestState.m ? 1 : 0}` +
                `&sh=${latestState.sh ? 1 : 0}` +
                `&cansh=${latestState.canSh ? 1 : 0}` +
                `&canq=${latestState.canQ ? 1 : 0}${artParam}`;
            const res = await fetch(url, { cache: "no-store" });
            if (res.ok) {
                const cmd = await res.json();
                await handleBridgeCommand(cmd);
            } else {
                await new Promise((r) => setTimeout(r, 1500));
            }
        } catch (_) {
            await new Promise((r) => setTimeout(r, 2000));
        }
    }
}

chrome.runtime.onMessage.addListener((msg, sender) => {
    const tabId = sender && sender.tab ? sender.tab.id : null;
    if (!msg || tabId == null) return false;

    if (msg.type === "state" && msg.state) {
        const st = msg.state;
        // Prefer actively playing tab; otherwise keep current active tab
        if (st.playing || activeTabId == null || activeTabId === tabId) {
            activeTabId = tabId;
            latestState = st;
            syncImmediate();
            pollLoop();
        }
    } else if (msg.type === "queue" && Array.isArray(msg.items)) {
        if (activeTabId == null || activeTabId === tabId) {
            pushQueueToBridge(msg.items);
        }
    }
    return false;
});

chrome.tabs.onRemoved.addListener((tabId) => {
    if (activeTabId === tabId) {
        activeTabId = null;
    }
});

function injectIntoExistingTabs() {
    if (!chrome.scripting || typeof chrome.scripting.executeScript !== "function") return;
    chrome.tabs.query({ url: ["http://*/*", "https://*/*"] }, (tabs) => {
        if (chrome.runtime.lastError || !Array.isArray(tabs)) return;
        for (const tab of tabs) {
            if (!tab || tab.id == null || tab.discarded) continue;
            try {
                const p = chrome.scripting.executeScript({
                    target: { tabId: tab.id },
                    files: ["content.js"]
                });
                if (p && typeof p.catch === "function") {
                    p.catch(() => {});
                }
            } catch (_) {}
        }
    });
}

chrome.runtime.onInstalled.addListener(() => {
    injectIntoExistingTabs();
});

pollLoop();
