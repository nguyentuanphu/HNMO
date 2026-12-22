// <copyright file="HostProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Pre-configured host profile read from <c>hnmo-server.json</c>.
/// </summary>
/// <param name="Host">Server host name or IP address.</param>
/// <param name="Port">ConnectServer TCP port.</param>
/// <param name="DisplayName">Friendly server display name.</param>
/// <param name="ServerId">Optional server identifier.</param>
/// <param name="WebsiteUrl">Optional http/https website URL.</param>
/// <param name="Season">Optional default season key (<c>s6</c>, <c>s9</c>, or <c>classic</c>).</param>
/// <param name="SourcePath">File path from which the profile was loaded.</param>
/// <param name="ClientUpdatePublicKeyPem">Optional pinned Ed25519 SPKI PEM public key for client updates.</param>
public sealed record HostProfile(
    string Host,
    int Port,
    string DisplayName,
    string? ServerId = null,
    string? WebsiteUrl = null,
    string? Season = null,
    string? SourcePath = null,
    string? ClientUpdatePublicKeyPem = null);
