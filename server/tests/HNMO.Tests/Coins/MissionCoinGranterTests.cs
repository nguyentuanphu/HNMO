// <copyright file="MissionCoinGranterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Coins;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Persistence;

/// <summary>
/// Verifies that <see cref="MissionCoinGranter.GrantRewardAsync(IGameContext, CoinGrant, string?)"/> grants zero coins
/// when the cash shop is off, and grants the expected coins when the cash shop is on.
/// </summary>
[TestFixture]
public class MissionCoinGranterTests
{
    /// <summary>
    /// When the cash shop feature plug-in is absent or deactivated, <see cref="MissionCoinGranter.GrantRewardAsync(IGameContext, CoinGrant, string?)"/>
    /// returns <c>false</c>, records no coin grants, and leaves every account coin balance at <c>0</c>.
    /// </summary>
    /// <param name="registerInactivePlugIn">Whether to register an inactive <see cref="CashShopFeaturePlugIn"/> instead of leaving it absent.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task GrantRewardAsyncGivesZeroCoinsWhenCashShopIsOffAsync(bool registerInactivePlugIn)
    {
        var player = await CreatePlayerWithPersistedAccountAsync("classic-mission-user").ConfigureAwait(false);
        try
        {
            if (registerInactivePlugIn)
            {
                player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, isActive: false);
            }

            Assert.That(MissionCoinGranter.CoinRewardsAllowed(player.GameContext), Is.False);

            var grant = new CoinGrant("classic-mission-user", CashShopCoinType.WCoinC, 75, "Daily mission reward", "i307-cashshop-off");
            var granted = await MissionCoinGranter.GrantRewardAsync(player.GameContext, grant).ConfigureAwait(false);

            Assert.That(granted, Is.False);
            Assert.That(player.Account!.WCoinC, Is.Zero);
            Assert.That(player.Account.WCoinP, Is.Zero);
            Assert.That(player.Account.GoblinPoints, Is.Zero);

            using var verifyContext = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
            Assert.That(await verifyContext.GetCashShopCoinGrantByReferenceAsync(grant.Reference).ConfigureAwait(false), Is.Null);
            Assert.That(await verifyContext.GetPendingCashShopCoinGrantsAsync(player.Account.GetId()).ConfigureAwait(false), Is.Empty);

            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
            Assert.That(player.Account.WCoinC, Is.Zero);
            Assert.That(player.Account.WCoinP, Is.Zero);
            Assert.That(player.Account.GoblinPoints, Is.Zero);
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
            await ((GameContext)player.GameContext).DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Negative control: with the cash shop active, <see cref="MissionCoinGranter.GrantRewardAsync(IGameContext, CoinGrant, string?)"/>
    /// records the grant and credits the coins to the player's account.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GrantRewardAsyncCreditsCoinsWhenCashShopIsOnAsync()
    {
        var player = await CreatePlayerWithPersistedAccountAsync("s6-mission-user").ConfigureAwait(false);
        try
        {
            player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, isActive: true);

            Assert.That(MissionCoinGranter.CoinRewardsAllowed(player.GameContext), Is.True);

            var grant = new CoinGrant("s6-mission-user", CashShopCoinType.WCoinC, 75, "Daily mission reward", "i307-cashshop-on");
            var granted = await MissionCoinGranter.GrantRewardAsync(player.GameContext, grant).ConfigureAwait(false);

            Assert.That(granted, Is.True);

            using var verifyContext = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
            var stored = await verifyContext.GetCashShopCoinGrantByReferenceAsync(grant.Reference).ConfigureAwait(false);
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.Amount, Is.EqualTo(75));
            Assert.That(stored.CoinType, Is.EqualTo(CashShopCoinType.WCoinC));

            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
            Assert.That(player.Account!.WCoinC, Is.EqualTo(75));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
            await ((GameContext)player.GameContext).DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async ValueTask<Player> CreatePlayerWithPersistedAccountAsync(string loginName)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        using var setupContext = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var account = setupContext.CreateNew<Account>();
        account.LoginName = loginName;
        await setupContext.SaveChangesAsync().ConfigureAwait(false);
        player.Account = account;
        return player;
    }
}
