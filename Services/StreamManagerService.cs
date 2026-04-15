// Anil Prajapati - 2026-04-15
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using RtspStreamer.Models;

namespace RtspStreamer.Services;

public sealed class StreamManagerService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ConcurrentDictionary<string, Process> _processes = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _streamCancellationSources = new();
    private readonly ConcurrentDictionary<string, HashSet<string>> _connectionStreams = new();
    private readonly ConcurrentDictionary<string, string> _streamOwners = new();
    private readonly ConcurrentDictionary<string, ConnectionState> _connections = new();
    private readonly ILogger<StreamManagerService> _logger;
    private readonly string _ffmpegPath;
    private readonly string _streamsRoot;

    public StreamManagerService(ILogger<StreamManagerService> logger, IWebHostEnvironment environment, IConfiguration configuration)
    {
        _logger = logger;
        _streamsRoot = Path.Combine(environment.WebRootPath, "streams");
        var configuredFfmpegPath = configuration["Streaming:FFmpegPath"]?.Trim()
            ?? throw new InvalidOperationException("Streaming:FFmpegPath is not configured.");

        _ffmpegPath = Path.IsPathRooted(configuredFfmpegPath)
            ? configuredFfmpegPath
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuredFfmpegPath));

        if (!File.Exists(_ffmpegPath))
        {
            throw new FileNotFoundException("The configured FFmpeg executable was not found.", _ffmpegPath);
        }
    }

    public async Task HandleWebSocketAsync(HttpContext context, WebSocket socket)
    {
        var connectionId = Guid.NewGuid().ToString();
        _connections[connectionId] = new ConnectionState(socket);
        _connectionStreams[connectionId] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        _logger.LogInformation("WebSocket connected: {ConnectionId}", connectionId);

        try
        {
            while (socket.State == WebSocketState.Open && !context.RequestAborted.IsCancellationRequested)
            {
                var message = await ReceiveMessageAsync(socket, context.RequestAborted);
                if (message is null)
                {
                    break;
                }

                _logger.LogInformation(
                    "Received WebSocket message for connection {ConnectionId}: action={Action}, streamId={StreamId}",
                    connectionId,
                    message.Action,
                    message.StreamId);

                await HandleMessageAsync(connectionId, message, CancellationToken.None);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("WebSocket receive cancelled: {ConnectionId}", connectionId);
        }
        catch (WebSocketException ex)
        {
            _logger.LogWarning(ex, "WebSocket error for connection {ConnectionId}", connectionId);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Invalid JSON payload for connection {ConnectionId}", connectionId);
            await SendMessageAsync(connectionId, new WsMessage
            {
                Status = "Error",
                Message = "Invalid WebSocket payload."
            }, CancellationToken.None);
        }
        finally
        {
            await CleanupConnectionAsync(connectionId);
            _logger.LogInformation("WebSocket disconnected: {ConnectionId}", connectionId);
        }
    }

    private async Task HandleMessageAsync(string connectionId, WsMessage message, CancellationToken cancellationToken)
    {
        var action = message.Action?.Trim().ToLowerInvariant();

        _logger.LogInformation(
            "Handling action {Action} for connection {ConnectionId} and stream {StreamId}",
            action,
            connectionId,
            message.StreamId);

        switch (action)
        {
            case "start":
                await StartStreamAsync(connectionId, message, cancellationToken);
                break;
            case "stop":
                await StopOwnedStreamAsync(connectionId, message.StreamId, notifyClient: true, "Stopped", "Stream stopped.");
                break;
            default:
                await SendMessageAsync(connectionId, new WsMessage
                {
                    StreamId = message.StreamId,
                    Status = "Error",
                    Message = "Unsupported action."
                }, cancellationToken);
                break;
        }
    }

    private async Task StartStreamAsync(string connectionId, WsMessage message, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(message.StreamId, out var parsedStreamId))
        {
            await SendMessageAsync(connectionId, new WsMessage
            {
                StreamId = message.StreamId,
                Status = "Error",
                Message = "A valid stream identifier is required."
            }, cancellationToken);
            return;
        }

        var streamId = parsedStreamId.ToString();

        if (!TryValidateRtspUrl(message.RtspUrl, out var rtspUri))
        {
            await SendMessageAsync(connectionId, new WsMessage
            {
                StreamId = streamId,
                Status = "Error",
                Message = "Only valid rtsp:// URLs are allowed."
            }, cancellationToken);
            return;
        }

        if (_processes.ContainsKey(streamId))
        {
            await StopOwnedStreamAsync(connectionId, streamId, notifyClient: true, "Stopped", "Existing stream instance replaced.");
        }

        var streamDirectory = Path.Combine(_streamsRoot, streamId);
        var playlistPath = Path.Combine(streamDirectory, "index.m3u8");
        var segmentPattern = Path.Combine(streamDirectory, "segment_%03d.ts");
        var hlsPath = $"/streams/{streamId}/index.m3u8";

        _logger.LogInformation(
            "Starting stream {StreamId} for connection {ConnectionId} using RTSP URL {RtspUrl}",
            streamId,
            connectionId,
            rtspUri);

        RecreateDirectory(streamDirectory);

        var startInfo = new ProcessStartInfo(_ffmpegPath)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("-rtsp_transport");
        startInfo.ArgumentList.Add("tcp");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(rtspUri.AbsoluteUri);
        startInfo.ArgumentList.Add("-c:v");
        startInfo.ArgumentList.Add("libx264");
        startInfo.ArgumentList.Add("-preset");
        startInfo.ArgumentList.Add("ultrafast");
        startInfo.ArgumentList.Add("-tune");
        startInfo.ArgumentList.Add("zerolatency");
        startInfo.ArgumentList.Add("-pix_fmt");
        startInfo.ArgumentList.Add("yuv420p");
        startInfo.ArgumentList.Add("-g");
        startInfo.ArgumentList.Add("60");
        startInfo.ArgumentList.Add("-keyint_min");
        startInfo.ArgumentList.Add("60");
        startInfo.ArgumentList.Add("-sc_threshold");
        startInfo.ArgumentList.Add("0");
        startInfo.ArgumentList.Add("-force_key_frames");
        startInfo.ArgumentList.Add("expr:gte(t,n_forced*2)");
        startInfo.ArgumentList.Add("-c:a");
        startInfo.ArgumentList.Add("aac");
        startInfo.ArgumentList.Add("-ar");
        startInfo.ArgumentList.Add("44100");
        startInfo.ArgumentList.Add("-b:a");
        startInfo.ArgumentList.Add("128k");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("hls");
        startInfo.ArgumentList.Add("-hls_time");
        startInfo.ArgumentList.Add("2");
        startInfo.ArgumentList.Add("-hls_list_size");
        startInfo.ArgumentList.Add("3");
        startInfo.ArgumentList.Add("-hls_flags");
        startInfo.ArgumentList.Add("delete_segments+append_list+independent_segments");
        startInfo.ArgumentList.Add("-hls_segment_filename");
        startInfo.ArgumentList.Add(segmentPattern);
        startInfo.ArgumentList.Add(playlistPath);

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        var streamCancellationSource = new CancellationTokenSource();

        process.Exited += async (_, _) => await HandleProcessExitedAsync(streamId, process);

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("FFmpeg failed to start.");
            }

            _processes[streamId] = process;
            _streamCancellationSources[streamId] = streamCancellationSource;
            _streamOwners[streamId] = connectionId;
            TrackConnectionStream(connectionId, streamId);

            _ = PumpProcessLogsAsync(process.StandardError, streamId, "stderr", streamCancellationSource.Token);
            _ = PumpProcessLogsAsync(process.StandardOutput, streamId, "stdout", streamCancellationSource.Token);
            _ = MonitorPlaylistAsync(connectionId, streamId, playlistPath, process, streamCancellationSource.Token);

            _logger.LogInformation("Started FFmpeg for stream {StreamId} on connection {ConnectionId}", streamId, connectionId);

            await SendMessageAsync(connectionId, new WsMessage
            {
                StreamId = streamId,
                Status = "Connecting",
                Message = "Starting stream...",
                HlsPath = hlsPath
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start FFmpeg for stream {StreamId}", streamId);
            streamCancellationSource.Cancel();
            streamCancellationSource.Dispose();
            process.Dispose();
            DeleteStreamDirectory(streamId);

            await SendMessageAsync(connectionId, new WsMessage
            {
                StreamId = streamId,
                Status = "Error",
                Message = $"Unable to start FFmpeg: {ex.Message}"
            }, cancellationToken);
        }
    }

    private async Task HandleProcessExitedAsync(string streamId, Process process)
    {
        if (!_processes.TryGetValue(streamId, out var activeProcess) || !ReferenceEquals(activeProcess, process))
        {
            return;
        }

        var connectionId = _streamOwners.TryGetValue(streamId, out var owner) ? owner : null;
        var exitCode = process.ExitCode;

        _logger.LogInformation("FFmpeg exited for stream {StreamId} with exit code {ExitCode}", streamId, exitCode);

        if (connectionId is null)
        {
            return;
        }

        await StopStreamInternalAsync(
            streamId,
            connectionId,
            notifyClient: true,
            status: exitCode == 0 ? "Stopped" : "Error",
            message: exitCode == 0 ? "Stream ended." : $"FFmpeg exited unexpectedly with code {exitCode}.",
            CancellationToken.None);
    }

    private async Task MonitorPlaylistAsync(
        string connectionId,
        string streamId,
        string playlistPath,
        Process process,
        CancellationToken cancellationToken)
    {
        try
        {
            for (var attempt = 0; attempt < 60; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (process.HasExited)
                {
                    return;
                }

                if (File.Exists(playlistPath))
                {
                    _logger.LogInformation("Detected HLS playlist for stream {StreamId}", streamId);

                    await SendMessageAsync(connectionId, new WsMessage
                    {
                        StreamId = streamId,
                        Status = "Playing",
                        Message = "Stream is live.",
                        HlsPath = $"/streams/{streamId}/index.m3u8"
                    }, cancellationToken);
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            }

            _logger.LogWarning("Playlist was not created in time for stream {StreamId}", streamId);

            await StopStreamInternalAsync(
                streamId,
                connectionId,
                notifyClient: true,
                status: "Error",
                message: "Timed out waiting for the HLS playlist to be created.",
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Playlist monitoring cancelled for stream {StreamId}", streamId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Playlist monitoring failed for stream {StreamId}", streamId);
        }
    }

    private async Task StopOwnedStreamAsync(
        string connectionId,
        string? streamId,
        bool notifyClient,
        string status,
        string message)
    {
        if (!Guid.TryParse(streamId, out var parsedStreamId))
        {
            await SendMessageAsync(connectionId, new WsMessage
            {
                StreamId = streamId,
                Status = "Error",
                Message = "A valid stream identifier is required."
            }, CancellationToken.None);
            return;
        }

        var normalizedStreamId = parsedStreamId.ToString();

        if (_streamOwners.TryGetValue(normalizedStreamId, out var owner) &&
            !string.Equals(owner, connectionId, StringComparison.Ordinal))
        {
            await SendMessageAsync(connectionId, new WsMessage
            {
                StreamId = normalizedStreamId,
                Status = "Error",
                Message = "You do not own this stream."
            }, CancellationToken.None);
            return;
        }

        await StopStreamInternalAsync(normalizedStreamId, connectionId, notifyClient, status, message, CancellationToken.None);
    }

    private async Task StopStreamInternalAsync(
        string streamId,
        string connectionId,
        bool notifyClient,
        string status,
        string message,
        CancellationToken cancellationToken)
    {
        if (_processes.TryRemove(streamId, out var process))
        {
            try
            {
                if (_streamCancellationSources.TryRemove(streamId, out var cancellationSource))
                {
                    cancellationSource.Cancel();
                    cancellationSource.Dispose();
                }

                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(cancellationToken);
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error stopping FFmpeg for stream {StreamId}", streamId);
            }
            finally
            {
                process.Dispose();
            }
        }
        else if (_streamCancellationSources.TryRemove(streamId, out var cancellationSource))
        {
            cancellationSource.Cancel();
            cancellationSource.Dispose();
        }

        _streamOwners.TryRemove(streamId, out _);
        UntrackConnectionStream(connectionId, streamId);
        DeleteStreamDirectory(streamId);

        if (notifyClient)
        {
            await SendMessageAsync(connectionId, new WsMessage
            {
                StreamId = streamId,
                Status = status,
                Message = message
            }, cancellationToken);
        }
    }

    private async Task CleanupConnectionAsync(string connectionId)
    {
        List<string> ownedStreams = [];

        if (_connectionStreams.TryGetValue(connectionId, out var streamSet))
        {
            lock (streamSet)
            {
                ownedStreams.AddRange(streamSet);
            }
        }

        foreach (var streamId in ownedStreams)
        {
            await StopStreamInternalAsync(
                streamId,
                connectionId,
                notifyClient: false,
                status: "Stopped",
                message: "Connection closed.",
                CancellationToken.None);
        }

        _connectionStreams.TryRemove(connectionId, out _);

        if (_connections.TryRemove(connectionId, out var connection))
        {
            connection.Dispose();
        }
    }

    private async Task<WsMessage?> ReceiveMessageAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var ms = new MemoryStream();

        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            ms.Write(buffer, 0, result.Count);

            if (result.EndOfMessage)
            {
                break;
            }
        }

        ms.Position = 0;
        return await JsonSerializer.DeserializeAsync<WsMessage>(ms, JsonOptions, cancellationToken);
    }

    private async Task SendMessageAsync(string connectionId, WsMessage message, CancellationToken cancellationToken)
    {
        if (!_connections.TryGetValue(connectionId, out var connection))
        {
            _logger.LogWarning("Cannot send message because connection {ConnectionId} is not tracked", connectionId);
            return;
        }

        if (connection.Socket.State != WebSocketState.Open)
        {
            _logger.LogWarning(
                "Cannot send message because socket for connection {ConnectionId} is in state {State}",
                connectionId,
                connection.Socket.State);
            return;
        }

        var json = JsonSerializer.Serialize(message, JsonOptions);
        var payload = Encoding.UTF8.GetBytes(json);

        _logger.LogInformation("Sending WebSocket message to connection {ConnectionId}: {Payload}", connectionId, json);

        await connection.SendLock.WaitAsync(CancellationToken.None);
        try
        {
            if (connection.Socket.State == WebSocketState.Open)
            {
                await connection.Socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
            }
        }
        catch (WebSocketException ex)
        {
            _logger.LogWarning(ex, "Failed to send WebSocket message for connection {ConnectionId}", connectionId);
        }
        finally
        {
            connection.SendLock.Release();
        }
    }

    private async Task PumpProcessLogsAsync(StreamReader reader, string streamId, string source, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            string? line;

            try
            {
                line = await reader.ReadLineAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (line is null)
            {
                break;
            }

            if (!string.IsNullOrWhiteSpace(line))
            {
                _logger.LogInformation("FFmpeg {Source} [{StreamId}]: {Line}", source, streamId, line);
            }
        }
    }

    private void TrackConnectionStream(string connectionId, string streamId)
    {
        var streamSet = _connectionStreams.GetOrAdd(connectionId, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        lock (streamSet)
        {
            streamSet.Add(streamId);
        }
    }

    private void UntrackConnectionStream(string connectionId, string streamId)
    {
        if (!_connectionStreams.TryGetValue(connectionId, out var streamSet))
        {
            return;
        }

        lock (streamSet)
        {
            streamSet.Remove(streamId);
        }
    }

    private static void RecreateDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }

        Directory.CreateDirectory(path);
    }

    private void DeleteStreamDirectory(string streamId)
    {
        var path = Path.Combine(_streamsRoot, streamId);
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete HLS directory for stream {StreamId}", streamId);
        }
    }

    private static bool TryValidateRtspUrl(string? rtspUrl, out Uri rtspUri)
    {
        if (Uri.TryCreate(rtspUrl, UriKind.Absolute, out var parsedUri) &&
            string.Equals(parsedUri.Scheme, "rtsp", StringComparison.OrdinalIgnoreCase))
        {
            rtspUri = parsedUri;
            return true;
        }

        rtspUri = null!;
        return false;
    }

    private sealed class ConnectionState : IDisposable
    {
        public ConnectionState(WebSocket socket)
        {
            Socket = socket;
        }

        public WebSocket Socket { get; }

        public SemaphoreSlim SendLock { get; } = new(1, 1);

        public void Dispose()
        {
            SendLock.Dispose();
        }
    }
}
