// <copyright file="RemoteAdminContracts.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Response payload returned by <c>POST /api/remote-admin/poll</c>.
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

    /// <summary>Gets or sets the domain of the signature.</summary>
    [JsonPropertyName("domain")]
    public string Domain { get; set; } = string.Empty;

    /// <summary>Gets or sets the id of the signing key.</summary>
    [JsonPropertyName("kid")]
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Gets or sets exactly the text which is signed after the domain: the JSON of a <see cref="RemoteAdminCommandPayload"/>.</summary>
    [JsonPropertyName("signedText")]
    public string SignedText { get; set; } = string.Empty;

    /// <summary>Gets or sets the Ed25519 signature (Base64url).</summary>
    [JsonPropertyName("signatureBase64Url")]
    public string SignatureBase64Url { get; set; } = string.Empty;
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

    /// <summary>Gets or sets the id of the computer the command is for.</summary>
    [JsonPropertyName("hostId")]
    public string HostId { get; set; } = string.Empty;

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
    [JsonPropertyName("params")]
    public Dictionary<string, JsonElement>? Parameters { get; set; }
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

    /// <summary>Gets or sets the replay-protection nonce of the command.</summary>
    [JsonPropertyName("nonce")]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>Gets or sets the execution status (<c>succeeded</c> or <c>failed</c>).</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    /// <summary>Gets or sets the rejection or failure reason, if any.</summary>
    [JsonPropertyName("error")]
    public string? Error { get; set; }

    /// <summary>Gets or sets optional structured result key-value pairs.</summary>
    [JsonPropertyName("result")]
    public Dictionary<string, JsonElement>? Result { get; set; }
}
