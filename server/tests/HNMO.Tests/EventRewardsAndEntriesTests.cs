// <copyright file="EventRewardsAndEntriesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.NPC;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Targeted tests for Row N32 ("event rewards and entries", <c>09-main-findings.md</c> points 6, 7, 8, 10, 13, 14).
/// </summary>
[TestFixture]
public class EventRewardsAndEntriesTests
{
    /// <summary>Point 10: When a winner is already reserved in Blood Castle, a second player talking to the Archangel receives EventFinished and keeps their weapon.</summary>
    [Test]
    public async ValueTask BloodCastle_WhenWinnerReserved_SecondHandInDoesNotRemoveWeaponAsync()
    {
        var bc = (BloodCastleContext)RuntimeHelpers.GetUninitializedObject(typeof(BloodCastleContext));
        var winner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var second = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        var shownDialog = new List<(byte Category, byte Number)>();
        var dialogView = Mock.Get(second.ViewPlugIns.GetPlugIn<IShowDialogPlugIn>()!);
        dialogView
            .Setup(v => v.ShowDialogAsync(It.IsAny<byte>(), It.IsAny<byte>()))
            .Callback<byte, byte>((cat, num) => shownDialog.Add((cat, num)))
            .Returns(ValueTask.CompletedTask);

        var winnerField = typeof(BloodCastleContext).GetField("_winner", BindingFlags.Instance | BindingFlags.NonPublic)!;
        winnerField.SetValue(bc, winner);

        await bc.TalkToNpcArchangelAsync(second).ConfigureAwait(false);

        Assert.That(shownDialog, Has.Count.EqualTo(1));
        Assert.That(shownDialog[0].Number, Is.EqualTo(46)); // DialogNumber.EventFinished
        Assert.That(winnerField.GetValue(bc), Is.SameAs(winner));
    }

