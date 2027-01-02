// <copyright file="BotCrowdPatternTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Text.Json;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Tests that the number of bots follows the pattern and the peak hours which the host saves.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BotCrowdPatternTests
{
    private static readonly TimeZoneInfo HostZone = TimeZoneInfo.CreateCustomTimeZone("Host", TimeSpan.FromHours(7), "Host", "Host");

    /// <summary>All bots in the peak hours, a part in the others, fewer with many players, never more than the host allows.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="start">The start of the peak hours.</param>
    /// <param name="end">Their end.</param>
    /// <param name="hour">The hour.</param>
    /// <param name="players">The real players.</param>
    /// <param name="places">The places of the server.</param>
    /// <param name="expected">The expected number of 100 bots.</param>
    [TestCase(BotPopulationPresetId.FreshLaunch, 18, 23, 17, 0, 1000, 45)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 18, 23, 18, 0, 1000, 100)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 18, 23, 22, 0, 1000, 100)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 18, 23, 23, 0, 1000, 45)]
    [TestCase(BotPopulationPresetId.EndgamePvpBoss, 18, 23, 3, 0, 1000, 65)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 20, 2, 1, 0, 1000, 100)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 20, 2, 2, 0, 1000, 45)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 20, 0, 23, 0, 1000, 100)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 20, 0, 0, 0, 1000, 45)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 5, 5, 4, 0, 1000, 100)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 18, 23, 20, 30, 1000, 70)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 18, 23, 20, 900, 1000, 22)]
    [TestCase(BotPopulationPresetId.FreshLaunch, 18, 23, 20, 0, 100, 60)]
    [TestCase((BotPopulationPresetId)99, 18, 23, 3, 0, 1000, 55)]
    public void TargetFollowsThePattern(BotPopulationPresetId pattern, int start, int end, int hour, int players, int places, int expected)
    {
        var configuration = new BotConfiguration { CrowdPatternEnabled = true, CrowdPattern = pattern, CrowdPeakStartHour = start, CrowdPeakEndHour = end };
        Assert.That(BotCrowdPolicy.GetTarget(configuration, 100, places, hour, players), Is.EqualTo(expected));
    }

    /// <summary>One change is small.</summary>
    /// <param name="population">All bots.</param>
    /// <param name="expected">The expected step.</param>
    [TestCase(1, 1)]
    [TestCase(99, 1)]
    [TestCase(100, 2)]
    [TestCase(5000, 5)]
    public void StepsAreSmall(int population, int expected) => Assert.That(BotCrowdPolicy.GetStep(population), Is.EqualTo(expected));

    /// <summary>
    /// The saved settings decide how many bots are really online: few after a start in the quiet hours, more in the peak
    /// hours of the host's time zone, fewer when players come, always step by step and at most once a minute.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlineBotsFollowTheSavedPatternAsync()
    {
        const int accounts = 10;
        var saved = new BotConfiguration
        {
            Enabled = true,
            NumberOfAccounts = accounts,
            MaxCharactersPerAccount = 1,
            PresenceRotation = false,
            CrowdPatternEnabled = true,
            CrowdPattern = BotPopulationPresetId.FreshLaunch,
            CrowdPeakStartHour = 18,
            CrowdPeakEndHour = 23,
        };
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(saved) },
        ]);
        gameContext.ServerTimeZone = HostZone;
        await CreateBotAccountsAsync(gameContext, accounts).ConfigureAwait(false);
        var plugIn = gameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!;

        // 10:30 UTC is 17:30 for the host.
        var clock = new ManualClock { Now = new DateTimeOffset(2027, 1, 2, 10, 30, 0, TimeSpan.Zero) };
        plugIn.Time = clock;
        async Task<int> CountBotsAsync() => (await gameContext.GetPlayersAsync().ConfigureAwait(false)).Count(BotFairnessRules.IsBot);
        async Task<int> MaintainAsync()
        {
            plugIn.ForceMaintenance();
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
            return await CountBotsAsync().ConfigureAwait(false);
        }

        async Task MoveAsync(int target)
        {
            var online = await CountBotsAsync().ConfigureAwait(false);
            for (var minute = 0; minute < 2 * accounts && online != target; minute++)
            {
                clock.Now += TimeSpan.FromMinutes(1);
                var next = await MaintainAsync().ConfigureAwait(false);
                Assert.That(next, Is.EqualTo(online + Math.Sign(target - online)), "one step towards the target");
                Assert.That(await MaintainAsync().ConfigureAwait(false), Is.EqualTo(next), "no second change in the same minute");
                online = next;
            }

            Assert.That(online, Is.EqualTo(target));
        }

        try
        {
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
            plugIn.ForceStart();
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
            Assert.That(await CountBotsAsync().ConfigureAwait(false), Is.EqualTo(4), "quiet hours");

            clock.Now = new DateTimeOffset(2027, 1, 2, 11, 0, 0, TimeSpan.Zero);
            await MoveAsync(accounts).ConfigureAwait(false);

            for (var i = 0; i < 3; i++)
            {
                await gameContext.AddPlayerAsync(await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false)).ConfigureAwait(false);
            }

            await MoveAsync(accounts - 3).ConfigureAwait(false);

            // The host lowers the maximum while the server runs.
            plugIn.Configuration!.NumberOfAccounts = 8;
            await MoveAsync(5).ConfigureAwait(false);

            clock.Now = new DateTimeOffset(2027, 1, 2, 16, 0, 0, TimeSpan.Zero);
            await MoveAsync(1).ConfigureAwait(false);
        }
        finally
        {
            plugIn.Configuration!.Enabled = false;
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A bot which leads a guild or has an open store with items leaves after the others, and one in a party with a player never.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BotsWhichPlayersWouldMissLeaveLastAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        await CreateBotAccountsAsync(gameContext, 6).ConfigureAwait(false);
        var manager = new BotManager();
        try
        {
            for (var i = 1; i <= 6; i++)
            {
                Assert.That(await manager.SpawnBotAsync(gameContext, BotGenerator.GetLoginName(i), 0).ConfigureAwait(false), Is.True);
            }

            BotPlayer Bot(int index) => manager.Bots.Single(bot => bot.Name == $"Crowd{index}");
            Bot(1).GuildStatus = new GuildMemberStatus(1, GuildPosition.GuildMaster);
            Bot(2).GuildStatus = new GuildMemberStatus(1, GuildPosition.NormalMember);
            var seller = Bot(3);
            var ware = seller.PersistenceContext.CreateNew<Item>();
            ware.Definition = new Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Width = 1, Height = 1, Durability = 10 };
            ware.Durability = 10;
            Assert.That(await seller.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, ware).ConfigureAwait(false), Is.True);
            seller.ShopStorage.StoreOpen = true;
            Bot(4).ShopStorage!.StoreOpen = true;
            var party = gameContext.PartyManager.CreateParty();
            await party.AddAsync(await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false)).ConfigureAwait(false);
            await party.AddAsync(Bot(5)).ConfigureAwait(false);

            var order = new List<string?>();
            for (var i = 0; i < 6; i++)
            {
                order.Add(await manager.StopRandomBotAsync(null, BotCrowdPolicy.LeavesLast).ConfigureAwait(false));
            }

            Assert.That(order.Take(3), Is.EquivalentTo(new[] { "Crowd2", "Crowd4", "Crowd6" }));
            Assert.That(order.Skip(3).Take(2), Is.EquivalentTo(new[] { "Crowd1", "Crowd3" }));
            Assert.That(order[5], Is.Null);
            Assert.That(manager.Bots.Single().Name, Is.EqualTo("Crowd5"));
        }
        finally
        {
            await manager.StopAllAsync().ConfigureAwait(false);
        }
    }

    private static async ValueTask CreateBotAccountsAsync(IGameContext gameContext, int count)
    {
        using var context = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        for (var i = 1; i <= count; i++)
        {
            var account = context.CreateNew<Account>();
            account.LoginName = BotGenerator.GetLoginName(i);
            account.IsBot = true;
            var characterClass = context.CreateNew<CharacterClass>();
            characterClass.HomeMap = gameContext.Configuration.Maps.First();
            var character = context.CreateNew<Character>();
            character.Name = $"Crowd{i}";
            character.CharacterClass = characterClass;
            account.Characters.Add(character);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
