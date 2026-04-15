// Anil Prajapati - 2026-04-15
using System.Text.Json.Serialization;

namespace RtspStreamer.Models;

public sealed class WsMessage
{
    [JsonPropertyName("action")]
    public string? Action { get; set; }

    [JsonPropertyName("streamId")]
    public string? StreamId { get; set; }

    [JsonPropertyName("rtspUrl")]
    public string? RtspUrl { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("hlsPath")]
    public string? HlsPath { get; set; }
}
