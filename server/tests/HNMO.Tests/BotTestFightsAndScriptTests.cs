// <copyright file="BotTestFightsAndScriptTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Unit tests for <see cref="BotTestFights"/> and <see cref="BotTestScript"/>.
/// </summary>
[TestFixture]
public sealed class BotTestFightsAndScriptTests
{
    /// <summary>Verifies <see cref="BotTestFights.FindGround"/> throws when no home map has walkable non-safezone ground.</summary>
    [Test]
    public void FindGround_NoWalkableGround_ThrowsInvalidOperationException()
    {
        var world = CreateWorld(walkable: false);

        Assert.Throws<InvalidOperationException>(() => BotTestFights.FindGround(world));
    }

    /// <summary>Verifies <see cref="BotTestFights.FindGround"/>, <see cref="BotTestFights.GetReport"/>, and <see cref="BotTestFights.PlayAsync"/> with pre-cancelled token.</summary>
    [Test]
    public async Task BotTestFights_FindGroundAndReport_SucceedsAsync()
    {
        var world = CreateWorld(walkable: true);
        var ground = BotTestFights.FindGround(world);
        var settings = new BotTestSettings([16, 0], 1, 100, null, TimeSpan.FromMinutes(10), BotTestParts.Pairs);
        var participants = new[]
        {
            new BotTestParticipant("Dark Knight") { CharacterName = "BotA" },
            new BotTestParticipant("Dark Wizard") { CharacterName = "BotB" },
        };
        var fights = new BotTestFights(world, participants, settings, ground);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await fights.PlayAsync(cts.Token).ConfigureAwait(false);
        var report = fights.GetReport();

        Assert.Multiple(() =>
        {
            Assert.That(ground.Places, Is.Not.Empty);
            Assert.That(report, Has.Count.EqualTo(1));
            Assert.That(report[0].FirstClass, Is.EqualTo("Dark Knight"));
            Assert.That(report[0].SecondClass, Is.EqualTo("Dark Wizard"));
            Assert.That(report[0].Planned, Is.EqualTo(settings.FightsPerPair));
        });
    }

    /// <summary>Verifies <see cref="BotTestScript.PlayAsync"/> with disabled parts and <see cref="BotTestScript.PauseAsync"/> on non-free bot.</summary>
    [Test]
    public async Task BotTestScript_PlayWithNoPartsAndPauseNullBot_HandlesCleanlyAsync()
    {
        var world = CreateWorld(walkable: true, parts: BotTestParts.None);
        var participants = new[] { new BotTestParticipant("Dark Knight") { CharacterName = "BotA" } };
        var script = new BotTestScript(world, participants, TimeSpan.FromMinutes(10));

        await script.PlayAsync(TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
        var pause = await BotTestScript.PauseAsync(null!, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(pause, Is.Null);
            Assert.That(world.Problems.Problems.Any(p => p.Source == nameof(BotTestParts.Trade)), Is.False);
        });
    }

    private static BotTestWorld CreateWorld(bool walkable, BotTestParts parts = BotTestParts.Pairs)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var ctx = persistence.CreateNewContext();
        var config = ctx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        var mapDef = ctx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.IsActive = true;
        var terrain = new byte[(256 * 256) + 3];
        if (walkable)
        {
            for (var x = 10; x < 100; x++)
            {
                for (var y = 10; y < 100; y++)
                {
                    terrain[3 + (y * 256) + x] = 0;
                }
            }
        }
        else
        {
            Array.Fill<byte>(terrain, 4, 3, 256 * 256); // Safezone/NoWalk everywhere
        }

        mapDef.TerrainData = terrain;
        config.Maps.Add(mapDef);

        var dk = ctx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
        dk.Number = 16;
        dk.Name = "Dark Knight";
        dk.IsActive = true;
        dk.CanGetCreated = true;
        dk.HomeMap = mapDef;
        config.CharacterClasses.Add(dk);

        var dw = ctx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
        dw.Number = 0;
        dw.Name = "Dark Wizard";
        dw.IsActive = true;
        dw.CanGetCreated = true;
        dw.HomeMap = mapDef;
        config.CharacterClasses.Add(dw);

        var world = BotTestWorld.Create(config, persistence, speed: 1);
        world.Parts = parts;
        return world;
    }
}
