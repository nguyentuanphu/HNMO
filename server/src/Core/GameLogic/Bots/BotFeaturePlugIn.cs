// <copyright file="BotFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Has the settings of the bots, and lets them come and go.</summary>
[Guid("6F3A2B91-7C4E-4D88-9A1F-2E5C0B7A4D63")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BotFeaturePlugIn_Name), Description = nameof(PlugInResources.BotFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BotFeaturePlugIn : IFeaturePlugIn, IPeriodicTaskPlugIn, ISupportCustomConfiguration<BotConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly ConditionalWeakTable<IGameContext, BotLifeCycle> _lifeCycles = [];
    private int _forcedStarts;

    /// <inheritdoc />
    public BotConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets an optional host-level hard cap on active bots.</summary>
    public int? BotLimit { get; set; }

    /// <summary>Gets the settings of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The settings; <c>null</c> if there are none.</returns>
    public static BotConfiguration? GetConfiguration(IGameContext gameContext) => gameContext.PlugInManager.GetActivePlugInsOf<IFeaturePlugIn>().OfType<BotFeaturePlugIn>().FirstOrDefault()?.Configuration;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new BotConfiguration();

    /// <summary>Gets what knows the bots of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The manager.</returns>
    public BotManager GetManager(GameContext gameContext) => this.GetLifeCycle(gameContext).Manager;

    /// <summary>Determines whether bots of a running game are just coming or going.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>true</c>, if they are. The next calls of the task do nothing meanwhile.</returns>
    public bool IsBusy(GameContext gameContext) => this.GetLifeCycle(gameContext).IsBusy;

    /// <inheritdoc />
    /// <remarks>What takes time goes on without the caller.</remarks>
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var lifeCycle = this.GetLifeCycle(gameContext);
        lifeCycle.BotLimit = this.BotLimit;
        return lifeCycle.PulseAsync(this.Configuration ??= new(), Volatile.Read(ref this._forcedStarts));
    }

    /// <inheritdoc />
    /// <remarks>It only matters before the bots of a game have come for the first time.</remarks>
    public void ForceStart() => Interlocked.Increment(ref this._forcedStarts);

    private BotLifeCycle GetLifeCycle(GameContext gameContext) => this._lifeCycles.GetValue(gameContext, x => new((GameContext)x, Volatile.Read(ref this._forcedStarts)));
}
