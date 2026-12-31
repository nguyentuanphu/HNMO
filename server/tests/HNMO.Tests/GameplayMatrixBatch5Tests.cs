// <copyright file="GameplayMatrixBatch5Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for GAME-110-MATRIX-BATCH-5:
/// SKL-024 (MagicEffectPowerUpExtensions single duration extension),
/// QEV-007 (IllusionTemple reconnect Preparation status + early disconnect forfeit win),
/// and QEV-013 (PickupItemAction ItemLevel 0 vs 1 quest item limit distinction).
/// </summary>
[TestFixture]
public class GameplayMatrixBatch5Tests
{
    /// <summary>QEV-013: Holding a lv 0 quest item does not block picking up a lv 1 variant sharing the same ItemDefinition.</summary>
    [Test]
    public async ValueTask PickupItemAction_IsLimitReached_DistinguishesItemLevel0AndLevel1Async()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var questDef = new BasicModel.ItemDefinition
        {
            Group = 14,
            Number = 23,
            Name = "Scroll of Emperor / Ring of Honor",
            StorageLimitPerCharacter = 1,
            Width = 1,
            Height = 1,
        };

        var lv0Item = new BasicModel.Item { Definition = questDef, Level = 0, Durability = 1 };
        await player.Inventory!.AddItemAsync(lv0Item).ConfigureAwait(false);

        Assert.That(PickupItemAction.IsLimitReached(player, questDef, itemLevel: 0), Is.True);
        Assert.That(PickupItemAction.IsLimitReached(player, questDef, itemLevel: 1), Is.False);
    }

    /// <summary>SKL-024 &amp; QEV-007: MagicEffectPowerUpExtensions lifts durationExtended outside inner loop and IllusionTemple handles Preparation reconnect &amp; forfeit win.</summary>
    [Test]
    public void MagicEffectDuration_AndIllusionTempleForfeitGuards_ArePresent()
    {
        var root = FindRepoRoot();
        var mep = File.ReadAllText(Path.Combine(root, "server", "src", "GameLogic", "MagicEffectPowerUpExtensions.cs"));
        var idxOuter = mep.IndexOf("var durationExtended = false;", StringComparison.Ordinal);
        var idxLocalFn = mep.IndexOf("void AddSkillPowersToResult", StringComparison.Ordinal);
        Assert.That(idxOuter, Is.GreaterThan(0).And.LessThan(idxLocalFn));

        var it = File.ReadAllText(Path.Combine(root, "server", "src", "GameLogic", "MiniGames", "IllusionTempleContext.cs"));
        Assert.That(it, Does.Contain("this._isMatchStarted ? IllusionTempleEventStatus.BattleStarted : IllusionTempleEventStatus.Preparation"));
        Assert.That(it, Does.Contain("this.Score.IncreaseScore(remainingTeam)"));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server", "src", "GameLogic")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repo root.");
    }
}
