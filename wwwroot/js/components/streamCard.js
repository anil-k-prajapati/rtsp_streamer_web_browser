// Anil Prajapati - 2026-04-15
export function createStreamCard(streamId) {
    const column = document.createElement("div");
    column.className = "col-12 col-sm-6 col-lg-4 col-xl-3";
    column.dataset.streamId = streamId;

    column.innerHTML = `
        <article class="stream-card h-100">
            <div class="card-body d-flex flex-column gap-2">
                <div class="d-flex justify-content-between align-items-start gap-2 card-topline">
                    <div class="stream-heading">
                        <div class="stream-kicker">Live source</div>
                        <h2 class="stream-title mb-1">Demo Stream ${streamId.slice(0, 8)}</h2>
                        <div class="stream-meta">ID ${streamId.slice(0, 12)}...</div>
                    </div>
                    <span class="badge stream-badge status-idle" data-role="status-badge">Idle</span>
                </div>

                <label class="form-label mb-0 stream-label">
                    <span class="small text-secondary">RTSP URL</span>
                    <input data-role="rtsp-input" class="form-control mt-2 stream-input" type="text" placeholder="rtsp://username:password@device/stream" />
                </label>

                <div class="video-shell" data-role="video-shell">
                    <div class="video-toolbar">
                        <button data-role="play-btn" type="button" class="btn btn-primary btn-sm stream-btn">Play</button>
                        <button data-role="stop-btn" type="button" class="btn btn-outline-warning btn-sm stream-btn">Stop</button>
                        <button data-role="snapshot-btn" type="button" class="btn btn-outline-light btn-sm stream-btn" title="Snapshot">SS</button>
                        <button data-role="record-btn" type="button" class="btn btn-outline-danger btn-sm stream-btn" title="Start or stop recording">REC</button>
                        <button data-role="download-btn" type="button" class="btn btn-outline-success btn-sm stream-btn" title="Download recording">DL</button>
                        <button data-role="remove-btn" type="button" class="btn btn-outline-light btn-sm stream-btn">Remove</button>
                    </div>
                    <video data-role="video" controls muted playsinline></video>
                    <div class="video-overlay" data-role="video-overlay">Waiting for stream</div>
                </div>

                <div class="stream-message small text-secondary" data-role="message">Ready for live playback.</div>
            </div>
        </article>
    `;

    return {
        root: column,
        streamId,
        input: column.querySelector('[data-role="rtsp-input"]'),
        playButton: column.querySelector('[data-role="play-btn"]'),
        stopButton: column.querySelector('[data-role="stop-btn"]'),
        snapshotButton: column.querySelector('[data-role="snapshot-btn"]'),
        recordButton: column.querySelector('[data-role="record-btn"]'),
        downloadButton: column.querySelector('[data-role="download-btn"]'),
        removeButton: column.querySelector('[data-role="remove-btn"]'),
        video: column.querySelector('[data-role="video"]'),
        videoShell: column.querySelector('[data-role="video-shell"]'),
        overlay: column.querySelector('[data-role="video-overlay"]'),
        badge: column.querySelector('[data-role="status-badge"]'),
        message: column.querySelector('[data-role="message"]')
    };
}
