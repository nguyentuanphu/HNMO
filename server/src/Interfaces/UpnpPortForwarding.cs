// <copyright file="UpnpPortForwarding.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Operational state of automatic router port forwarding (UPnP IGD / NAT-PMP / PCP).
/// </summary>
public enum UpnpServiceState
{
    /// <summary>Automatic port forwarding is turned off.</summary>
    Disabled = 0,

    /// <summary>Router discovery or mapping synchronization is in progress.</summary>
    Discovering = 1,

    /// <summary>All eligible ports are mapped on the gateway.</summary>
    Active = 2,

    /// <summary>Some eligible ports are mapped while one or more failed.</summary>
    Partial = 3,

    /// <summary>No compatible gateway was found or CGNAT/double NAT prevents direct port forwarding.</summary>
    Unavailable = 4,

    /// <summary>Mapping failed due to a router, timeout, or configuration error.</summary>
    Error = 5,
}

/// <summary>
/// Router port-forwarding protocol negotiated with the local gateway.
/// </summary>
public enum UpnpProtocolKind
{
    /// <summary>No active protocol negotiated.</summary>
    None = 0,

    /// <summary>UPnP Internet Gateway Device v1 (WANIPConnection:1 / WANPPPConnection:1).</summary>
    UpnpIgdV1 = 1,

    /// <summary>UPnP Internet Gateway Device v2 (WANIPConnection:2).</summary>
    UpnpIgdV2 = 2,

    /// <summary>NAT Port Mapping Protocol (RFC 6886).</summary>
    NatPmp = 3,

    /// <summary>Port Control Protocol (RFC 6887).</summary>
    Pcp = 4,
}

/// <summary>
/// Canonical machine-readable error keys returned by UPnP / NAT-PMP / PCP operations.
/// </summary>
public static class UpnpErrorCodes
{
    /// <summary>UPnP port forwarding is disabled.</summary>
    public const string Disabled = "upnpDisabled";

    /// <summary>Enabling UPnP requires explicit acknowledgement of public IP exposure.</summary>
    public const string IpWarningRequired = "upnpIpWarningRequired";

    /// <summary>Opening ports in the router needs a linked Google account.</summary>
    public const string NeedsGoogleAccount = "upnpNeedsGoogleAccount";

    /// <summary>UPnP configuration changes are only allowed from the host computer.</summary>
    public const string HostOnly = "upnpHostOnly";

    /// <summary>The launcher Bridge control service is unavailable or unconfigured.</summary>
    public const string LauncherUnavailable = "upnpLauncherUnavailable";

    /// <summary>No compatible UPnP / NAT-PMP / PCP gateway was discovered.</summary>
    public const string NoGateway = "upnpNoGateway";

    /// <summary>Carrier-grade NAT or double NAT was detected on the gateway WAN address.</summary>
    public const string CgnatDetected = "upnpCgnatDetected";

    /// <summary>The gateway refused the mapping request due to permissions or policy.</summary>
    public const string PermissionDenied = "upnpPermissionDenied";

    /// <summary>The requested external port conflicts with an existing mapping or resource limit.</summary>
    public const string PortConflict = "upnpPortConflict";

    /// <summary>The gateway only accepts entries without an end. HNMO doesn't open those: after a crash nobody would close them.</summary>
    public const string PermanentOnly = "upnpPermanentOnly";

    /// <summary>The gateway doesn't know the entry (any more).</summary>
    public const string NoSuchMapping = "upnpNoSuchMapping";

    /// <summary>The requested port is outside valid bounds or explicitly refused by the allowlist.</summary>
    public const string InvalidPortRefused = "upnpInvalidPortRefused";

    /// <summary>Some eligible ports mapped successfully while others failed.</summary>
    public const string PartialMapping = "upnpPartialMapping";

    /// <summary>Communication with the gateway timed out.</summary>
    public const string Timeout = "upnpTimeout";

    /// <summary>An unexpected gateway or transport error occurred.</summary>
    public const string UnknownError = "upnpUnknownError";

    /// <summary>Minimum allowed mapping lease duration in seconds.</summary>
    public const int MinLeaseDurationSeconds = 300;

    /// <summary>Maximum allowed mapping lease duration in seconds.</summary>
    public const int MaxLeaseDurationSeconds = 86400;

    /// <summary>Default mapping lease duration in seconds.</summary>
    public const int DefaultLeaseDurationSeconds = 3600;
}

/// <summary>
/// A single eligible TCP port-forwarding entry resolved by the host allowlist.
/// </summary>
/// <param name="InternalPort">Local port bound on this host.</param>
/// <param name="ExternalPort">Requested external port on the gateway.</param>
/// <param name="Protocol">Transport protocol (<c>TCP</c>).</param>
/// <param name="Role">Service role (<c>Web</c>, <c>ConnectServer</c>, <c>GameServer</c>, or <c>ChatServer</c>).</param>
/// <param name="RealmKey"><see langword="null"/> for <c>Web</c>; otherwise <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>.</param>
/// <param name="Description">Short human-readable mapping description sent to the gateway.</param>
public sealed record UpnpPortMappingRequest(
    int InternalPort,
    int ExternalPort,
    string Protocol,
    string Role,
    string? RealmKey,
    string Description);

