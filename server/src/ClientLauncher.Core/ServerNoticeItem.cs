// <copyright file="ServerNoticeItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System.Text.Json.Serialization;

/// <summary>
/// A server announcement or news notice returned by <c>/api/website/launcher-info</c>.
/// </summary>
public sealed class ServerNoticeItem
{
    /// <summary>Gets or sets the optional notice identifier.</summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>Gets or sets the notice headline.</summary>
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the short summary body.</summary>
    [JsonPropertyName("summary")]
    public string? Summary { get; set; }

    /// <summary>Gets or sets the optional web link for reading the full notice.</summary>
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    /// <summary>Gets or sets the optional ISO-8601 publication timestamp string.</summary>
    [JsonPropertyName("publishedAt")]
    public string? PublishedAt { get; set; }
}
