# RTSP Streamer Demo

Created for Anil Prajapati on 2026-04-15.

## Overview

This project is a production-style RTSP-to-HLS demo built with:

- ASP.NET Core 8 MVC
- WebSockets
- FFmpeg
- Bootstrap 5
- Vanilla JavaScript
- Hls.js

Users can add RTSP URLs in the browser. The server starts FFmpeg, converts the RTSP source to HLS, and serves the generated `.m3u8` playlist and `.ts` segments back to the browser.

## What This Project Does

The app solves a common browser limitation:

- browsers do not directly play `rtsp://` URLs
- FFmpeg reads the RTSP stream on the server
- FFmpeg converts the RTSP stream to browser-friendly HLS
- the browser plays the HLS playlist using `hls.js`

In short:

`RTSP device -> FFmpeg on server -> HLS files -> browser player`

## Current Status

- Working with the mobile IP Webcam RTSP source you tested
- Browser playback now prefers `hls.js` before native HLS
- Runtime HLS assets under `wwwroot/streams` are excluded from build packaging
- FFmpeg is configured from `appsettings.json`
- Snapshot, recording, and clip download controls are available in the player toolbar

## Hikvision / Hikvision NVR Compatibility

This should generally work with Hikvision cameras and Hikvision NVR RTSP streams if:

- the device exposes a valid `rtsp://` URL
- the device is reachable from the machine running this app
- the credentials, channel, and stream path are correct
- FFmpeg can open the RTSP stream successfully

Typical Hikvision-style RTSP URLs often look like these:

```text
rtsp://username:password@device-ip:554/Streaming/Channels/101
rtsp://username:password@device-ip:554/Streaming/Channels/102
```

Common notes:

- `101` is often the main stream
- `102` is often the sub-stream
- NVR channel paths vary by device model and NVR configuration
- some Hikvision devices default to H.265, while browser playback is usually easier when the final HLS output is H.264 + AAC

## Project Structure

```text
RtspStreamer/
├── Program.cs
├── Controllers/
│   └── HomeController.cs
├── Models/
│   └── WsMessage.cs
├── Services/
│   └── StreamManagerService.cs
├── Views/
│   ├── _ViewStart.cshtml
│   ├── Shared/_Layout.cshtml
│   └── Home/Index.cshtml
├── wwwroot/
│   ├── css/style.css
│   ├── js/app.js
│   ├── js/components/streamCard.js
│   ├── ffmpeg/ffmpeg.exe
│   └── streams/
└── README.md
```

## Configuration

FFmpeg is configured in:

- [appsettings.json](appsettings.json)
- [appsettings.Development.json](appsettings.Development.json)

Current demo setting:

```json
"Streaming": {
  "FFmpegPath": "wwwroot\\ffmpeg\\ffmpeg.exe"
}
```

## Run

```powershell
dotnet restore
dotnet build
dotnet run
```

Then open the local URL shown in the terminal, add a stream card, paste an RTSP URL, and click `Play`.

## Demo Flow

1. Open the web app.
2. Click `Add Stream`.
3. Paste an RTSP URL.
4. Click `Play`.
5. The browser sends a WebSocket `start` message.
6. The server starts FFmpeg.
7. FFmpeg creates `index.m3u8` and `.ts` segments in `wwwroot/streams/<streamId>/`.
8. The browser probes the playlist URL.
9. `hls.js` attaches the HLS playlist to the video element.
10. Playback begins in the browser.

## How To Integrate This In Another Developer's Code

This section explains how any developer can directly reuse this RTSP streamer in another ASP.NET Core, MVC, Razor, SPA, or API-based project.

## Integration Architecture

To integrate this streamer into another codebase, you need these building blocks:

1. A backend service that receives stream start and stop requests.
2. An FFmpeg process manager that converts RTSP to HLS.
3. A static file location where HLS playlists and segments are served.
4. A browser-side player that listens for stream state updates.
5. A WebSocket or equivalent real-time channel between browser and server.

This project already contains those parts in reusable form:

- server lifecycle management: [Services/StreamManagerService.cs](Services/StreamManagerService.cs)
- WebSocket message contract: [Models/WsMessage.cs](Models/WsMessage.cs)
- app startup and static file configuration: [Program.cs](Program.cs)
- browser player logic: [wwwroot/js/app.js](wwwroot/js/app.js)

## Backend Integration Guide

If a developer wants to use this RTSP streaming engine in their own ASP.NET Core project, the easiest path is:

1. Copy [Services/StreamManagerService.cs](Services/StreamManagerService.cs) into their project.
2. Copy [Models/WsMessage.cs](Models/WsMessage.cs) into their project.
3. Register the service in DI:

```csharp
builder.Services.AddSingleton<StreamManagerService>();
```

4. Enable static files and WebSockets in the app pipeline:

```csharp
app.UseStaticFiles();
app.UseWebSockets();
```

5. Map a WebSocket endpoint:

```csharp
app.Map("/ws", async context =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
    var streamManager = context.RequestServices.GetRequiredService<StreamManagerService>();
    await streamManager.HandleWebSocketAsync(context, webSocket);
});
```

6. Make sure a writable HLS output folder exists under web root, or update the service to point elsewhere.
7. Configure FFmpeg path in app configuration.

