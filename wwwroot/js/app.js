// Anil Prajapati - 2026-04-15
import Hls from "https://cdn.jsdelivr.net/npm/hls.js@1.5.17/+esm";
import { createStreamCard } from "./components/streamCard.js";

const addStreamButton = document.getElementById("add-stream-btn");
const streamGrid = document.getElementById("stream-grid");
const socketStatusBadge = document.getElementById("socket-status");
const emptyStateTemplate = document.getElementById("empty-state-template");

const cards = new Map();
let socket;
let reconnectTimer;
const debugPrefix = "[RtspStreamer]";

connectSocket();
renderEmptyState();
debug("App initialized");

addStreamButton.addEventListener("click", () => {
    const streamId = crypto.randomUUID();
    const card = createStreamCard(streamId);
    debug("Created stream card", { streamId });

    card.playButton.addEventListener("click", () => startStream(card));
    card.stopButton.addEventListener("click", () => stopStream(card));
    card.snapshotButton.addEventListener("click", () => takeSnapshot(card));
    card.recordButton.addEventListener("click", () => toggleRecording(card));
    card.downloadButton.addEventListener("click", () => downloadRecording(card));
    card.removeButton.addEventListener("click", () => removeStream(card));
    card.video.addEventListener("error", () => {
        const mediaError = card.video.error;
        const detail = mediaError ? `Media error code ${mediaError.code}` : "Unknown media playback error.";
        error("HTML5 video error", { streamId: card.streamId, detail, mediaError });
        applyStatus(card, "Error", detail);
    });
    card.video.addEventListener("loadedmetadata", () => {
        debug("Video metadata loaded", { streamId: card.streamId, currentSrc: card.video.currentSrc });
        applyStatus(card, "Playing", "Stream metadata loaded.");
    });
    card.video.addEventListener("playing", () => {
        debug("Video element entered playing state", { streamId: card.streamId, currentSrc: card.video.currentSrc });
    });
    card.video.addEventListener("stalled", () => {
        warn("Video element stalled", { streamId: card.streamId });
    });
    card.video.addEventListener("waiting", () => {
        debug("Video element waiting for more data", { streamId: card.streamId });
    });

    cards.set(streamId, {
        ...card,
        hls: null,
        playlistPath: null,
        playlistPollHandle: null,
        mediaRecorder: null,
        recordedChunks: [],
        recordingUrl: null,
        recordingMimeType: null
    });

    streamGrid.appendChild(card.root);
    renderEmptyState();
});

window.addEventListener("beforeunload", () => {
    if (socket && socket.readyState === WebSocket.OPEN) {
        socket.close();
    }
});

function connectSocket() {
    const scheme = window.location.protocol === "https:" ? "wss" : "ws";
    const wsUrl = `${scheme}://${window.location.host}/ws`;
    debug("Opening WebSocket", { wsUrl });
    socket = new WebSocket(wsUrl);

    updateSocketStatus("Connecting", "text-bg-secondary");

    socket.addEventListener("open", () => {
        debug("WebSocket connected");
        updateSocketStatus("Connected", "text-bg-success");
    });

    socket.addEventListener("message", (event) => {
        const payload = JSON.parse(event.data);
        debug("WebSocket message received", payload);
        const card = cards.get(payload.streamId);

        if (!card) {
            warn("Received message for unknown stream card", payload);
            return;
        }

        applyStatus(card, payload.status ?? "Idle", payload.message ?? "");

        if ((payload.status === "Connecting" || payload.status === "Playing") && payload.hlsPath) {
            card.playlistPath = payload.hlsPath;
            ensurePlayback(card, payload.hlsPath);
        }

        if (payload.status === "Stopped" || payload.status === "Error") {
            detachHls(card);
        }
    });

    socket.addEventListener("close", () => {
        warn("WebSocket closed");
        updateSocketStatus("Disconnected", "text-bg-danger");

        for (const card of cards.values()) {
            detachHls(card);
            applyStatus(card, "Stopped", "Connection to the server was closed.");
        }

        window.clearTimeout(reconnectTimer);
        reconnectTimer = window.setTimeout(connectSocket, 2000);
    });

    socket.addEventListener("error", () => {
        error("WebSocket error");
        updateSocketStatus("Socket Error", "text-bg-danger");
    });
}

