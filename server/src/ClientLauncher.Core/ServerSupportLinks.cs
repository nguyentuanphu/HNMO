// <copyright file="ServerSupportLinks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System.Text.Json.Serialization;

/// <summary>
/// Community, support, and account portal links exposed by a server's website.
/// </summary>
public sealed class ServerSupportLinks
{
    /// <summary>Gets or sets the Discord invite URL.</summary>
    [JsonPropertyName("discordUrl")]
    public string? DiscordUrl { get; set; }

    /// <summary>Gets or sets the Facebook page or group URL.</summary>
    [JsonPropertyName("facebookUrl")]
    public string? FacebookUrl { get; set; }

    /// <summary>Gets or sets the support desk or contact URL.</summary>
    [JsonPropertyName("supportUrl")]
    public string? SupportUrl { get; set; }

    /// <summary>Gets or sets the account registration URL.</summary>
    [JsonPropertyName("registerUrl")]
    public string? RegisterUrl { get; set; }

    /// <summary>Gets or sets the client download page URL.</summary>
    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; set; }
}
