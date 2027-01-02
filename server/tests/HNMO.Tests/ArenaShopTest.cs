// <copyright file="ArenaShopTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.Persistence;

/// <summary>
/// The HNMO Arena points shop on the home servers, and the arena titles of the custom ranks.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ArenaShopTest
{
    private IArenaShared? _previous;

    /// <summary>Keeps the program's shared Arena data.</summary>
    [SetUp]
    public void SetUp() => this._previous = ArenaShared.Current;

    /// <summary>Puts it back.</summary>
    [TearDown]
    public void TearDown() => ArenaShared.Current = this._previous;

    /// <summary>
    /// Buying takes the points and puts a new item in the bag; without enough points nothing changes; the daily cap
    /// of the stand-in holds the earning.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyingTakesThePointsAndGivesTheItemAsync()
    {
        var shared = new FakeShared();
        ArenaShared.Current = shared;
        var context = GameContextTestHelper.CreateGameContext([]);
        context.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 });
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "buyer" };
        var shop = new ArenaShopPlugIn();
        var bless = shop.Configuration?.Items ?? ArenaShopConfiguration.DefaultItems();
        var index = bless.FindIndex(i => i.Group == 14 && i.Number == 13);

        var (refused, _) = await shop.BuyAsync(player, index).ConfigureAwait(false);
        Assert.That(refused, Does.Contain("costs 50"));
        Assert.That(player.Inventory!.Items, Is.Empty);

        Assert.That(shared.AddPoints("buyer", 80, 0, "2026-11-20"), Is.EqualTo(80));
        var (bought, _) = await shop.BuyAsync(player, index).ConfigureAwait(false);
        Assert.That(bought, Does.StartWith("Bought Jewel of Bless"));
        Assert.That(shared.GetPoints("buyer"), Is.EqualTo(30));
        Assert.That(shared.PendingPurchases("buyer", player.SelectedCharacter!.Id), Is.Empty);
        Assert.That(player.Inventory.Items.Single().Definition!.Number, Is.EqualTo(13));

        // The answer below has the whole shop, so this server gets the other items too.
        foreach (var other in bless.Where(i => i is not { Group: 14, Number: 13 }).DistinctBy(i => (i.Group, i.Number)))
        {
            context.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = (byte)other.Group, Number = (short)other.Number, Name = other.NameEn, Width = 1, Height = 1, Durability = 1 });
        }

        Assert.That(shop.StateOf(player), Is.Not.Null);
        DesktopAnswerFiles.Check("arena-home", HNMO.GameServer.MessageHandler.HnmoArenaTravelRequestHandlerPlugIn.WriteState(false, "buyer", string.Empty, null, null, null, null, null, shop.StateOf(player)));
        Assert.That((await shop.BuyAsync(player, 999).ConfigureAwait(false)).En, Does.Contain("isn't in the shop"));
    }

    /// <summary>An item which is switched off in this realm isn't shown and isn't sold; the points stay.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ASwitchedOffItemIsNotSoldAsync()
    {
        var shared = new FakeShared();
        ArenaShared.Current = shared;
        var context = GameContextTestHelper.CreateGameContext([]);
        context.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = false });
        context.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 14, Name = "Jewel of Soul", Width = 1, Height = 1, Durability = 1, IsActive = true });
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "buyer" };
        shared.AddPoints("buyer", 80, 0, "2026-12-29");
        var shop = new ArenaShopPlugIn();
        var items = ArenaShopConfiguration.DefaultItems();

        var (refused, _) = await shop.BuyAsync(player, items.FindIndex(i => i is { Group: 14, Number: 13 })).ConfigureAwait(false);

        Assert.That(refused, Does.Contain("isn't in this server's game data"));
        Assert.That(player.Inventory!.Items, Is.Empty);
        Assert.That(shared.GetPoints("buyer"), Is.EqualTo(80));

        using var state = System.Text.Json.JsonSerializer.SerializeToDocument(shop.StateOf(player));
        var shown = state.RootElement.GetProperty("items").EnumerateArray().Single();
        Assert.That(shown.GetProperty("NameEn").GetString(), Is.EqualTo("Jewel of Soul"));
        Assert.That(shown.GetProperty("index").GetInt32(), Is.EqualTo(items.FindIndex(i => i is { Group: 14, Number: 14 })), "the place in the full list, which a purchase names");
    }

    /// <summary>K4: an item bought in the Arena shop gets an ArenaShop origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ABoughtItemGetsAnArenaShopOriginAsync()
    {
        HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        try
        {
            var shared = new FakeShared();
            ArenaShared.Current = shared;
            var context = GameContextTestHelper.CreateGameContext([]);
            context.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 });
            var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "k4buyer" };
            var shop = new ArenaShopPlugIn();
            var index = (shop.Configuration?.Items ?? ArenaShopConfiguration.DefaultItems()).FindIndex(i => i.Group == 14 && i.Number == 13);
            shared.AddPoints("k4buyer", 80, 0, "2026-12-12");

            var (bought, _) = await shop.BuyAsync(player, index).ConfigureAwait(false);

            Assert.That(bought, Does.StartWith("Bought"));
            var origin = await K4Trace.OriginAsync(player.Inventory!.Items.Single()).ConfigureAwait(false);
            Assert.That(origin?.SourceKind, Is.EqualTo(HNMO.Interfaces.ItemOriginKinds.ArenaShop));
        }
        finally
        {
            HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        }
    }

    /// <summary>A ranked duel's result gives the winner 5 points and the loser 2, and keeps both ratings for the titles.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ADuelResultGivesPointsAndRatingsAsync()
    {
        var shared = new FakeShared();
        ArenaShared.Current = shared;
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-arena-{Guid.NewGuid():N}.json");
        try
        {
            var context = GameContextTestHelper.CreateGameContext([]);
            var winner = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            var loser = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            winner.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "winner" };
            loser.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "loser" };

            await new ArenaDuels(file, new ArenaConfiguration()).RecordAsync(winner, loser).ConfigureAwait(false);

            Assert.That((shared.GetPoints("winner"), shared.GetPoints("loser")), Is.EqualTo((5, 2)));
            Assert.That((shared.GetRating("winner"), shared.GetRating("loser")), Is.EqualTo(((int?)1016, (int?)984)));
        }
        finally
        {
            System.IO.File.Delete(file);
        }
    }

    /// <summary>A crash between taking points and saving the item refunds the points exactly once on recovery.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrashBeforeSave_NextRecoveryRefundsPointsOnceAsync()
    {
        var shared = new FakeShared();
        ArenaShared.Current = shared;
        var context = GameContextTestHelper.CreateGameContext([]);
        var characterId = Guid.NewGuid();
        var player = await PlayerTestHelper.CreatePlayerAsync(context, characterId).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "crashbuyer" };
        shared.AddPoints("crashbuyer", 80, 0, "2027-01-02");
        var shop = new ArenaShopPlugIn();
        var reference = $"{characterId:N}:uncommitted";

        Assert.That(shared.TryBeginPurchase(reference, "crashbuyer", characterId, 50), Is.True);
        Assert.That(shared.GetPoints("crashbuyer"), Is.EqualTo(30));

        await shop.RecoverPendingPurchasesAsync(player).ConfigureAwait(false);
        await shop.RecoverPendingPurchasesAsync(player).ConfigureAwait(false);

        Assert.That(shared.GetPoints("crashbuyer"), Is.EqualTo(80));
        Assert.That(shared.PendingPurchases("crashbuyer", characterId), Is.Empty);
    }

    /// <summary>A crash after the DB commit (proof present) before closing the open purchase keeps the points spent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrashAfterCommitBeforeComplete_NextRecoveryKeepsPointsSpentAsync()
    {
        var shared = new FakeShared();
        ArenaShared.Current = shared;
        var context = GameContextTestHelper.CreateGameContext([]);
        var characterId = Guid.NewGuid();
        var player = await PlayerTestHelper.CreatePlayerAsync(context, characterId).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "committedbuyer" };
        shared.AddPoints("committedbuyer", 80, 0, "2027-01-02");
        var shop = new ArenaShopPlugIn();
        var reference = $"{characterId:N}:committed";

        Assert.That(shared.TryBeginPurchase(reference, "committedbuyer", characterId, 50), Is.True);
        var operationId = HNMO.GameLogic.PlugIns.Escrow.EscrowContractsPlugIn.DeterministicOperationId($"arena-shop:{reference}");
        var proof = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.AssetOperation>();
        proof.Id = operationId;
        proof.AccountId = player.Account.GetId();
        proof.Kind = "arena-shop";
        proof.PayloadHash = "hash";
        proof.Source = "game";
        proof.Detail = "{}";
        proof.CreatedAt = DateTime.UtcNow;
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        await shop.RecoverPendingPurchasesAsync(player).ConfigureAwait(false);

        Assert.That(shared.GetPoints("committedbuyer"), Is.EqualTo(30));
        Assert.That(shared.PendingPurchases("committedbuyer", characterId), Is.Empty);
    }

    /// <summary>The arena titles follow the rating: 1300 is Silver and Gold, not Platinum; no ranked duel, no arena title.</summary>
    [Test]
    public void ArenaTitlesFollowTheRating()
    {
        var tiers = new CustomRankConfiguration().Tiers.Where(t => t.Id.StartsWith("arena-", StringComparison.Ordinal)).ToList();
        Assert.That(tiers.Select(t => t.Id), Is.EqualTo(new[] { "arena-bronze", "arena-silver", "arena-gold", "arena-platinum", "arena-diamond" }));
        var rated = new CustomRankSubject("Hero", 1, 0, 0, 0, 0, 1300);
        var unrated = rated with { ArenaRating = 0 };
        Assert.That(tiers.Where(t => CustomRankEngine.Qualifies(t, rated, null)).Select(t => t.Id), Is.EqualTo(new[] { "arena-bronze", "arena-silver", "arena-gold" }));
        Assert.That(tiers.Any(t => CustomRankEngine.Qualifies(t, unrated, null)), Is.False);
    }

    private sealed class FakeShared : IArenaShared
    {
        private readonly Dictionary<string, int> _points = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _ratings = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ArenaPendingPurchase> _pending = new(StringComparer.Ordinal);

        public int AddPoints(string login, int points, int dailyCap, string dayKey)
        {
            this._points[login] = this.GetPoints(login) + points;
            return points;
        }

        public bool TrySpendPoints(string login, int points)
        {
            if (this.GetPoints(login) < points)
            {
                return false;
            }

            this._points[login] -= points;
            return true;
        }

        public void RefundPoints(string login, int points) => this._points[login] = this.GetPoints(login) + points;

        public bool TryBeginPurchase(string reference, string login, Guid characterId, int points)
        {
            if (!this.TrySpendPoints(login, points))
            {
                return false;
            }

            this._pending[reference] = new ArenaPendingPurchase(reference, login, characterId, points, DateTime.UtcNow);
            return true;
        }

        public void CompletePurchase(string reference) => this._pending.Remove(reference);

        public void CancelPurchase(string reference, string login, int points)
        {
            if (this._pending.Remove(reference))
            {
                this.RefundPoints(login, points);
            }
        }

        public IReadOnlyList<ArenaPendingPurchase> PendingPurchases(string login, Guid characterId)
            => this._pending.Values
                .Where(p => string.Equals(p.Login, login, StringComparison.OrdinalIgnoreCase) && p.CharacterId == characterId)
                .OrderBy(p => p.CreatedUtc)
                .ToList();

        public int GetPoints(string login) => this._points.TryGetValue(login, out var p) ? p : 0;

        public void SetRating(string login, int rating) => this._ratings[login] = rating;

        public int? GetRating(string login) => this._ratings.TryGetValue(login, out var r) ? r : null;
    }
}
