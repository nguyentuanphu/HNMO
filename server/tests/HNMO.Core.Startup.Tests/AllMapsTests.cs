// <copyright file="AllMapsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameServer;
using HNMO.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>A map is only made when somebody needs it. Here all maps of the real rows are made, so that no problem waits for its first visitor.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class AllMapsTests
{
    /// <summary>Everybody who is always there comes to each map which the realm has, and nothing is logged.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task EachMapIsMadeAsync(string season)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            var game = realm.Services.GetRequiredService<IServerProvider>().Servers.OfType<GameServer>().Select(x => x.Context).Single(x => x.Id == 0);
            var incomplete = new List<string>();
            foreach (var definition in game.Configuration.Maps)
            {
                var map = await game.GetMapAsync(definition).ConfigureAwait(false);
                if (map is null || !definition.IsActive)
                {
                    // A realm can do without a map.
                    Assert.That(map is not null, Is.EqualTo(definition.IsActive), $"Map {definition.Number}");
                    continue;
                }

                var present = map.GetObjects().OfType<NonPlayerCharacter>().Select(x => x.Definition.Number).ToHashSet();
                incomplete.AddRange(definition.MonsterSpawns
                    .Where(x => x is { SpawnTrigger: SpawnTrigger.Automatic, Quantity: > 0, MonsterDefinition: { IsActive: true, ObjectKind: not NpcObjectKind.SoccerBall } } && !present.Contains(x.MonsterDefinition.Number))
                    .Select(x => $"{x.MonsterDefinition!.Number} at map {definition.Number}"));
            }

            Assert.That(incomplete.Distinct(), Is.Empty);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }
}
