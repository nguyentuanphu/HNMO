// <copyright file="WanderingMerchantsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WanderingMerchants;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;

/// <summary>Lets merchants move from place to place.</summary>
/// <remarks>
/// A merchant with a single place never comes, as in the old server. Unconfirmed: the timetable and forced starts have no meaning
/// here, and a merchant leaves even while somebody trades with it.
/// </remarks>
[Guid("8B2CD316-C4B0-452F-8C7D-CE696356D437")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WanderingMerchantsPlugIn_Name), Description = nameof(PlugInResources.WanderingMerchantsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class WanderingMerchantsPlugIn : PeriodicTaskBasePlugIn<WanderingMerchantsConfiguration, WanderingMerchantsState>
{
    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(10);

    private readonly IRandomizer? _random;

    /// <summary>Initializes a new instance of the <see cref="WanderingMerchantsPlugIn"/> class.</summary>
    public WanderingMerchantsPlugIn()
        : this(null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="WanderingMerchantsPlugIn"/> class.</summary>
    /// <param name="random">The random source; by default the static one.</param>
    public WanderingMerchantsPlugIn(IRandomizer? random) => this._random = random;

    private IRandomizer Random => this._random ?? Rand.GetRandomizer();

    /// <inheritdoc />
    public override object CreateDefaultConfig() => WanderingMerchantsConfiguration.Default;

    /// <inheritdoc />
    public override async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var now = gameContext.Clock.UtcNow;
        if (!this.IsEnabledOn(gameContext) || this.GetState(gameContext) is not { } state || now < state.NextRunUtc)
        {
            return;
        }

        (state.LastRunUtc, state.NextRunUtc) = (now, now + this.Settings.TaskDuration);
        foreach (var merchant in state.Merchants)
        {
            if (now >= merchant.NextWanderingAt)
            {
                if (merchant.PossibleSpawns.Count > 1)
                {
                    await this.MoveAsync(gameContext, merchant, now).ConfigureAwait(false);
                }
                else
                {
                    var min = (int)this.Settings.MinimumSpawnDuration.TotalMinutes;
                    var max = (int)this.Settings.MaximumSpawnDuration.TotalMinutes;
                    merchant.NextWanderingAt = now + TimeSpan.FromMinutes(Math.Min(min, max));
                }
            }
        }
    }

    /// <inheritdoc />
    protected override WanderingMerchantsState CreateState(IGameContext gameContext)
    {
        var first = gameContext.Clock.UtcNow + FirstDelay;
        return new(
            gameContext,
            [
                .. gameContext.Configuration.Maps
                    .Where(x => x.IsActive)
                    .SelectMany(x => x.MonsterSpawns)
                    .Where(x => x is { SpawnTrigger: SpawnTrigger.Wandering, MonsterDefinition.IsActive: true })
                    .GroupBy(x => x.MonsterDefinition!)
                    .Select(x => new MerchantSpawnState([.. x], first)),
            ]);
    }

    private async ValueTask MoveAsync(GameContext gameContext, MerchantSpawnState merchant, DateTime now)
    {
        foreach (var npc in merchant.Merchants)
        {
            (npc as IDisposable)?.Dispose();
            await npc.CurrentMap.RemoveAsync(npc).ConfigureAwait(false);
        }

        merchant.Merchants.Clear();
        var places = merchant.PossibleSpawns.Where(x => x != merchant.SpawnArea).ToList();
        var place = places[this.Random.NextInt(0, places.Count)];
        merchant.SpawnArea = place;
        if (place.GameMap is { } definition && await gameContext.GetMapAsync(definition).ConfigureAwait(false) is { } map)
        {
            await gameContext.MapInitializer.InitializeSpawnAsync(map, place, null, merchant.Merchants.Add).ConfigureAwait(false);
        }

        merchant.NextWanderingAt = this.NextWanderingTime(now);
    }

    private DateTime NextWanderingTime(DateTime now)
    {
        var minMinutes = (int)this.Settings.MinimumSpawnDuration.TotalMinutes;
        var maxMinutes = (int)this.Settings.MaximumSpawnDuration.TotalMinutes;
        if (minMinutes > maxMinutes)
        {
            (minMinutes, maxMinutes) = (maxMinutes, minMinutes);
        }

        var minutes = minMinutes == maxMinutes ? minMinutes : this.Random.NextInt(minMinutes, maxMinutes);
        return now + TimeSpan.FromMinutes(minutes);
    }
}
