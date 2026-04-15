
# RTSP Streamer Web Browser

By Anil Prajapati — Open Source for the World (2026-04-15)


## Overview

RTSP Streamer Web Browser is a production-ready, open-source RTSP-to-HLS streaming engine for ASP.NET Core 8 MVC. It lets you play live RTSP camera feeds in any modern browser using HLS, with a premium dashboard UI, snapshot, and recording features. Anyone can integrate it into their own project or dashboard.

- ASP.NET Core 8 MVC
- WebSockets
- FFmpeg
- Bootstrap 5
- Vanilla JavaScript
- Hls.js

Users can add RTSP URLs in the browser. The server starts FFmpeg, converts the RTSP source to HLS, and serves the generated `.m3u8` playlist and `.ts` segments back to the browser.


## What This Project Does

Browsers cannot play `rtsp://` streams directly. This app solves that:

* FFmpeg reads the RTSP stream on the server
* FFmpeg converts it to browser-friendly HLS
* The browser plays the HLS playlist using `hls.js`

**Flow:**

`RTSP device → FFmpeg (server) → HLS files → browser player`


## Features

- Works with most RTSP cameras (Hikvision, NVR, IP Webcam, etc.)
- Converts RTSP to HLS for browser playback
- Modern dashboard UI (Bootstrap 5, compact stream cards, up to 4 per row)
- WebSocket-based control (start/stop streams)
- Snapshot, recording, and download controls in the player toolbar
- Easy to integrate into any ASP.NET Core or SPA project


## Camera Compatibility

Works with most RTSP cameras and NVRs, including Hikvision. Just provide a valid `rtsp://` URL. For Hikvision, typical URLs:

  rtsp://username:password@device-ip:554/Streaming/Channels/101
  rtsp://username:password@device-ip:554/Streaming/Channels/102

* `101` = main stream, `102` = sub-stream
* H.264 + AAC output is recommended for browser playback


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


## Integration Guide (For Any Developer)

Any developer can directly reuse this RTSP streamer in their own ASP.NET Core, MVC, Razor, SPA, or API-based project. Here’s how:


### Architecture

* Backend: [Services/StreamManagerService.cs](Services/StreamManagerService.cs) manages FFmpeg and streams
* WebSocket contract: [Models/WsMessage.cs](Models/WsMessage.cs)
* Static files: HLS output in `wwwroot/streams/`
* Frontend: [wwwroot/js/app.js](wwwroot/js/app.js) and [wwwroot/js/components/streamCard.js](wwwroot/js/components/streamCard.js)


### Backend Integration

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


### Frontend Integration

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


### WebSocket Message Contract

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


### Minimal Integration Example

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


### Use Cases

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


### Important Integration Rules

If another developer integrates this into their own code, they should keep these safety and lifecycle rules:

- validate that the incoming URL is a real `rtsp://` URL
- always build FFmpeg arguments using `ArgumentList`
- never shell-concatenate untrusted URLs
- always kill FFmpeg with `Kill(entireProcessTree: true)` when a stream ends
- always delete the per-stream HLS folder when cleaning up
- prefer `hls.js` on Chromium-based browsers
- treat runtime `.m3u8` and `.ts` output as transient generated assets


### Recording And Snapshot Notes

The current demo provides browser-side tools in the player toolbar:

- `SS` for snapshot
- `REC` to start or stop in-browser recording
- `DL` to download the last recording

These features currently operate on the rendered browser video element. If a developer wants true server-side NVR-grade recording, they should extend the backend to launch a separate FFmpeg recording output in parallel.


### Troubleshooting

If playback does not start:

- confirm the RTSP URL works in VLC
- check that FFmpeg starts in the server console
- verify `index.m3u8` appears under `wwwroot/streams/<streamId>/`
- open browser DevTools and inspect `[RtspStreamer]` logs
- check whether the app is using `hls.js`
- verify that the `.m3u8` URL returns `200`
- verify that the browser can fetch the `.ts` segments


---

## Author

This project is **by Anil Prajapati** and is open source for anyone, anywhere in the world, to use and extend. Contributions and feedback are welcome!
