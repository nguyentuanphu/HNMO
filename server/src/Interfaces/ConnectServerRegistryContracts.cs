// <copyright file="ConnectServerRegistryContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Net;

/// <summary>
/// Request payload for registering or refreshing a standalone game server with a shared ConnectServer.
/// </summary>
/// <param name="ServerId">The game server identifier.</param>
/// <param name="Description">The human-readable server description.</param>
/// <param name="CurrentConnections">The current number of connected players.</param>
/// <param name="MaximumConnections">The maximum allowed number of connected players.</param>
/// <param name="PublicAddress">The public IP address clients connect to.</param>
/// <param name="PublicPort">The public TCP port clients connect to.</param>
/// <param name="Realm">Optional originating realm key (e.g. <c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) used to prevent cross-realm <paramref name="ServerId"/> collisions.</param>
/// <param name="ClientKey">Optional normalized client definition key (e.g. <c>s0.e97</c>, <c>s6.e3</c>, <c>s106.e3</c>) used to route registrations to the matching ConnectServer listener.</param>
public sealed record ConnectServerRegisterRequest(
    ushort ServerId,
    string Description,
    int CurrentConnections,
    int MaximumConnections,
    string PublicAddress,
    int PublicPort,
    string? Realm = null,
    string? ClientKey = null,
    int? HumanConnections = null);

/// <summary>
/// Response payload returned by a shared ConnectServer after processing a registration request.
/// </summary>
/// <param name="Accepted">Whether the registration was accepted.</param>
/// <param name="ServerId">The registered game server identifier.</param>
/// <param name="RegisteredAtUtc">The UTC timestamp when the registration was recorded.</param>
/// <param name="LeaseTtlSeconds">The expected lease TTL in seconds before stale entries expire.</param>
/// <param name="Error">Optional error detail when <paramref name="Accepted"/> is <see langword="false"/>.</param>
public sealed record ConnectServerRegisterResponse(
    bool Accepted,
    ushort ServerId,
    DateTime RegisteredAtUtc,
    int LeaseTtlSeconds,
    string? Error = null);

/// <summary>
/// Request payload for renewing a registered game server's lease and updating its connection count.
/// </summary>
/// <param name="ServerId">The registered game server identifier.</param>
/// <param name="CurrentConnections">The current number of connected players.</param>
/// <param name="MaximumConnections">Optional updated maximum player count.</param>
/// <param name="Realm">Optional originating realm key matching the registration.</param>
/// <param name="ClientKey">Optional client definition key matching the registration.</param>
/// <param name="HumanConnections">Optional count of logged-in human connections excluding bots.</param>
public sealed record ConnectServerHeartbeatRequest(
    ushort ServerId,
    int CurrentConnections,
    int? MaximumConnections = null,
    string? Realm = null,
    string? ClientKey = null,
    int? HumanConnections = null);

/// <summary>
/// Request payload for removing a game server from a shared ConnectServer.
/// </summary>
/// <param name="ServerId">The game server identifier to unregister.</param>
/// <param name="Realm">Optional originating realm key matching the registration.</param>
/// <param name="ClientKey">Optional client definition key matching the registration.</param>
public sealed record ConnectServerUnregisterRequest(
    ushort ServerId,
    string? Realm = null,
    string? ClientKey = null);

/// <summary>
/// Composite key uniquely identifying a game server registration on a shared ConnectServer
/// so distinct realms and client definitions sharing the same <c>ServerId</c> never collide.
/// </summary>
/// <param name="Realm">Normalized lowercase realm key, or empty string for untagged legacy requests.</param>
/// <param name="ClientKey">Normalized lowercase client definition key, or empty string for untagged legacy requests.</param>
/// <param name="ServerId">The originating game server identifier.</param>
public readonly record struct ConnectServerEntryKey(string Realm, string ClientKey, ushort ServerId)
{
    /// <summary>Gets a value indicating whether this key is scoped by a realm and/or client key.</summary>
    public bool IsScoped => this.Realm.Length > 0 || this.ClientKey.Length > 0;

    /// <summary>Creates a normalized composite key from optional realm and client key values.</summary>
    /// <param name="realm">Optional realm key.</param>
    /// <param name="clientKey">Optional client definition key.</param>
    /// <param name="serverId">The originating game server identifier.</param>
    /// <returns>The normalized <see cref="ConnectServerEntryKey"/>.</returns>
    public static ConnectServerEntryKey Create(string? realm, string? clientKey, ushort serverId)
        => new(
            ConnectServerClientKeys.Normalize(realm),
            ConnectServerClientKeys.Normalize(clientKey),
            serverId);
}

/// <summary>
/// Helpers for formatting and normalizing client definition routing keys shared by
/// <see cref="IRemoteConnectServerRegistry"/> callers and ConnectServer listeners.
/// </summary>
public static class ConnectServerClientKeys
{
    /// <summary>Formats a canonical client key from season and episode numbers (e.g. <c>s0.e97</c>, <c>s6.e3</c>, <c>s106.e3</c>).</summary>
    /// <param name="season">The client season number.</param>
    /// <param name="episode">The client episode number.</param>
    /// <returns>The canonical lowercase client key.</returns>
    public static string Format(byte season, byte episode) => $"s{season}.e{episode}";

