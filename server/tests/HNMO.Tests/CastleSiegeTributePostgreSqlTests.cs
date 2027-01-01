// <copyright file="CastleSiegeTributePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Real PostgreSQL tests for <see cref="CastleSiegeContext.TryWithdrawTributeAtomicallyAsync"/>.
/// Set <c>HNMO_TEST_POSTGRES</c> to run them.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class CastleSiegeTributePostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>
    /// Verifies that withdrawing tribute, receiving taxes through a separate persistence context, and withdrawing
    /// the same amount again leaves both the treasury and the player's Zen matching in the database.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WithdrawTaxesWithdrawAgainReadsFreshDbValuesAsync()
    {
        this.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var siege = await this.CreateInitializedSiegeContextAsync(player.GameContext, initialTribute: 10_000).ConfigureAwait(false);

        Assert.That(await siege.TryWithdrawTributeAtomicallyAsync(player, 3_000).ConfigureAwait(false), Is.True);
        Assert.That(siege.SiegeData.TributeMoney, Is.EqualTo(7_000));
        Assert.That(player.Money, Is.EqualTo(StartMoney + 3_000));

        // Taxes arrive through a separate persistence context while the player stays logged in.
        using (var otherContext = this.ContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.Configuration))
        {
            var otherRow = await otherContext.GetByIdAsync<CastleSiegeData>(siege.SiegeData.Id).ConfigureAwait(false);
            Assert.That(otherRow, Is.Not.Null);
            otherRow!.TributeMoney += 3_000;
            await otherContext.SaveChangesAsync().ConfigureAwait(false);
            siege.SiegeData.TributeMoney = otherRow.TributeMoney;
        }

        Assert.That(await siege.TryWithdrawTributeAtomicallyAsync(player, 3_000).ConfigureAwait(false), Is.True);

        var (dbTribute, dbMoney) = await this.ReadTributeAndMoneyFromFreshContextAsync(siege.SiegeData.Id, player.SelectedCharacter!.Id).ConfigureAwait(false);
        Assert.That(dbTribute, Is.EqualTo(7_000));
        Assert.That(dbMoney, Is.EqualTo(StartMoney + 6_000));
    }

    /// <summary>
    /// Verifies that a refused tribute withdrawal reverts both the in-memory and tracked row state and detaches
    /// <see cref="CastleSiegeData"/>, so the player's next normal save does not write the reduced tribute amount.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RefusedSaveFollowedByNormalSaveKeepsDbConsistentAsync()
    {
        this.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var siege = await this.CreateInitializedSiegeContextAsync(player.GameContext, initialTribute: 10_000).ConfigureAwait(false);

        player.SuspectReconciler = static () => ValueTask.FromResult(false);
        try
        {
            Assert.That(await siege.TryWithdrawTributeAtomicallyAsync(player, 4_000).ConfigureAwait(false), Is.False);
            Assert.That(siege.SiegeData.TributeMoney, Is.EqualTo(10_000));
            Assert.That(player.Money, Is.EqualTo(StartMoney));
        }
        finally
        {
            player.SuspectReconciler = null;
        }

        // A later normal save of the player must save their Zen without reducing the castle treasury.
        player.Money = StartMoney + 123;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var (dbTribute, dbMoney) = await this.ReadTributeAndMoneyFromFreshContextAsync(siege.SiegeData.Id, player.SelectedCharacter!.Id).ConfigureAwait(false);
        Assert.That(dbTribute, Is.EqualTo(10_000));
        Assert.That(dbMoney, Is.EqualTo(StartMoney + 123));
    }

    /// <summary>
    /// Verifies that after a refused tribute withdrawal, a tribute change written by another persistence context
    /// survives a later normal player save because <see cref="CastleSiegeData"/> was detached from the player context.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RefusedSaveThenForeignTributeChangeThenNormalSavePreservesForeignChangeAsync()
    {
        this.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var siege = await this.CreateInitializedSiegeContextAsync(player.GameContext, initialTribute: 10_000).ConfigureAwait(false);

        player.SuspectReconciler = static () => ValueTask.FromResult(false);
        try
        {
            Assert.That(await siege.TryWithdrawTributeAtomicallyAsync(player, 4_000).ConfigureAwait(false), Is.False);
            Assert.That(siege.SiegeData.TributeMoney, Is.EqualTo(10_000));
            Assert.That(player.Money, Is.EqualTo(StartMoney));
        }
        finally
        {
            player.SuspectReconciler = null;
        }

        // Another context modifies tribute while the player stays logged in.
        using (var otherContext = this.ContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.Configuration))
        {
            var otherRow = await otherContext.GetByIdAsync<CastleSiegeData>(siege.SiegeData.Id).ConfigureAwait(false);
            Assert.That(otherRow, Is.Not.Null);
            otherRow!.TributeMoney = 12_500;
            Assert.That(await otherContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        // A later normal save of the player must save their Zen without overwriting the foreign tribute change.
        player.Money = StartMoney + 123;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var (dbTribute, dbMoney) = await this.ReadTributeAndMoneyFromFreshContextAsync(siege.SiegeData.Id, player.SelectedCharacter!.Id).ConfigureAwait(false);
        Assert.That(dbTribute, Is.EqualTo(12_500));
        Assert.That(dbMoney, Is.EqualTo(StartMoney + 123));
    }

    /// <inheritdoc />
    protected override async Task CreateInitialDataAsync()
    {
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(this.ContextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
    }

    private async Task<CastleSiegeContext> CreateInitializedSiegeContextAsync(IGameContext gameContext, long initialTribute)
    {
        Assert.That(this.Configuration.CastleSiegeConfiguration, Is.Not.Null);
        var siege = new CastleSiegeContext(gameContext, this.Configuration.CastleSiegeConfiguration!);
        await siege.InitializeAsync(DateTime.UtcNow).ConfigureAwait(false);

        using (var setupContext = this.ContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.Configuration))
        {
            var row = await setupContext.GetByIdAsync<CastleSiegeData>(siege.SiegeData.Id).ConfigureAwait(false);
            Assert.That(row, Is.Not.Null);
            row!.TributeMoney = initialTribute;
            await setupContext.SaveChangesAsync().ConfigureAwait(false);
        }

        siege.SiegeData.TributeMoney = initialTribute;
        return siege;
    }

    private async Task<(long TributeMoney, int PlayerMoney)> ReadTributeAndMoneyFromFreshContextAsync(Guid siegeDataId, Guid characterId)
    {
        using var siegeContext = this.ContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.Configuration);
        var siegeRow = await siegeContext.GetByIdAsync<CastleSiegeData>(siegeDataId).ConfigureAwait(false);
        using var playerContext = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var characterRow = await playerContext.GetByIdAsync<Character>(characterId).ConfigureAwait(false);
        Assert.That(siegeRow, Is.Not.Null);
        Assert.That(characterRow?.Inventory, Is.Not.Null);
        return (siegeRow!.TributeMoney, characterRow!.Inventory!.Money);
    }
}
