// <copyright file="CustomModulesReloadHook.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.LiveReload;
using HNMO.Interfaces.LiveReload;

/// <summary>
/// Immutable in-memory snapshot for all 5 lightweight custom modules.
/// </summary>
/// <param name="Revision">The monotonic hot-reload revision.</param>
/// <param name="IsClassic">Whether Classic 0.97d bounds were applied.</param>
/// <param name="Config">The validated custom modules configuration bundle.</param>
public sealed record CustomModulesSnapshot(
    long Revision,
    bool IsClassic,
    CustomModulesBundleConfig Config);

/// <summary>
/// Hot-reload domain hook for the 5 lightweight custom modules, wired into <see cref="ILiveConfigReloadService"/>
/// with atomic <see cref="Volatile"/> snapshot swaps (&lt; 1s, fail-closed preserving prior RAM snapshot, 0 disconnects).
/// </summary>
public sealed class CustomModulesReloadHook : ILiveConfigDomainHook
{
    /// <summary>Gets the process-wide shared <see cref="CustomModulesReloadHook"/> instance.</summary>
    public static CustomModulesReloadHook Shared { get; } = new();

    private readonly Func<string, long, CancellationToken, ValueTask<CustomModulesBundleConfig>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="CustomModulesReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    /// <param name="domain">The hot-reload domain to bind to (defaults to <see cref="LiveReloadDomain.EventsAndRewards"/>).</param>
    public CustomModulesReloadHook(
        Func<string, long, CancellationToken, ValueTask<CustomModulesBundleConfig>>? loader = null,
        LiveReloadDomain domain = LiveReloadDomain.EventsAndRewards)
    {
        this._loader = loader ?? (static (_, _, _) => ValueTask.FromResult(new CustomModulesBundleConfig()));
        this.Domain = domain;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain { get; }

    /// <summary>Gets the atomic <see cref="Volatile"/> snapshot store for all 5 custom modules.</summary>
    public AtomicSnapshotStore<CustomModulesSnapshot> Store { get; } = new();

    /// <summary>
    /// Gets the active snapshot for <paramref name="seasonKey"/>, or a default all-OFF snapshot if none has been published.
    /// </summary>
    /// <param name="seasonKey">The target season key.</param>
    /// <returns>The active <see cref="CustomModulesSnapshot"/>.</returns>
    public CustomModulesSnapshot GetActiveOrDefault(string seasonKey)
    {
        return this.Store.GetSnapshot(seasonKey)
            ?? new CustomModulesSnapshot(
                0L,
                LiveConfigReloadService.IsClassicTarget(seasonKey),
                new CustomModulesBundleConfig());
    }

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var candidate = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        var normalized = CustomModulesValidator.ValidateAndNormalize(candidate, realmKey);
        var isClassic = LiveConfigReloadService.IsClassicTarget(realmKey);

        this.Store.Swap(realmKey, new CustomModulesSnapshot(revision, isClassic, normalized));
    }
}