function startStream(card) {
    const rtspUrl = card.input.value.trim();
    debug("Start requested", { streamId: card.streamId, rtspUrl });

    if (!rtspUrl) {
        warn("Start blocked because RTSP URL is empty", { streamId: card.streamId });
        applyStatus(card, "Error", "Enter an rtsp:// URL before starting.");
        return;
    }

    if (!isSocketOpen()) {
        warn("Start blocked because WebSocket is not open", { streamId: card.streamId });
        applyStatus(card, "Error", "WebSocket is not connected yet.");
        return;
    }

    detachHls(card);
    applyStatus(card, "Connecting", "Requesting stream startup...");
    socket.send(JSON.stringify({
        action: "start",
        streamId: card.streamId,
        rtspUrl
    }));
}

function stopStream(card) {
    debug("Stop requested", { streamId: card.streamId });
    if (!isSocketOpen()) {
        detachHls(card);
        applyStatus(card, "Stopped", "Socket is offline. Local playback stopped.");
        return;
    }

    socket.send(JSON.stringify({
        action: "stop",
        streamId: card.streamId
    }));
}

function removeStream(card) {
    debug("Remove requested", { streamId: card.streamId });
    stopRecording(card, { keepRecording: false });
    stopStream(card);
    detachHls(card);
    cards.delete(card.streamId);
    card.root.remove();
    renderEmptyState();
}

function attachHls(card, hlsPath) {
    if (card.hls && card.video.currentSrc?.includes(hlsPath)) {
        debug("Skipping HLS attach because source is already active", { streamId: card.streamId, hlsPath });
        return;
    }

    debug("Attaching HLS playback", { streamId: card.streamId, hlsPath });
    detachHls(card);

    card.videoShell.classList.add("is-playing");
    card.overlay.textContent = "Live";

    if (Hls.isSupported()) {
        debug("Using hls.js playback path", { streamId: card.streamId, hlsPath });
        const hls = new Hls({
            lowLatencyMode: true,
            backBufferLength: 30
        });

        hls.on(Hls.Events.MEDIA_ATTACHING, () => {
            debug("hls.js media attaching", { streamId: card.streamId });
        });
        hls.on(Hls.Events.MEDIA_ATTACHED, () => {
            debug("hls.js media attached", { streamId: card.streamId });
        });
        hls.on(Hls.Events.MANIFEST_LOADING, (_, data) => {
            debug("hls.js manifest loading", { streamId: card.streamId, url: data?.url });
        });
        hls.on(Hls.Events.MANIFEST_LOADED, (_, data) => {
            debug("hls.js manifest loaded", { streamId: card.streamId, levels: data?.levels?.length ?? 0 });
        });
        hls.loadSource(hlsPath);
        hls.attachMedia(card.video);
        hls.on(Hls.Events.MANIFEST_PARSED, () => {
            debug("hls.js manifest parsed", { streamId: card.streamId });
            card.video.play().catch((playError) => {
                error("hls.js video.play() failed", { streamId: card.streamId, playError });
            });
        });
        hls.on(Hls.Events.ERROR, (_, data) => {
            error("hls.js error", { streamId: card.streamId, data });
            if (data.fatal) {
                applyStatus(card, "Error", `HLS playback error: ${data.type}`);
                detachHls(card);
            }
        });

        card.hls = hls;
        return;
    }

    if (card.video.canPlayType("application/vnd.apple.mpegurl")) {
        debug("Using native HLS playback fallback", { streamId: card.streamId, hlsPath });
        card.video.src = hlsPath;
        card.video.play().catch((playError) => {
            error("Native video.play() failed", { streamId: card.streamId, hlsPath, playError });
        });
        return;
    }

    error("Browser does not support HLS playback", { streamId: card.streamId });
    applyStatus(card, "Error", "This browser does not support HLS playback.");
}

