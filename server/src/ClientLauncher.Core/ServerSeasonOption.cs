// <copyright file="ServerSeasonOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System.Text.Json.Serialization;

/// <summary>
/// A playable realm/season choice published by a server's <c>/api/website/launcher-info</c> endpoint.
/// </summary>
public sealed class ServerSeasonOption
{
    /// <summary>Gets or sets the normalized season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = "s6";

    /// <summary>Gets or sets the display label (e.g. <c>Season 6.3</c>, <c>Season 9</c>, <c>Arena</c>, <c>Classic 0.97d</c>).</summary>
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the ConnectServer TCP port for this realm.</summary>
    [JsonPropertyName("port")]
    public int Port { get; set; } = 44406;

    /// <summary>Gets or sets the optional server build/season version string.</summary>
    [JsonPropertyName("version")]
    public string? Version { get; set; }

    /// <summary>Gets or sets the optional minimum client version required to play this realm.</summary>
    [JsonPropertyName("minClientVersion")]
    public string? MinClientVersion { get; set; }

    /// <summary>Gets or sets the realm availability status (<c>online</c>, <c>offline</c>, etc.).</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "online";

    /// <summary>Gets or sets a value indicating whether the realm can be launched from this client.</summary>
    [JsonPropertyName("isPlayable")]
    public bool IsPlayable { get; set; } = true;
}