    /// <summary>Point 10: Verify BloodCastleContext reserves _winner via Interlocked.CompareExchange before removing the quest item.</summary>
    [Test]
    public void BloodCastle_SourceReservesWinnerBeforeQuestItemRemoval()
    {
        var path = FindRepoFile("server", "src", "GameLogic", "MiniGames", "BloodCastleContext.cs");
        var src = File.ReadAllText(path);
        var reserveIdx = src.IndexOf("Interlocked.CompareExchange(ref this._winner, player, null)", StringComparison.Ordinal);
        var removeIdx = src.IndexOf("TryRemoveQuestItemFromPlayerAsync(player)", StringComparison.Ordinal);
        var revertIdx = src.IndexOf("Interlocked.CompareExchange(ref this._winner, null, player)", StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(reserveIdx, Is.GreaterThan(0), "Winner must be reserved with Interlocked.CompareExchange.");
            Assert.That(removeIdx, Is.GreaterThan(reserveIdx), "Winner reservation must happen before quest item removal.");
            Assert.That(revertIdx, Is.GreaterThan(removeIdx), "Winner reservation must revert if quest item removal fails.");
        });
    }

    /// <summary>Point 6: Verify Imperial Guardian fallback ticket path runs inside persistence lock, enters first, and only consumes when entry succeeds.</summary>
    [Test]
    public void ImperialGuardian_FallbackTicketConsumedOnlyAfterSuccessfulEntryInsideLock()
    {
        var path = FindRepoFile("server", "src", "GameLogic", "PlayerActions", "MiniGames", "EnterImperialGuardianAction.cs");
        var src = File.ReadAllText(path);
        var lockIdx = src.IndexOf("RunPersistenceExclusiveAsync", StringComparison.Ordinal);
        var enterIdx = src.IndexOf("TryEnterMiniGameAsync(player, MiniGameType.ImperialGuardian, day, UndefinedTicketSlot)", StringComparison.Ordinal);
        var checkIdx = src.IndexOf("if (player.CurrentMiniGame is ImperialGuardianContext)", StringComparison.Ordinal);
        var useIdx = src.IndexOf("MiniGameTickets.UseAsync(player, currentTicket)", StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(lockIdx, Is.GreaterThan(0));
            Assert.That(enterIdx, Is.GreaterThan(lockIdx));
            Assert.That(checkIdx, Is.GreaterThan(enterIdx));
            Assert.That(useIdx, Is.GreaterThan(checkIdx), "Fallback ticket must only be consumed after entry succeeds inside the lock.");
        });
    }

    /// <summary>Point 7: Verify Crywolf delivers hero rewards at battle end (not delayed to EndCycleAsync) into bag or Gremory Case.</summary>
    [Test]
    public void Crywolf_HeroRewardsDeliveredAtBattleEndWithBagAndGremoryFallback()
    {
        var path = FindRepoFile("server", "src", "GameLogic", "Crywolf", "CrywolfContext.cs");
        var src = File.ReadAllText(path);
        var endCycleIdx = src.IndexOf("private async ValueTask EndCycleAsync()", StringComparison.Ordinal);
        var battleHeroRewardIdx = src.IndexOf("await this.DropRewardAsync(hero).ConfigureAwait(false);", StringComparison.Ordinal);
        var gremoryIdx = src.IndexOf("GremoryCaseStore.AddAsync", StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(endCycleIdx, Is.GreaterThan(0));
            Assert.That(battleHeroRewardIdx, Is.GreaterThan(0));
            Assert.That(battleHeroRewardIdx, Is.LessThan(endCycleIdx), "Hero rewards must be delivered during battle end before EndCycleAsync.");
            Assert.That(gremoryIdx, Is.GreaterThan(0), "Crywolf reward must fall back to durable Gremory Case delivery.");
        });
    }

    /// <summary>Point 8: Castle Siege tribute withdrawal must return false and leave Zen/TributeMoney unchanged when the player cannot fit the Zen.</summary>
    [Test]
    public async ValueTask CastleSiege_TributeWithdrawRejectsWhenZenDoesNotFitAsync()
    {
        var context = (CastleSiegeContext)RuntimeHelpers.GetUninitializedObject(typeof(CastleSiegeContext));
        var siegeData = new BasicModel.CastleSiegeData { TributeMoney = 500_000 };
        typeof(CastleSiegeContext).GetProperty(nameof(CastleSiegeContext.SiegeData))!
            .SetValue(context, siegeData);

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = 2_000_000_000;
        player.SelectedCharacter!.Inventory!.Money = 2_000_000_000 - 10;
        var beforeMoney = player.Money;

        var ok = await context.TryWithdrawTributeAtomicallyAsync(player, 100_000).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(siegeData.TributeMoney, Is.EqualTo(500_000));
            Assert.That(player.Money, Is.EqualTo(beforeMoney));
        });
    }

    /// <summary>Point 8: A refused tribute save must revert both SiegeData and persistentData and detach persistentData from the player context.</summary>
    [Test]
    public async ValueTask CastleSiege_TributeWithdrawRevertsPersistentRowAndDetachesAsync()
    {
        var context = (CastleSiegeContext)RuntimeHelpers.GetUninitializedObject(typeof(CastleSiegeContext));
        var siegeData = new BasicModel.CastleSiegeData { TributeMoney = 500_000 };
        typeof(CastleSiegeContext).GetProperty(nameof(CastleSiegeContext.SiegeData))!
            .SetValue(context, siegeData);

        var persistentRow = new BasicModel.CastleSiegeData { TributeMoney = 500_000 };
        var playerContext = new Mock<HNMO.Persistence.IPlayerContext>();
        playerContext
            .Setup(c => c.GetByIdAsync<CastleSiegeData>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(persistentRow);
        playerContext
            .Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated refused save"));
        playerContext.Setup(c => c.Detach(It.IsAny<object>())).Returns(true);

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var persistenceField = typeof(Player).GetField("<PersistenceContext>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? typeof(Player).GetField("_persistenceContext", BindingFlags.Instance | BindingFlags.NonPublic)!;
        persistenceField.SetValue(player, playerContext.Object);

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.TryWithdrawTributeAtomicallyAsync(player, 100_000).ConfigureAwait(false));

        Assert.Multiple(() =>
        {
            Assert.That(siegeData.TributeMoney, Is.EqualTo(500_000));
            Assert.That(persistentRow.TributeMoney, Is.EqualTo(500_000));
            Assert.That(player.Money, Is.EqualTo(0));
            playerContext.Verify(c => c.Detach(persistentRow), Times.Once);
        });
    }

    /// <summary>Point 13: Arena Guild War StartAsync cancels when either guild drops below GuildWarMinMembers between planning and start.</summary>
    [Test]
    public void ArenaGuildWar_StartReChecksMinimumMembers()
    {
        var path = FindRepoFile("server", "src", "GameLogic", "PlugIns", "Arena", "ArenaGuildWar.cs");
        var src = File.ReadAllText(path);

        Assert.That(
            src,
            Does.Contain("playersA.Count < cfg.GuildWarMinMembers || playersB.Count < cfg.GuildWarMinMembers"));
    }

    /// <summary>Point 14: Player leave and failed-teardown paths must check the bool returned by SaveProgressAsync and log an error when refused.</summary>
    [Test]
    public void Player_FinalSavePathsCheckReturnValueAndLogError()
    {
        var path = FindRepoFile("server", "src", "GameLogic", "Player.cs");
        var src = File.ReadAllText(path);

        Assert.Multiple(() =>
        {
            Assert.That(src, Does.Contain("The final save after a failed teardown was refused for player {Player}."));
            Assert.That(src, Does.Contain("The final save when leaving the game was refused. Player: {player}"));
        });
    }

    private static string FindRepoFile(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. relativeParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeParts)} from {TestContext.CurrentContext.TestDirectory}.");
    }
}
