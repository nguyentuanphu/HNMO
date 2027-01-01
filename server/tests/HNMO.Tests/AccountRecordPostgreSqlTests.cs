// <copyright file="AccountRecordPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.Persistence;

/// <summary>
/// The bag and the Zen of a player and the records which features keep apart from them always fit together in a real
/// PostgreSQL database, also when the server stops right after an action or when the player can't be saved.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class AccountRecordPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private const byte BagSlot = 20;
    private const byte OtherBagSlot = 21;
    private const string Kind = "record-test";
    private string _file = string.Empty;

    /// <summary>Chooses a state file.</summary>
    [SetUp]
    public void CreateFile() => this._file = Path.Combine(Path.GetTempPath(), $"hnmo-records-{Guid.NewGuid():N}.json");

    /// <summary>Deletes the state file.</summary>
    [TearDown]
    public void DeleteFile() => File.Delete(this._file);

    /// <summary>When the server stops before the record is written, the next login writes it, once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARecordWhichIsMissingIsWrittenOnceLaterAsync()
    {
        var player = await this.LoadAsync("test3").ConfigureAwait(false);
        var written = new List<string>();
        Assert.That(
            await AccountRecordCommitter.RunAsync(
                player,
                Kind,
                () =>
                {
                    player.Money -= 1000;
                    return ValueTask.FromResult<string?>("one");
                },
                (_, _) => throw new IOException("The server stops here.")).ConfigureAwait(false),
            Is.True);
        Assert.That((await this.ReadInventoryAsync(player).ConfigureAwait(false)).Money, Is.EqualTo(StartMoney - 1000));

        var again = await this.LoadAccountAsync("test3").ConfigureAwait(false);
        ValueTask<bool> WriteAsync(Guid id, string detail)
        {
            written.Add(detail);
            return ValueTask.FromResult(false);
        }

        Assert.That(await AccountRecordCommitter.FinishOpenAsync(again, Kind, WriteAsync).ConfigureAwait(false), Is.True);
        Assert.That(await AccountRecordCommitter.FinishOpenAsync(again, Kind, WriteAsync).ConfigureAwait(false), Is.True);
        Assert.That(written, Is.EqualTo(new[] { "one" }));
    }

    /// <summary>The Zen of a lucky number is gone from the database as soon as the number is picked.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APickedNumberAndItsPriceAreSavedTogetherAsync()
    {
        var player = await this.LoadAsync("test4").ConfigureAwait(false);
        var plugIn = this.CreateLuckyNumber();

        await plugIn.PickAsync(player, 7).ConfigureAwait(false);

        Assert.That(CountPicks(plugIn, "test4"), Is.EqualTo(1));
        Assert.That((await this.ReadInventoryAsync(player).ConfigureAwait(false)).Money, Is.EqualTo(StartMoney - 1000));

        await plugIn.PickAsync(player, 8).ConfigureAwait(false);
        Assert.That(CountPicks(plugIn, "test4"), Is.EqualTo(1), "one per day");
        Assert.That(player.Money, Is.EqualTo(StartMoney - 1000), "a refused pick costs nothing");
    }

    /// <summary>A player who can't be saved, or who can't pay, picks no number.</summary>
    /// <param name="canPay">If set to <c>true</c>, the player has the Zen but can't be saved.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ANumberWhichIsNotPaidIsNotPickedAsync(bool canPay)
    {
        var player = await this.LoadAsync("test5").ConfigureAwait(false);
        if (canPay)
        {
            await this.BreakSavesAsync(player).ConfigureAwait(false);
        }
        else
        {
            player.Money = 10;
        }

        var before = player.Money;
        var plugIn = this.CreateLuckyNumber();

        await plugIn.PickAsync(player, 7).ConfigureAwait(false);

        Assert.That(CountPicks(plugIn, "test5"), Is.Zero);
        Assert.That(player.Money, Is.EqualTo(before));
    }

    /// <summary>A paid pick which isn't possible any more when it is written is paid back, once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APickWhichIsNotPossibleAnyMoreIsPaidBackAsync()
    {
        var player = await this.LoadAsync("test6").ConfigureAwait(false);
        var plugIn = this.CreateLuckyNumber();
        await AccountRecordCommitter.RunAsync(
            player,
            "lucky-number",
            () =>
            {
                player.Money -= 1000;
                return ValueTask.FromResult<string?>(System.Text.Json.JsonSerializer.Serialize(new LuckyNumberChange { LoginName = "test6", CharacterName = "x", Number = 9, Cost = 1000 }));
            },
            (_, _) => throw new IOException("The server stops here.")).ConfigureAwait(false);
        plugIn.GetEngine().Pick("test6", "x", 5, DateTime.UtcNow, "website");

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.WaitForPendingLoginsAsync().ConfigureAwait(false);

        Assert.That(CountPicks(plugIn, "test6"), Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(StartMoney));
        Assert.That((await this.ReadInventoryAsync(player).ConfigureAwait(false)).Money, Is.EqualTo(StartMoney));
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        Assert.That(await context.GetPendingAssetOperationsAsync(player.Account!.GetId()).ConfigureAwait(false), Is.Empty, "nothing is left open after concurrent login handling");
    }

    /// <summary>A pick on the website costs the same Zen as in the game; a refused one costs nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APickOnTheWebsiteCostsTheSameZenAsync()
    {
        var player = await this.LoadAsync("test4").ConfigureAwait(false);
        var plugIn = this.CreateLuckyNumber();
        var before = await this.ReadZenAsync("test4").ConfigureAwait(false);

        Assert.That(await this.PickOnWebsiteAsync(plugIn, "test4", 7).ConfigureAwait(false), Is.EqualTo(nameof(LuckyNumberPickResult.Success)));
        Assert.That(await this.PickOnWebsiteAsync(plugIn, "test4", 8).ConfigureAwait(false), Is.EqualTo(nameof(LuckyNumberPickResult.DailyLimitReached)));

        Assert.That(CountPicks(plugIn, "test4"), Is.EqualTo(1));
        var richest = before.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).First().Key;
        var expected = before.ToDictionary(pair => pair.Key, pair => pair.Key == richest ? pair.Value - 1000 : pair.Value);
        Assert.That(await this.ReadZenAsync("test4").ConfigureAwait(false), Is.EquivalentTo(expected), "the character with the most Zen pays, once");
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        Assert.That(await context.GetPendingAssetOperationsAsync(player.Account!.GetId()).ConfigureAwait(false), Is.Empty, "nothing is left for the next login");
    }

    /// <summary>Without enough Zen, no number is picked on the website.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APickOnTheWebsiteNeedsTheZenAsync()
    {
        await this.LoadAsync("test5").ConfigureAwait(false);
        var plugIn = this.CreateLuckyNumber();
        var before = await this.ReadZenAsync("test5").ConfigureAwait(false);
        plugIn.Configuration!.EntryCostZen = before.Values.Max() + 1;

        Assert.That(await this.PickOnWebsiteAsync(plugIn, "test5", 7).ConfigureAwait(false), Is.EqualTo(LuckyNumberWebsitePick.NotEnoughZen));

        Assert.That(CountPicks(plugIn, "test5"), Is.Zero);
        Assert.That(await this.ReadZenAsync("test5").ConfigureAwait(false), Is.EquivalentTo(before));
    }

    /// <summary>A won jewel is in the saved bag as soon as it doesn't wait any more.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClaimedJewelIsSavedWithItsRecordAsync()
    {
        var player = await this.LoadAsync("test7").ConfigureAwait(false);
        var plugIn = this.CreateLuckyNumber();
        plugIn.GetEngine().Store.Mutate(data =>
        {
            data.OwedByAccount["test7"] = [new LuckyNumberOwedReward { Id = "a", Group = 14, Number = 13, Count = 1 }];
            return (true, true);
        });

        await plugIn.ClaimOwedAsync(player).ConfigureAwait(false);
        await plugIn.ClaimOwedAsync(player).ConfigureAwait(false);

        Assert.That(plugIn.GetEngine().PeekOwed("test7"), Is.Empty);
        Assert.That((await this.ReadInventoryAsync(player).ConfigureAwait(false)).Items, Has.Count.EqualTo(1));
    }

    /// <summary>A mark of a guild and the item it costs are saved together; two members don't overwrite each other.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ASiegeMarkAndItsItemAreSavedTogetherAsync()
    {
        var first = await this.LoadAsync("test8").ConfigureAwait(false);
        var second = await this.LoadAsync("test9").ConfigureAwait(false);
        var configuration = new HNMO.Persistence.BasicModel.CastleSiegeConfiguration();
        configuration.StateSchedule.Add(new HNMO.Persistence.BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Ready, DayOfWeek = DayOfWeek.Monday });
        configuration.StateSchedule.Add(new HNMO.Persistence.BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Start, DayOfWeek = DayOfWeek.Tuesday });
        var siege = new CastleSiegeContext(first.GameContext, configuration);
        Guid guildId;
        using (var guildContext = this.ContextProvider.CreateNewGuildContext())
        {
            var guild = guildContext.CreateNew<Guild>();
            guild.Name = "Guild";
            await guildContext.SaveChangesAsync().ConfigureAwait(false);
            guildId = guild.GetId();
        }

        var registration = await siege.AddRegistrationAsync(guildId, "Guild").ConfigureAwait(false);

        foreach (var player in new[] { first, second, first })
        {
            var item = await this.AddAsync(player, BagSlot, 14, 1).ConfigureAwait(false);
            var (isRegistered, _) = await player.RunPersistenceExclusiveAsync(() => siege.IncrementMarksAsync(registration, player, () => player.DestroyInventoryItemAsync(item))).ConfigureAwait(false);
            Assert.That(isRegistered, Is.True);
            Assert.That((await this.ReadInventoryAsync(player).ConfigureAwait(false)).Items, Is.Empty);
        }

        Assert.That(await this.CountRowsAsync("CastleSiegeGuildRegistration", "\"Marks\" = 3").ConfigureAwait(false), Is.EqualTo(1));

        var kept = await this.AddAsync(first, BagSlot, 14, 1).ConfigureAwait(false);
        await this.BreakSavesAsync(first).ConfigureAwait(false);
        Assert.That(async () => await siege.IncrementMarksAsync(registration, first, () => first.DestroyInventoryItemAsync(kept)).ConfigureAwait(false), Throws.InstanceOf<PersistenceConflictException>());
        Assert.That(first.Inventory!.Items, Does.Contain(kept));
        Assert.That(await this.CountRowsAsync("CastleSiegeGuildRegistration", "\"Marks\" = 3").ConfigureAwait(false), Is.EqualTo(1));
    }

    private static int CountPicks(LuckyNumberPlugIn plugIn, string login)
        => plugIn.GetEngine().Store.Read(data => data.Rounds.Sum(round => round.Picks.Count(pick => pick.LoginName == login)));

    private async Task<string> PickOnWebsiteAsync(LuckyNumberPlugIn plugIn, string login, int number)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var account = await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        return await LuckyNumberWebsitePick.PickAsync(context, account!, plugIn.GetEngine(), number, DateTime.UtcNow).ConfigureAwait(false);
    }

    private async Task<Dictionary<string, int>> ReadZenAsync(string login)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var account = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        return account.Characters.Where(c => c.Inventory is not null).ToDictionary(c => c.Name, c => c.Inventory!.Money);
    }

    private LuckyNumberPlugIn CreateLuckyNumber() => new() { Configuration = new LuckyNumberConfiguration { FileName = this._file, EntryCostZen = 1000 } };

    private async Task<Item> AddAsync(Player player, byte slot, byte group, short number)
    {
        var item = await this.TryAddAsync(player, slot, group, number).ConfigureAwait(false);
        Assert.That(item, Is.Not.Null);
        return item!;
    }

    private async Task<Item?> TryAddAsync(Player player, byte slot, byte group, short number)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = this.Configuration.Items.First(d => d.Group == group && d.Number == number);
        item.Durability = 1;
        if (await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false))
        {
            return item;
        }

        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        return null;
    }

    // The row of an item of the player is gone, so each save of the player is refused by the database.
    private async Task BreakSavesAsync(Player player)
    {
        var lost = await this.AddAsync(player, OtherBagSlot, 14, 1).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await ExecuteAsync(this.DatabaseConnection, $"DELETE FROM data.\"Item\" WHERE \"Id\" = '{lost.GetId()}'").ConfigureAwait(false);
        lost.Durability = 2;
    }

    private async Task<ItemStorage> ReadInventoryAsync(Player player)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var account = (await context.GetAccountByLoginNameAsync(player.Account!.LoginName).ConfigureAwait(false))!;
        return account.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First().Inventory!;
    }
}
