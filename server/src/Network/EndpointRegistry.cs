// <copyright file="EndpointRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Collections.Concurrent;
using System.Diagnostics;

/// <summary>
/// The state of a listener's bind.
/// </summary>
public enum EndpointBindState
{
    /// <summary>There is no such listener (e.g. no bridge listener: <see cref="ProxyHeader.BridgePortOffset"/> is 0 on purpose).</summary>
    Off,

    /// <summary>The listener is bound and accepts connections.</summary>
    Bound,

    /// <summary>The bind failed (e.g. the port is taken); it is tried again with a backoff.</summary>
    Retrying,

    /// <summary>The configuration is invalid (an invalid offset, a bridge port above 65535): nothing can be bound.</summary>
    ConfigError,

    /// <summary>The listener was stopped.</summary>
    Stopped,
}

/// <summary>
/// One endpoint of this process as it really is: its players' listener, the port it tells the clients and its web bridge
/// listener, each with the state of its bind (finding 3 of the bridge readiness audit).
/// </summary>
/// <param name="Role">"ConnectServer", "GameServer" or "ChatServer".</param>
/// <param name="ServerId">The server's id (connect server id, game server id); <c>null</c> for the chat server.</param>
/// <param name="ClientVariant">The client version the endpoint expects, e.g. "6.3 English".</param>
/// <param name="PrimaryBindAddress">The address of the players' listener.</param>
/// <param name="PrimaryPort">The port of the players' listener.</param>
/// <param name="PrimaryState">The state of the players' listener.</param>
/// <param name="AdvertisedHost">The host told to the clients (connection info), if any.</param>
/// <param name="AdvertisedPort">The port told to the clients (<c>AlternativePublishedPort</c> when set).</param>
/// <param name="BridgeBindAddress">The address of the bridge listener: always 127.0.0.1.</param>
/// <param name="BridgePort">The port of the bridge listener; <c>null</c> when there is none.</param>
/// <param name="BridgeState">The state of the bridge listener.</param>
/// <param name="BridgeError">Why the bridge listener isn't bound, if it isn't.</param>
/// <param name="BridgeAttempts">The failed binds of the bridge listener since its last successful bind.</param>
/// <param name="BridgeBoundUtc">When the bridge listener was bound the last time.</param>
/// <param name="PrimaryError">Why the players' listener isn't bound, if it failed to bind.</param>
public sealed record EndpointSnapshot(
    string Role,
    int? ServerId,
    string? ClientVariant,
    string PrimaryBindAddress,
    int PrimaryPort,
    EndpointBindState PrimaryState,
    string? AdvertisedHost,
    int AdvertisedPort,
    string BridgeBindAddress,
    int? BridgePort,
    EndpointBindState BridgeState,
    string? BridgeError,
    int BridgeAttempts,
    DateTime? BridgeBoundUtc,
    string? PrimaryError = null);

/// <summary>
/// The endpoints of this process (one Realm: one server program), read live from their listeners. The admin panel shows
/// it to the host computer only (<c>/api/internal/endpoints</c>); the web bridge's readiness and relay use it.
/// </summary>
public static class EndpointRegistry
{
    private static readonly ConcurrentDictionary<object, Func<EndpointSnapshot>> Entries = new();

    /// <summary>Gets when this process started (UTC): a new start is a new snapshot.</summary>
    public static DateTime ProcessStartedUtc { get; } = GetProcessStart();

    /// <summary>
    /// Registers an endpoint, read again at every snapshot.
    /// </summary>
    /// <param name="read">Reads the endpoint's current state.</param>
    /// <returns>Removes the endpoint again.</returns>
    public static IDisposable Register(Func<EndpointSnapshot> read)
    {
        var key = new object();
        Entries[key] = read;
        return new Registration(key);
    }

    /// <summary>
    /// Reads all registered endpoints, ordered by role and port.
    /// </summary>
    /// <returns>The endpoints.</returns>
    public static IReadOnlyList<EndpointSnapshot> Snapshot()
    {
        var list = new List<EndpointSnapshot>();
        foreach (var read in Entries.Values)
        {
            try
            {
                list.Add(read());
            }
            catch (Exception)
            {
                // A listener which is being torn down: it isn't part of the snapshot.
            }
        }

        return list.OrderBy(e => e.Role, StringComparer.Ordinal).ThenBy(e => e.PrimaryPort).ToList();
    }

    private static DateTime GetProcessStart()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception)
        {
            return DateTime.UtcNow;
        }
    }

    private sealed class Registration(object key) : IDisposable
    {
        public void Dispose() => Entries.TryRemove(key, out _);
    }
}
