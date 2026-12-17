// <copyright file="JoinRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// A server-join request parsed from an <c>hnmo://join?...</c> link or command-line URI.
/// </summary>
/// <param name="Host">Target host name or IP address.</param>
/// <param name="Port">ConnectServer TCP port (<c>1..65535</c>).</param>
/// <param name="Name">Optional server display name.</param>
/// <param name="Season">Normalized realm season key (<c>s6</c>, <c>s9</c>, or <c>classic</c>).</param>
/// <param name="WebsiteUrl">Optional http/https website URL for launcher news and web login.</param>
/// <param name="ServerId">Optional server identifier matching saved server entries.</param>
/// <param name="Username">Optional website one-time ticket account username.</param>
/// <param name="Ticket">Optional single-use login ticket (<c>HNMO_LOGIN_TICKET</c>).</param>
public sealed record JoinRequest(
    string Host,
    int Port,
    string Name,
    string Season,
    string? WebsiteUrl,
    string? ServerId,
    string? Username = null,
    string? Ticket = null);
