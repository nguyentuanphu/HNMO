// <copyright file="LordsMixPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege.Actions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Tests the Lord's Mix and its limit against a real PostgreSQL database, which several game servers share.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class LordsMixPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private static readonly DateTime Today = new(2026, 8, 3, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Game servers which count mixes at the same time don't exceed the limit together.
    /// </summary>
    /// <param name="period">The period of the limit.</param>
    /// <returns>A task.</returns>
    [Test]
    public async Task ServersDoNotExceedTheLimitTogetherAsync([Values] LordsMixLimitPeriod period)
    {
        const int limit = 3;
        var isPerDay = period == LordsMixLimitPeriod.Day;
        await CastleSeniorTestCastle.CreateAsync(this.ContextProvider, this.Configuration).ConfigureAwait(false);
        var id = await this.SetCountAsync(isPerDay ? 7 : 0, isPerDay ? Today.AddDays(-1) : null).ConfigureAwait(false);
        var otherServer = new PersistenceContextProvider(new NullLoggerFactory(), null);

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            using var context = (i % 2 == 0 ? this.ContextProvider : otherServer).CreateNewPlayerContext(this.Configuration);
            return await context.TryCountLordsMixAsync(id, limit, isPerDay, Today).ConfigureAwait(false);
        }))).ConfigureAwait(false);

        Assert.That(results.Count(isCounted => isCounted), Is.EqualTo(limit));
        Assert.That(await this.GetCountAsync().ConfigureAwait(false), Is.EqualTo((limit, (DateTime?)Today)));
    }

    /// <summary>
    /// A count which is taken back can be used again; one of another day or a count of zero isn't changed.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ReleasedCountCanBeUsedAgainAsync()
    {
        await CastleSeniorTestCastle.CreateAsync(this.ContextProvider, this.Configuration).ConfigureAwait(false);
        var id = await this.SetCountAsync(0, null).ConfigureAwait(false);
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);

        Assert.That(await context.TryCountLordsMixAsync(id, 1, true, Today).ConfigureAwait(false), Is.True);
        Assert.That(await context.TryCountLordsMixAsync(id, 1, true, Today).ConfigureAwait(false), Is.False);
        await context.ReleaseLordsMixAsync(id, Today.AddDays(-1)).ConfigureAwait(false);
        Assert.That((await this.GetCountAsync().ConfigureAwait(false)).Count, Is.EqualTo(1));
        await context.ReleaseLordsMixAsync(id, Today).ConfigureAwait(false);
        await context.ReleaseLordsMixAsync(id, Today).ConfigureAwait(false);
        Assert.That((await this.GetCountAsync().ConfigureAwait(false)).Count, Is.Zero);
        Assert.That(await context.TryCountLordsMixAsync(id, 1, true, Today).ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// The end of a siege resets the count of an earlier mix or of one without a time, but not the count of a later mix.
    /// </summary>
    /// <param name="minutesAfterSiegeEnd">The time of the mix, relative to the end of the siege; <c>null</c> for no time.</param>
    /// <param name="expectedCount">The expected count.</param>
    /// <returns>A task.</returns>
    [TestCase(-1, 0)]
    [TestCase(null, 0)]
    [TestCase(0, 2)]
    [TestCase(1, 2)]
    public async Task OnlyMixesBeforeTheSiegeEndAreResetAsync(int? minutesAfterSiegeEnd, int expectedCount)
    {
        await CastleSeniorTestCastle.CreateAsync(this.ContextProvider, this.Configuration).ConfigureAwait(false);
        var siegeEnd = Today.AddHours(22);
        DateTime? mixTime = minutesAfterSiegeEnd is { } minutes ? siegeEnd.AddMinutes(minutes) : null;
        var id = await this.SetCountAsync(2, mixTime).ConfigureAwait(false);
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);

        await context.ResetLordsMixAsync(id, siegeEnd).ConfigureAwait(false);

        Assert.That(await this.GetCountAsync().ConfigureAwait(false), Is.EqualTo((expectedCount, mixTime)));
    }

    /// <summary>
    /// After tribute was withdrawn and a Lord's Mix was done, the saved character has the tribute and the created item,
    /// without the ingredients and the price of the mix.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MixAndTributeAreSavedAsync()
    {
        const string login = "test1";
        const int tribute = 1_000_000;
        var castle = await CastleSeniorTestCastle.CreateAsync(this.ContextProvider, this.Configuration).ConfigureAwait(false);
        var player = await this.LoadAsync(login, castle.GameContext).ConfigureAwait(false);
        CastleSeniorTestCastle.MakeOwner(player);
        var ingredients = await castle.AddIngredientsAsync(player).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var money = player.Money;

        await castle.TalkToSeniorAsync(player).ConfigureAwait(false);
        Assert.That(await new CastleSiegeTributeWithdrawAction().WithdrawAsync(player, castle.Context, tribute).ConfigureAwait(false), Is.True);
        await castle.MoveIntoBoxAsync(player, ingredients).ConfigureAwait(false);
        await new ItemCraftAction().MixItemsAsync(player, CastleSeniorTestCastle.LordsMixNumber, 0).ConfigureAwait(false);
        var result = player.TemporaryStorage!.Items.Single();
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var again = await this.LoadAccountAsync(login).ConfigureAwait(false);
        var inventory = again.Account!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First().Inventory!;
        Assert.That(inventory.Items.Select(i => (i.Definition!.Group, i.Definition.Number)), Is.EqualTo(new[] { (result.Definition!.Group, result.Definition.Number) }));
        Assert.That(inventory.Money, Is.EqualTo(money + tribute - CastleSeniorTestCastle.LordsMixPrice));
        Assert.That((await this.GetCountAsync().ConfigureAwait(false)).Count, Is.EqualTo(1));
    }

    /// <inheritdoc />
    protected override async Task CreateInitialDataAsync()
    {
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(this.ContextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
    }

    private async Task<Guid> SetCountAsync(int count, DateTime? date)
    {
        using var context = this.ContextProvider.CreateNewContext();
        var data = (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).Single();
        data.LordsMixCount = count;
        data.LordsMixCountDate = date;
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        return data.Id;
    }

    private async Task<(int Count, DateTime? Date)> GetCountAsync()
    {
        using var context = this.ContextProvider.CreateNewContext();
        var data = (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).Single();
        return (data.LordsMixCount, data.LordsMixCountDate);
    }
}
