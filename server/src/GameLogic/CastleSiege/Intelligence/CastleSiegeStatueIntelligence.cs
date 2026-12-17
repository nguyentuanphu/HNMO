// <copyright file="CastleSiegeStatueIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege.Intelligence;

using System.Threading;
using HNMO.GameLogic.CastleSiege.NPC;

/// <summary>
/// Regenerates the health of an upgraded Guardian Statue.
/// </summary>
public sealed class CastleSiegeStatueIntelligence : CastleSiegeNpcIntelligenceBase, IDisposable
{
    private static readonly TimeSpan RegenerationInterval = TimeSpan.FromSeconds(5);
    private Timer? _timer;
    private int _isTicking;

    /// <inheritdoc />
    public override void Start()
    {
        this._timer ??= new Timer(_ => this.SafeRegenerate(), null, RegenerationInterval, RegenerationInterval);
    }

    /// <inheritdoc />
    public override void Pause()
    {
        Interlocked.Exchange(ref this._timer, null)?.Dispose();
    }

    /// <summary>
    /// Executes one regeneration tick.
    /// </summary>
    /// <returns>The restored hit points.</returns>
    public int Regenerate()
    {
        return this.Npc is CastleSiegeStatue statue
            ? statue.Regenerate()
            : 0;
    }

    /// <summary>
    /// Executes one regeneration tick safely inside timer callbacks without letting exceptions escape the threadpool.
    /// </summary>
    /// <returns>The restored hit points, or 0 if already ticking or an error occurred.</returns>
    internal int SafeRegenerate()
    {
        if (Interlocked.Exchange(ref this._isTicking, 1) != 0)
        {
            return 0;
        }

        try
        {
            return this.Regenerate();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"CastleSiegeStatueIntelligence.SafeRegenerate failed: {ex}");
            return 0;
        }
        finally
        {
            Volatile.Write(ref this._isTicking, 0);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Pause();
    }
}
