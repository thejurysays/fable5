using System.Text.Json;
using System.Text.Json.Serialization;

namespace DVault.Webhooks.Shared.Contracts;

/// <summary>
/// The JSON envelope every partner webhook carries (spec §4.3). The envelope
/// <c>partner_id</c> must equal the route partner id; identity is never derived
/// from this body (ADR-0014). Unknown extra fields are ignored for forward
/// compatibility (spec §4.5).
/// </summary>
public sealed record WebhookEnvelope
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("type")]
    public required string Type { get; init; }

    /// <summary>RFC 3339, informational only — the authenticated time source is
    /// the signed <c>webhook-timestamp</c> header (spec §4.5).</summary>
    [JsonPropertyName("timestamp")]
    public required string Timestamp { get; init; }

    [JsonPropertyName("partner_id")]
    public required string PartnerId { get; init; }

    [JsonPropertyName("data")]
    public JsonElement Data { get; init; }
}
