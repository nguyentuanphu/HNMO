// <copyright file="WanderingMerchantsPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.WanderingMerchants;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for <see cref="WanderingMerchantsPlugIn"/>.
/// </summary>
[TestFixture]
public class WanderingMerchantsPlugInTests
{
    /// <summary>
    /// Verifies that <see cref="WanderingMerchantsPlugIn.PickNextDelayMinutes"/> handles normal, equal, negative,
    /// and inverted (minimum greater than maximum) durations without throwing.
    /// </summary>
    [Test]
    public void PickNextDelayMinutesHandlesInvertedAndEqualBounds()
    {
        Assert.Multiple(() =>
        {
            Assert.That(WanderingMerchantsPlugIn.PickNextDelayMinutes(TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(180), (min, max) => min + 10), Is.EqualTo(70));
            Assert.That(WanderingMerchantsPlugIn.PickNextDelayMinutes(TimeSpan.FromMinutes(180), TimeSpan.FromMinutes(60), (min, max) =>
            {
                Assert.That(min, Is.EqualTo(60));
                Assert.That(max, Is.EqualTo(180));
                return 90;
            }), Is.EqualTo(90));
            Assert.That(WanderingMerchantsPlugIn.PickNextDelayMinutes(TimeSpan.FromMinutes(45), TimeSpan.FromMinutes(45), (_, _) => throw new AssertionException("Should not call RNG when bounds are equal.")), Is.EqualTo(45));
            Assert.That(WanderingMerchantsPlugIn.PickNextDelayMinutes(TimeSpan.FromMinutes(-5), TimeSpan.FromMinutes(-10), (_, _) => throw new AssertionException("Should not call RNG when both clamp to 0.")), Is.EqualTo(0));
        });
    }

    /// <summary>
    /// Verifies that when a wandering merchant has only one possible spawn area and is already standing there,
    /// <see cref="WanderingMerchantsPlugIn"/> still renews <see cref="MerchantSpawnState.NextWanderingAt"/> instead of
    /// staying due on every tick.
    /// </summary>
    [Test]
    public async Task SingleSpawnAreaRenewsNextWanderingAtAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var map = player.CurrentMap!;
        var merchantDef = new BasicModel.MonsterDefinition { Number = 248, Designation = "Wandering Merchant" };
        var spawnArea = new BasicModel.MonsterSpawnArea
        {
            MonsterDefinition = merchantDef,
            GameMap = map.Definition,
            X1 = 10,
            X2 = 10,
            Y1 = 10,
            Y2 = 10,
            Quantity = 1,
        };
        var existingMerchant = new NonPlayerCharacter(spawnArea, merchantDef, map);
        existingMerchant.Initialize();

        var plugin = new WanderingMerchantsPlugIn
        {
            Configuration = new WanderingMerchantsConfiguration
            {
                MinimumSpawnDuration = TimeSpan.FromMinutes(90),
                MaximumSpawnDuration = TimeSpan.FromMinutes(60),
            },
        };
        var state = new WanderingMerchantsState(gameContext);
        var merchantState = new MerchantSpawnState(merchantDef, [spawnArea])
        {
            Merchant = existingMerchant,
            NextWanderingAt = DateTime.UtcNow.AddMinutes(-5),
        };
        var before = DateTime.UtcNow;

        var onStarted = typeof(WanderingMerchantsPlugIn).GetMethod("HandleMerchantAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await ((Task)onStarted.Invoke(plugin, [state, merchantState])!).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(merchantState.Merchant, Is.SameAs(existingMerchant));
            Assert.That(merchantState.NextWanderingAt, Is.GreaterThanOrEqualTo(before.AddMinutes(59)));
            Assert.That(merchantState.NextWanderingAt, Is.LessThanOrEqualTo(DateTime.UtcNow.AddMinutes(91)));
        });
    }
}
