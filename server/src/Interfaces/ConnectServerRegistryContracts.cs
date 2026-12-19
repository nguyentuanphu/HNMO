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
public sealed record ConnectServerRegisterRequest(
    ushort ServerId,
    string Description,
    int CurrentConnections,
    int MaximumConnections,
    string PublicAddress,
    int PublicPort);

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
public sealed record ConnectServerHeartbeatRequest(
    ushort ServerId,
    int CurrentConnections,
    int? MaximumConnections = null);

/// <summary>
/// Request payload for removing a game server from a shared ConnectServer.
/// </summary>
/// <param name="ServerId">The game server identifier to unregister.</param>
public sealed record ConnectServerUnregisterRequest(ushort ServerId);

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
