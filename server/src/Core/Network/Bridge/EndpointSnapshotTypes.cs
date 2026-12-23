// <copyright file="EndpointSnapshotTypes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Collections.Concurrent;

/// <summary>
/// Runtime bind status reported for primary and loopback bridge endpoints.
/// </summary>
public enum EndpointBindState
{
    /// <summary>Endpoint is disabled (for example bridge offset set to <c>0</c>).</summary>
    Off = 0,

    /// <summary>Listener socket is actively bound.</summary>
    Bound = 1,

    /// <summary>Bind failed transiently and background retry is active.</summary>
    Retrying = 2,

    /// <summary>Invalid configuration prevented binding (fails closed).</summary>
    ConfigError = 3,

    /// <summary>Host has been permanently stopped.</summary>
    Stopped = 4,
}

/// <summary>
/// Immutable 14-field readiness snapshot describing one server listener pair.
/// </summary>
/// <param name="Role">Server role (<c>"ConnectServer"</c>, <c>"GameServer"</c>, or <c>"ChatServer"</c>).</param>
/// <param name="ServerId">Numeric server id, or <see langword="null"/> for ChatServer.</param>
/// <param name="ClientVariant">Optional client variant label.</param>
/// <param name="PrimaryBindAddress">Primary bind address (<c>"0.0.0.0"</c>).</param>
/// <param name="PrimaryPort">Primary TCP port.</param>
/// <param name="PrimaryState">Primary listener bind state.</param>
/// <param name="AdvertisedHost">Advertised client host/IP.</param>
/// <param name="AdvertisedPort">Advertised client port.</param>
/// <param name="BridgeBindAddress">Loopback bridge bind address (<c>"127.0.0.1"</c>).</param>
/// <param name="BridgePort">Computed bridge port, or <see langword="null"/> if disabled/invalid.</param>
/// <param name="BridgeState">Bridge listener bind state.</param>
/// <param name="BridgeError">Last bridge error description if any.</param>
/// <param name="BridgeAttempts">Cumulative bridge bind retry count since last success.</param>
/// <param name="BridgeBoundUtc">UTC timestamp when bridge last transitioned to <see cref="EndpointBindState.Bound"/>.</param>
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
    DateTime? BridgeBoundUtc);

/// <summary>
/// Process-wide lock-free registry of live <see cref="EndpointSnapshot"/> producers.
/// </summary>
public static class EndpointRegistry
{
    private static readonly ConcurrentDictionary<long, Func<EndpointSnapshot>> Providers = new();
    private static long nextId;

    /// <summary>Gets the UTC timestamp when the registry initialized.</summary>
    public static DateTime ProcessStartedUtc { get; } = DateTime.UtcNow;

    /// <summary>Registers a snapshot callback and returns a token removing it on dispose.</summary>
    /// <param name="snapshotProvider">Callback returning the latest snapshot.</param>
    /// <returns>Disposable registration handle.</returns>
    public static IDisposable Register(Func<EndpointSnapshot> snapshotProvider)
    {
        ArgumentNullException.ThrowIfNull(snapshotProvider);
        var id = Interlocked.Increment(ref nextId);
        Providers[id] = snapshotProvider;
        return new Registration(id);
    }

    /// <summary>Captures all registered snapshots ordered by <c>Role</c> ordinal then <c>PrimaryPort</c>.</summary>
    /// <returns>Ordered snapshot list.</returns>
    public static IReadOnlyList<EndpointSnapshot> Snapshot()
    {
        var list = new List<EndpointSnapshot>(Providers.Count);
        foreach (var provider in Providers.Values)
        {
            list.Add(provider());
        }

        list.Sort(static (left, right) =>
        {
            var roleOrder = string.CompareOrdinal(left.Role, right.Role);
            return roleOrder != 0 ? roleOrder : left.PrimaryPort.CompareTo(right.PrimaryPort);
        });
        return list;
    }

    private sealed class Registration(long id) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.disposed, 1) == 0)
            {
                Providers.TryRemove(id, out _);
            }
        }
    }
}