function detachHls(card) {
    debug("Detaching playback", { streamId: card.streamId });
    stopRecording(card, { keepRecording: true });

    if (card.playlistPollHandle) {
        window.clearTimeout(card.playlistPollHandle);
        card.playlistPollHandle = null;
    }

    if (card.hls) {
        card.hls.destroy();
        card.hls = null;
    }

    card.video.pause();
    card.video.removeAttribute("src");
    card.video.load();
    card.videoShell.classList.remove("is-playing");
    card.overlay.textContent = "Waiting for stream";
    card.playlistPath = null;
}

function applyStatus(card, status, message) {
    debug("Updating stream card status", { streamId: card.streamId, status, message });
    const normalized = (status || "Idle").toLowerCase();
    card.badge.className = `badge status-${normalized}`;
    card.badge.textContent = status;
    card.message.textContent = message || "No status message.";

    if (normalized !== "playing") {
        card.videoShell.classList.remove("is-playing");
    }
}

function renderEmptyState() {
    streamGrid.querySelectorAll("[data-empty-state='true']").forEach((node) => node.remove());

    if (cards.size > 0) {
        return;
    }

    const fragment = emptyStateTemplate.content.cloneNode(true);
    const wrapper = fragment.firstElementChild;
    wrapper.dataset.emptyState = "true";
    streamGrid.appendChild(fragment);
}

function updateSocketStatus(label, badgeClass) {
    socketStatusBadge.className = `badge ${badgeClass}`;
    socketStatusBadge.textContent = `Socket: ${label}`;
}

function isSocketOpen() {
    return socket && socket.readyState === WebSocket.OPEN;
}

function takeSnapshot(card) {
    debug("Snapshot requested", { streamId: card.streamId });

    if (!card.video.videoWidth || !card.video.videoHeight) {
        warn("Snapshot blocked because video frame is not ready", { streamId: card.streamId });
        applyStatus(card, "Error", "Snapshot is available after the video starts.");
        return;
    }

    const canvas = document.createElement("canvas");
    canvas.width = card.video.videoWidth;
    canvas.height = card.video.videoHeight;

    const context = canvas.getContext("2d");
    context.drawImage(card.video, 0, 0, canvas.width, canvas.height);

    canvas.toBlob((blob) => {
        if (!blob) {
            applyStatus(card, "Error", "Unable to create snapshot.");
            return;
        }

        const snapshotUrl = URL.createObjectURL(blob);
        triggerDownload(snapshotUrl, `snapshot-${card.streamId}-${timestampLabel()}.png`);
        window.setTimeout(() => URL.revokeObjectURL(snapshotUrl), 1000);
        applyStatus(card, "Playing", "Snapshot downloaded.");
    }, "image/png");
}

function toggleRecording(card) {
    if (card.mediaRecorder && card.mediaRecorder.state === "recording") {
        stopRecording(card, { keepRecording: true });
        applyStatus(card, "Playing", "Recording stopped. Download is ready.");
        return;
    }

    startRecording(card);
}

function startRecording(card) {
    debug("Recording requested", { streamId: card.streamId });

    if (typeof card.video.captureStream !== "function") {
        applyStatus(card, "Error", "This browser does not support in-browser recording.");
        return;
    }

    if (!card.video.currentSrc) {
        applyStatus(card, "Error", "Recording is available after playback starts.");
        return;
    }

    const stream = card.video.captureStream();
    const mimeType = pickRecordingMimeType();

    if (!mimeType) {
        applyStatus(card, "Error", "No supported recording format was found in this browser.");
        return;
    }

    releaseRecording(card);
    card.recordedChunks = [];

    try {
        const recorder = new MediaRecorder(stream, { mimeType });
        recorder.addEventListener("dataavailable", (event) => {
            if (event.data && event.data.size > 0) {
                card.recordedChunks.push(event.data);
            }
        });
        recorder.addEventListener("stop", () => {
            if (card.recordedChunks.length > 0) {
                const blob = new Blob(card.recordedChunks, { type: card.recordingMimeType ?? mimeType });
                card.recordingUrl = URL.createObjectURL(blob);
                debug("Recording blob ready", { streamId: card.streamId, size: blob.size });
            }

            card.recordButton.classList.remove("is-recording");
            card.recordButton.textContent = "REC";
        });

        card.mediaRecorder = recorder;
        card.recordingMimeType = mimeType;
        recorder.start(1000);

        card.recordButton.classList.add("is-recording");
        card.recordButton.textContent = "STOP";
        applyStatus(card, "Playing", "Recording in progress...");
    } catch (recordError) {
        error("Recording start failed", { streamId: card.streamId, recordError });
        applyStatus(card, "Error", "Unable to start recording.");
    }
}

