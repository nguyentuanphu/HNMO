// <copyright file="UnpaidCoinGrantsPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Missions;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.GameLogic.Properties;
using HNMO.PlugIns;

/// <summary>
/// Tries the coin grants again which couldn't be saved (<see cref="UnpaidCoinGrantStore"/>).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UnpaidCoinGrantsPlugIn_Name), Description = nameof(PlugInResources.UnpaidCoinGrantsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5E0C7A53-9A0B-4C86-8E63-2B7D41F9C3D8")]
public sealed class UnpaidCoinGrantsPlugIn : IPeriodicTaskPlugIn
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);
    private long _nextCheckTicks;

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var now = DateTime.UtcNow;
        if (now.Ticks < Interlocked.Read(ref this._nextCheckTicks))
        {
            return;
        }

        Interlocked.Exchange(ref this._nextCheckTicks, (now + CheckInterval).Ticks);
        await MissionCoinGranter.RetryUnpaidAsync(gameContext, now).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        UnpaidCoinGrantStore.Current.MakeAllDue();
        Interlocked.Exchange(ref this._nextCheckTicks, 0);
    }
}
