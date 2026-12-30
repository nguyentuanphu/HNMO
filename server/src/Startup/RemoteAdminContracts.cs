// <copyright file="RemoteAdminContracts.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.Text.Json.Serialization;

/// <summary>
/// Response payload returned by <c>GET /api/remote-admin/poll</c>.
/// </summary>
public sealed class RemoteAdminPollResponse
{
    /// <summary>Initializes a new instance of the <see cref="RemoteAdminPollResponse"/> class.</summary>
    public RemoteAdminPollResponse()
    {
    }

    /// <summary>Gets or sets the signed command envelopes queued for this host.</summary>
    [JsonPropertyName("commands")]
    public List<RemoteAdminSignedEnvelope> Commands { get; set; } = [];
}

/// <summary>
/// Signed command envelope sent by the Hub for <c>RHA-AE-01</c>.
/// </summary>
public sealed class RemoteAdminSignedEnvelope
{
    /// <summary>Initializes a new instance of the <see cref="RemoteAdminSignedEnvelope"/> class.</summary>
    public RemoteAdminSignedEnvelope()
    {
    }

    /// <summary>Gets or sets the signing key identifier (must match <c>doc-*</c>).</summary>
    [JsonPropertyName("keyId")]
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Gets or sets the Base64-encoded UTF-8 JSON <see cref="RemoteAdminCommandPayload"/>.</summary>
    [JsonPropertyName("payload")]
    public string PayloadBase64 { get; set; } = string.Empty;

    /// <summary>Gets or sets the Base64-encoded 64-byte Ed25519 signature over the domain-separated payload.</summary>
    [JsonPropertyName("signature")]
    public string SignatureBase64 { get; set; } = string.Empty;
}

/// <summary>
/// Decoded command payload inside a verified <see cref="RemoteAdminSignedEnvelope"/>.
/// </summary>
public sealed class RemoteAdminCommandPayload
{
    /// <summary>Initializes a new instance of the <see cref="RemoteAdminCommandPayload"/> class.</summary>
    public RemoteAdminCommandPayload()
    {
    }

    /// <summary>Gets or sets the unique command identifier.</summary>
    [JsonPropertyName("commandId")]
    public string CommandId { get; set; } = string.Empty;

    /// <summary>Gets or sets the allowlisted action name.</summary>
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    /// <summary>Gets or sets the unique replay-protection nonce.</summary>
    [JsonPropertyName("nonce")]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when the command was issued.</summary>
    [JsonPropertyName("issuedAtUtc")]
    public DateTimeOffset IssuedAtUtc { get; set; }

    /// <summary>Gets or sets the command time-to-live in seconds (must be 1..120).</summary>
    [JsonPropertyName("ttlSeconds")]
    public int TtlSeconds { get; set; }

    /// <summary>Gets or sets optional action parameters.</summary>
    [JsonPropertyName("parameters")]
    public Dictionary<string, string>? Parameters { get; set; }
}

/// <summary>
/// Acknowledgement payload posted to <c>POST /api/remote-admin/ack</c>.
/// </summary>
public sealed class RemoteAdminAckRequest
{
    /// <summary>Initializes a new instance of the <see cref="RemoteAdminAckRequest"/> class.</summary>
    public RemoteAdminAckRequest()
    {
    }

    /// <summary>Gets or sets the command identifier being acknowledged.</summary>
    [JsonPropertyName("commandId")]
    public string CommandId { get; set; } = string.Empty;

    /// <summary>Gets or sets the execution status (<c>executed</c> or <c>rejected</c>).</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    /// <summary>Gets or sets the rejection or failure reason, if any.</summary>
    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the command was processed.</summary>
    [JsonPropertyName("executedAtUtc")]
    public DateTimeOffset ExecutedAtUtc { get; set; }

    /// <summary>Gets or sets optional structured result key-value pairs.</summary>
    [JsonPropertyName("result")]
    public Dictionary<string, string>? Result { get; set; }
}