    /// <summary>Formats the canonical client key for <paramref name="client"/>, or empty string when null.</summary>
    /// <param name="client">The game client version definition.</param>
    /// <returns>The canonical lowercase client key, or empty string.</returns>
    public static string For(IGameClientVersion? client)
        => client is null ? string.Empty : Format(client.Season, client.Episode);

    /// <summary>Normalizes an optional realm or client key to trimmed lowercase, or empty string when blank.</summary>
    /// <param name="value">The raw value.</param>
    /// <returns>The normalized value.</returns>
    public static string Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToLowerInvariant();
}

/// <summary>
/// Abstraction for registering, renewing, and unregistering remote game servers on a ConnectServer.
/// </summary>
public interface IRemoteConnectServerRegistry
{
    /// <summary>
    /// Registers or refreshes a game server entry.
    /// </summary>
    /// <param name="request">The registration payload.</param>
    /// <returns>The registration outcome and lease information.</returns>
    ConnectServerRegisterResponse Register(ConnectServerRegisterRequest request);

    /// <summary>
    /// Renews a registered game server's lease and updates its connection counts.
    /// </summary>
    /// <param name="request">The heartbeat payload.</param>
    /// <returns><see langword="true"/> if the server was registered and refreshed; otherwise <see langword="false"/>.</returns>
    bool Heartbeat(ConnectServerHeartbeatRequest request);

    /// <summary>
    /// Unregisters a game server entry.
    /// </summary>
    /// <param name="request">The unregister payload.</param>
    /// <returns><see langword="true"/> if the server was present and removed; otherwise <see langword="false"/>.</returns>
    bool Unregister(ConnectServerUnregisterRequest request);
}

/// <summary>
/// Validation helpers for <see cref="IRemoteConnectServerRegistry"/> payloads.
/// </summary>
public static class ConnectServerRegistryValidator
{
    /// <summary>
    /// The maximum allowed length of <see cref="ConnectServerRegisterRequest.Description"/>.
    /// </summary>
    public const int MaxDescriptionLength = 128;

    /// <summary>
    /// The minimum valid TCP port number.
    /// </summary>
    public const int MinPort = 1;

    /// <summary>
    /// The maximum valid TCP port number.
    /// </summary>
    public const int MaxPort = 65535;

    /// <summary>
    /// Validates a <see cref="ConnectServerRegisterRequest"/> and parses its public endpoint.
    /// </summary>
    /// <param name="request">The registration request to validate.</param>
    /// <param name="endPoint">The parsed <see cref="IPEndPoint"/> when valid.</param>
    /// <param name="error">A descriptive validation error when invalid.</param>
    /// <returns><see langword="true"/> if the request is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryValidateRegister(ConnectServerRegisterRequest? request, out IPEndPoint? endPoint, out string? error)
    {
        endPoint = null;
        if (request is null)
        {
            error = "Request body is required.";
            return false;
        }

        if (request.Description is null)
        {
            error = "Description must not be null.";
            return false;
        }

        if (request.Description.Length > MaxDescriptionLength)
        {
            error = $"Description must not exceed {MaxDescriptionLength} characters.";
            return false;
        }

        if (request.CurrentConnections < 0)
        {
            error = "CurrentConnections must be zero or greater.";
            return false;
        }

        if (request.HumanConnections is < 0)
        {
            error = "HumanConnections must be zero or greater when provided.";
            return false;
        }

        if (request.MaximumConnections <= 0)
        {
            error = "MaximumConnections must be greater than zero.";
            return false;
        }

        if (request.PublicPort is < MinPort or > MaxPort)
        {
            error = $"PublicPort must be between {MinPort} and {MaxPort}.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.PublicAddress)
            || !IPAddress.TryParse(request.PublicAddress.Trim(), out var ipAddress)
            || ipAddress.Equals(IPAddress.Any)
            || ipAddress.Equals(IPAddress.IPv6Any)
            || ipAddress.Equals(IPAddress.None))
        {
            error = "PublicAddress must be a valid routable IP address.";
            return false;
        }

        endPoint = new IPEndPoint(ipAddress, request.PublicPort);
        error = null;
        return true;
    }

    /// <summary>
    /// Validates a <see cref="ConnectServerHeartbeatRequest"/>.
    /// </summary>
    /// <param name="request">The heartbeat request to validate.</param>
    /// <param name="error">A descriptive validation error when invalid.</param>
    /// <returns><see langword="true"/> if the request is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryValidateHeartbeat(ConnectServerHeartbeatRequest? request, out string? error)
    {
        if (request is null)
        {
            error = "Request body is required.";
            return false;
        }

        if (request.CurrentConnections < 0)
        {
            error = "CurrentConnections must be zero or greater.";
            return false;
        }

        if (request.HumanConnections is < 0)
        {
            error = "HumanConnections must be zero or greater when provided.";
            return false;
        }

        if (request.MaximumConnections is <= 0)
        {
            error = "MaximumConnections must be greater than zero when provided.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Validates a <see cref="ConnectServerUnregisterRequest"/>.
    /// </summary>
    /// <param name="request">The unregister request to validate.</param>
    /// <param name="error">A descriptive validation error when invalid.</param>
    /// <returns><see langword="true"/> if the request is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryValidateUnregister(ConnectServerUnregisterRequest? request, out string? error)
    {
        if (request is null)
        {
            error = "Request body is required.";
            return false;
        }

        error = null;
        return true;
    }
}
