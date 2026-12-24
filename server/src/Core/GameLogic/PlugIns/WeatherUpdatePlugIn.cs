// <copyright file="WeatherUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.World;

/// <summary>Changes the weather of each map now and then. Whoever comes onto a map is told its weather.</summary>
[Guid("3E702A15-653A-48EF-899C-4CDB2239A90C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WeatherUpdatePlugIn_Name), Description = nameof(PlugInResources.WeatherUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class WeatherUpdatePlugIn : IPeriodicTaskPlugIn, IObjectAddedToMapPlugIn
{
    private const int MinimumSeconds = 10;
    private const int MaximumSeconds = 20;
    private readonly ConditionalWeakTable<GameMap, Weather> _weathers = [];
    private readonly IRandomizer? _random;
    private int _forcedChanges;

    /// <summary>Initializes a new instance of the <see cref="WeatherUpdatePlugIn"/> class.</summary>
    public WeatherUpdatePlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="WeatherUpdatePlugIn"/> class with its own random source.</summary>
    /// <param name="random">The random source.</param>
    public WeatherUpdatePlugIn(IRandomizer random) => this._random = random;

    /// <inheritdoc />
    /// <remarks>Unconfirmed: each map has its own time, and its first weather comes with the first call.</remarks>
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var random = this._random ?? Rand.GetRandomizer();
        var now = gameContext.Clock.UtcNow;
        var isForced = Interlocked.Exchange(ref this._forcedChanges, 0) > 0;
        foreach (var map in gameContext.Maps.ToList())
        {
            if (!isForced && this._weathers.TryGetValue(map, out var weather) && now < weather.End)
            {
                continue;
            }

            weather = new((byte)random.NextInt(0, 3), (byte)random.NextInt(0, 10), now.AddSeconds(random.NextInt(MinimumSeconds, MaximumSeconds)));
            this._weathers.AddOrUpdate(map, weather);
            foreach (var player in map.GetObjects().OfType<Player>())
            {
                await ShowAsync(player, weather).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void ForceStart() => Interlocked.Increment(ref this._forcedChanges);

    /// <inheritdoc />
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
        => addedObject is Player player && this._weathers.TryGetValue(map, out var weather) ? ShowAsync(player, weather) : default;

    private static ValueTask ShowAsync(Player player, Weather weather)
        => player.InvokeViewPlugInAsync<IWeatherStatusUpdatePlugIn>(x => x.ShowWeatherAsync(weather.Kind, weather.Variation));

    private sealed record Weather(byte Kind, byte Variation, DateTime End);
}
