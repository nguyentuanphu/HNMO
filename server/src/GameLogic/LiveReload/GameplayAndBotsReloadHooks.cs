// <copyright file="GameplayAndBotsReloadHooks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.LiveReload;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces.LiveReload;

/// <summary>
/// Immutable snapshot of bot population, Anti-KS policy, and AutoPlay policy.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="TargetBotCount">The target active bot count (&gt;= 0).</param>
/// <param name="AntiKsRadius">The Anti-KS detection radius (&gt;= 0).</param>
/// <param name="AutoPlayEnabled">Whether AutoPlay/MU Helper is enabled (forced <c>false</c> on Classic 0.97d).</param>
public sealed record BotsAndAutoPlaySnapshot(
    long Revision,
    int TargetBotCount,
    int AntiKsRadius,
    bool AutoPlayEnabled);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.BotsAndAutoPlay"/> with Classic 0.97d AutoPlay lock.
/// </summary>
public sealed class BotsAndAutoPlayReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<BotsAndAutoPlaySnapshot>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotsAndAutoPlayReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    public BotsAndAutoPlayReloadHook(
        Func<string, long, CancellationToken, ValueTask<BotsAndAutoPlaySnapshot>>? loader = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(new BotsAndAutoPlaySnapshot(rev, 0, 6, false)));
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.BotsAndAutoPlay;

    /// <summary>Gets the atomic snapshot store for bots and AutoPlay policy.</summary>
    public AtomicSnapshotStore<BotsAndAutoPlaySnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null || snapshot.TargetBotCount < 0 || snapshot.AntiKsRadius < 0)
        {
            throw new InvalidOperationException("BotsAndAutoPlay snapshot failed validation.");
        }

        var normalized = LiveConfigReloadService.IsClassicTarget(realmKey)
            ? snapshot with { Revision = revision, AutoPlayEnabled = false }
            : snapshot with { Revision = revision };

        this.Store.Swap(realmKey, normalized);
    }
}

/// <summary>
/// Immutable snapshot of character reset rules and starter kit configuration.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="RequiredLevel">Minimum character level required to reset (&gt;= 1).</param>
/// <param name="RequiredZen">Zen required per reset (&gt;= 0).</param>
/// <param name="PointsPerReset">Bonus stat points granted per reset (&gt;= 0).</param>
/// <param name="StarterZen">Starting Zen granted to newly created characters (&gt;= 0).</param>
public sealed record ResetAndStarterSnapshot(
    long Revision,
    short RequiredLevel,
    int RequiredZen,
    int PointsPerReset,
    int StarterZen);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.ResetAndStarter"/>.
/// </summary>
public sealed class ResetAndStarterReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<ResetAndStarterSnapshot>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResetAndStarterReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    public ResetAndStarterReloadHook(
        Func<string, long, CancellationToken, ValueTask<ResetAndStarterSnapshot>>? loader = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(new ResetAndStarterSnapshot(rev, 350, 0, 500, 0)));
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.ResetAndStarter;

    /// <summary>Gets the atomic snapshot store for reset and starter rules.</summary>
    public AtomicSnapshotStore<ResetAndStarterSnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null
            || snapshot.RequiredLevel < 1
            || snapshot.RequiredZen < 0
            || snapshot.PointsPerReset < 0
            || snapshot.StarterZen < 0)
        {
            throw new InvalidOperationException("ResetAndStarter snapshot failed validation.");
        }

        this.Store.Swap(realmKey, snapshot with { Revision = revision });
    }
}