/// <summary>
/// Current gateway status for a single port mapping.
/// </summary>
/// <param name="InternalPort">Local port bound on this host.</param>
/// <param name="ExternalPort">External port on the gateway.</param>
/// <param name="Protocol">Transport protocol (<c>TCP</c>).</param>
/// <param name="Role">Service role (<c>Web</c>, <c>ConnectServer</c>, <c>GameServer</c>, or <c>ChatServer</c>).</param>
/// <param name="RealmKey"><see langword="null"/> for <c>Web</c>; otherwise <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>.</param>
/// <param name="Mapped">Whether the mapping is currently active on the gateway.</param>
/// <param name="LeaseDurationSeconds">Granted lease duration in seconds.</param>
/// <param name="ExpiresAtUtc">UTC timestamp when the current lease expires, if mapped.</param>
/// <param name="ErrorCode">Optional machine-readable error code when mapping failed.</param>
/// <param name="ErrorDetail">Optional diagnostic detail when mapping failed.</param>
public sealed record UpnpPortMappingStatus(
    int InternalPort,
    int ExternalPort,
    string Protocol,
    string Role,
    string? RealmKey,
    bool Mapped,
    int LeaseDurationSeconds,
    DateTimeOffset? ExpiresAtUtc,
    string? ErrorCode,
    string? ErrorDetail);

/// <summary>
/// Complete status snapshot of automatic router port forwarding.
/// </summary>
/// <param name="Enabled">Whether automatic port forwarding is enabled in host settings.</param>
/// <param name="State">Current operational state.</param>
/// <param name="ActiveProtocol">Protocol currently negotiated with the gateway.</param>
/// <param name="GatewayAddress">Discovered LAN gateway IP address, if any.</param>
/// <param name="ExternalIpAddress">Gateway-reported WAN IP address, if any.</param>
/// <param name="IsCgnatOrDoubleNat">Whether the gateway WAN IP indicates CGNAT, private double-NAT, or non-public space.</param>
/// <param name="LastSyncUtc">UTC timestamp of the last sync attempt, if any.</param>
/// <param name="ErrorCode">Optional machine-readable error code from <see cref="UpnpErrorCodes"/>.</param>
/// <param name="MessageEn">Optional user-facing English message.</param>
/// <param name="MessageVi">Optional user-facing Vietnamese message.</param>
/// <param name="Mappings">Per-port mapping statuses.</param>
public sealed record UpnpStatusSnapshot(
    bool Enabled,
    UpnpServiceState State,
    UpnpProtocolKind ActiveProtocol,
    string? GatewayAddress,
    string? ExternalIpAddress,
    bool IsCgnatOrDoubleNat,
    DateTimeOffset? LastSyncUtc,
    string? ErrorCode,
    string? MessageEn,
    string? MessageVi,
    IReadOnlyList<UpnpPortMappingStatus> Mappings);

/// <summary>
/// Options submitted when enabling, updating, or disabling automatic router port forwarding.
/// </summary>
/// <param name="Enabled">Whether automatic port forwarding should be enabled.</param>
/// <param name="IncludeWebPort">Whether to forward the web HTTP port.</param>
/// <param name="IncludeGamePorts">Whether to forward active realm game ports.</param>
/// <param name="LeaseDurationSeconds">Requested lease duration in seconds (300–86400).</param>
/// <param name="AcknowledgeIpExposure">Must be <see langword="true"/> when enabling to confirm public IP exposure awareness.</param>
public sealed record UpnpApplyOptions(
    bool Enabled,
    bool IncludeWebPort = true,
    bool IncludeGamePorts = true,
    int LeaseDurationSeconds = 3600,
    bool AcknowledgeIpExposure = false);

/// <summary>
/// Coordinates automatic UPnP IGD / NAT-PMP / PCP router port forwarding.
/// </summary>
public interface IUpnpPortForwardingService
{
    /// <summary>Gets the current cached status snapshot.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Current <see cref="UpnpStatusSnapshot"/>.</returns>
    Task<UpnpStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Resolves the ports currently eligible for forwarding under the fail-closed allowlist.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Allowlisted <see cref="UpnpPortMappingRequest"/> entries.</returns>
    Task<IReadOnlyList<UpnpPortMappingRequest>> ResolveEligiblePortsAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies updated port-forwarding options (requires <see cref="UpnpApplyOptions.AcknowledgeIpExposure"/> when enabling).</summary>
    /// <param name="options">Requested configuration options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Resulting <see cref="UpnpStatusSnapshot"/>.</returns>
    Task<UpnpStatusSnapshot> ApplyAsync(UpnpApplyOptions options, CancellationToken cancellationToken = default);

    /// <summary>Re-discovers/renews currently enabled port mappings.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated <see cref="UpnpStatusSnapshot"/>.</returns>
    Task<UpnpStatusSnapshot> RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes all HNMO-owned port mappings currently tracked on the gateway.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated <see cref="UpnpStatusSnapshot"/>.</returns>
    Task<UpnpStatusSnapshot> ClearMappingsAsync(CancellationToken cancellationToken = default);
}