function stopRecording(card, options = { keepRecording: true }) {
    if (card.mediaRecorder && card.mediaRecorder.state !== "inactive") {
        debug("Stopping recording", { streamId: card.streamId });
        card.mediaRecorder.stop();
    }

    if (!options.keepRecording) {
        releaseRecording(card);
    }
}

function downloadRecording(card) {
    debug("Recording download requested", { streamId: card.streamId });

    if (!card.recordingUrl) {
        applyStatus(card, "Error", "No recording is available yet.");
        return;
    }

    const extension = card.recordingMimeType?.includes("mp4") ? "mp4" : "webm";
    triggerDownload(card.recordingUrl, `recording-${card.streamId}-${timestampLabel()}.${extension}`);
    applyStatus(card, "Playing", "Recording download started.");
}

async function ensurePlayback(card, hlsPath) {
    if (card.hls || card.playlistPollHandle) {
        debug("Skipping playback probe because playback is already active or scheduled", { streamId: card.streamId, hlsPath });
        return;
    }

    try {
        debug("Probing playlist URL", { streamId: card.streamId, hlsPath });
        const response = await fetch(`${hlsPath}?t=${Date.now()}`, {
            cache: "no-store"
        });

        if (!response.ok) {
            throw new Error(`Playlist probe returned ${response.status}`);
        }

        debug("Playlist probe succeeded", {
            streamId: card.streamId,
            hlsPath,
            status: response.status,
            contentType: response.headers.get("content-type")
        });
        attachHls(card, hlsPath);
    } catch (probeError) {
        warn("Playlist probe failed, scheduling retry", { streamId: card.streamId, hlsPath, probeError });
        card.playlistPollHandle = window.setTimeout(() => {
            card.playlistPollHandle = null;

            if (card.playlistPath === hlsPath) {
                ensurePlayback(card, hlsPath);
            }
        }, 1000);
    }
}

function debug(message, data) {
    if (data !== undefined) {
        console.log(debugPrefix, message, data);
        return;
    }

    console.log(debugPrefix, message);
}

function warn(message, data) {
    if (data !== undefined) {
        console.warn(debugPrefix, message, data);
        return;
    }

    console.warn(debugPrefix, message);
}

function error(message, data) {
    if (data !== undefined) {
        console.error(debugPrefix, message, data);
        return;
    }

    console.error(debugPrefix, message);
}

function triggerDownload(url, fileName) {
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
}

function timestampLabel() {
    const now = new Date();
    const pad = (value) => value.toString().padStart(2, "0");
    return `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}-${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
}

function pickRecordingMimeType() {
    const mimeTypes = [
        "video/webm;codecs=vp9,opus",
        "video/webm;codecs=vp8,opus",
        "video/webm",
        "video/mp4"
    ];

    return mimeTypes.find((mimeType) => MediaRecorder.isTypeSupported(mimeType)) ?? null;
}

function releaseRecording(card) {
    if (card.recordingUrl) {
        URL.revokeObjectURL(card.recordingUrl);
    }

    card.recordingUrl = null;
    card.recordedChunks = [];
    card.recordingMimeType = null;
    card.mediaRecorder = null;
    card.recordButton.classList.remove("is-recording");
    card.recordButton.textContent = "REC";
}