## Frontend Integration Guide

A developer can integrate the browser player into any frontend stack, not only Razor views.

The minimum frontend requirements are:

- a way to create a `streamId`
- a WebSocket connection to `/ws`
- a `<video>` element
- a handler for WebSocket server messages
- `hls.js` to play the generated `.m3u8`

The frontend flow is:

1. Create a unique `streamId`
2. Send:

```json
{
  "action": "start",
  "streamId": "your-guid",
  "rtspUrl": "rtsp://device/path"
}
```

3. Wait for server messages.
4. When the message contains `hlsPath`, probe that URL.
5. Attach the HLS source to `hls.js`.
6. On stop, destroy the `hls.js` instance and notify the server.

## WebSocket Message Contract

Client to server:

```json
{
  "action": "start",
  "streamId": "68e81cc9-049e-4326-a5a5-e04ad26318a1",
  "rtspUrl": "rtsp://192.168.31.150:8080/h264_ulaw.sdp"
}
```

```json
{
  "action": "stop",
  "streamId": "68e81cc9-049e-4326-a5a5-e04ad26318a1"
}
```

Server to client examples:

```json
{
  "streamId": "68e81cc9-049e-4326-a5a5-e04ad26318a1",
  "status": "Connecting",
  "message": "Starting stream...",
  "hlsPath": "/streams/68e81cc9-049e-4326-a5a5-e04ad26318a1/index.m3u8"
}
```

```json
{
  "streamId": "68e81cc9-049e-4326-a5a5-e04ad26318a1",
  "status": "Playing",
  "message": "Stream is live.",
  "hlsPath": "/streams/68e81cc9-049e-4326-a5a5-e04ad26318a1/index.m3u8"
}
```

```json
{
  "streamId": "68e81cc9-049e-4326-a5a5-e04ad26318a1",
  "status": "Error",
  "message": "Only valid rtsp:// URLs are allowed."
}
```

## Minimal Integration Example

Any developer can replicate the playback logic in plain JavaScript like this:

```javascript
import Hls from "https://cdn.jsdelivr.net/npm/hls.js@1.5.17/+esm";

const video = document.querySelector("video");
const streamId = crypto.randomUUID();
const ws = new WebSocket(`ws://${window.location.host}/ws`);

ws.addEventListener("open", () => {
  ws.send(JSON.stringify({
    action: "start",
    streamId,
    rtspUrl: "rtsp://username:password@device/path"
  }));
});

ws.addEventListener("message", async (event) => {
  const payload = JSON.parse(event.data);
  if (payload.streamId !== streamId || !payload.hlsPath) {
    return;
  }

  const response = await fetch(payload.hlsPath, { cache: "no-store" });
  if (!response.ok) {
    return;
  }

  if (Hls.isSupported()) {
    const hls = new Hls();
    hls.loadSource(payload.hlsPath);
    hls.attachMedia(video);
  } else {
    video.src = payload.hlsPath;
  }
});
```

## Reusing The Stream Service In Business Apps

This streamer can be embedded into:

- CCTV dashboards
- NVR viewer portals
- smart home control panels
- industrial camera monitoring UIs
- warehouse monitoring systems
- school or office surveillance dashboards
- custom admin panels that need live preview cards

A developer does not need to keep the current UI. They can:

- keep only [StreamManagerService.cs](Services/StreamManagerService.cs)
- expose a REST endpoint instead of a Razor page
- render the player in React, Vue, Angular, Blazor, or plain HTML
- replace Bootstrap with their own design system

## Important Integration Rules

If another developer integrates this into their own code, they should keep these safety and lifecycle rules:

- validate that the incoming URL is a real `rtsp://` URL
- always build FFmpeg arguments using `ArgumentList`
- never shell-concatenate untrusted URLs
- always kill FFmpeg with `Kill(entireProcessTree: true)` when a stream ends
- always delete the per-stream HLS folder when cleaning up
- prefer `hls.js` on Chromium-based browsers
- treat runtime `.m3u8` and `.ts` output as transient generated assets

## Recording And Snapshot Notes

The current demo provides browser-side tools in the player toolbar:

- `SS` for snapshot
- `REC` to start or stop in-browser recording
- `DL` to download the last recording

These features currently operate on the rendered browser video element. If a developer wants true server-side NVR-grade recording, they should extend the backend to launch a separate FFmpeg recording output in parallel.

## Troubleshooting

If playback does not start:

- confirm the RTSP URL works in VLC
- check that FFmpeg starts in the server console
- verify `index.m3u8` appears under `wwwroot/streams/<streamId>/`
- open browser DevTools and inspect `[RtspStreamer]` logs
- check whether the app is using `hls.js`
- verify that the `.m3u8` URL returns `200`
- verify that the browser can fetch the `.ts` segments

## Suggested Next Extension For Developers

If another developer wants to productionize this further, the next useful additions would be:

- authenticated stream ownership
- persistent recording on the server
- REST APIs for stream creation and listing
- database-backed stream metadata
- thumbnail history
- stream health monitoring
- retry policies for unstable cameras
- optional H.265 to H.264 fallback rules per device vendor

## Author

Anil Prajapati
