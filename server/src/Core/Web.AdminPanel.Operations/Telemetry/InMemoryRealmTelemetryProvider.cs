// <copyright file="InMemoryRealmTelemetryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations.Telemetry;

using System.Threading;
using HNMO.Interfaces;

/// <summary>Thread-safe in-memory <see cref="IRealmTelemetryProvider"/> for hosts and tests.</summary>
public sealed class InMemoryRealmTelemetryProvider : IRealmTelemetryProvider
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, RealmHealthTelemetry> _realms = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Stores or replaces the telemetry snapshot for a realm.</summary>
    /// <param name="telemetry">The telemetry snapshot.</param>
    public void SetRealm(RealmHealthTelemetry telemetry)
    {
        ArgumentNullException.ThrowIfNull(telemetry);
        ArgumentException.ThrowIfNullOrWhiteSpace(telemetry.Heartbeat.RealmId);

        lock (this._sync)
        {
            this._realms[telemetry.Heartbeat.RealmId] = telemetry;
        }
    }

    /// <summary>Removes telemetry for the specified realm.</summary>
    /// <param name="realmId">The realm identifier.</param>
    /// <returns><c>true</c> if the realm was present and removed.</returns>
    public bool RemoveRealm(string realmId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(realmId);

        lock (this._sync)
        {
            return this._realms.Remove(realmId);
        }
    }

    /// <inheritdoc />
    public ValueTask<RealmHealthTelemetry?> GetRealmTelemetryAsync(string realmId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(realmId);
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._sync)
        {
            return ValueTask.FromResult(this._realms.TryGetValue(realmId, out var telemetry) ? telemetry : null);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<RealmHealthTelemetry>> GetAllRealmsTelemetryAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this._sync)
        {
            IReadOnlyList<RealmHealthTelemetry> ordered =
                [.. this._realms.Values.OrderBy(item => item.Heartbeat.RealmId, StringComparer.OrdinalIgnoreCase)];
            return ValueTask.FromResult(ordered);
        }
    }
}
