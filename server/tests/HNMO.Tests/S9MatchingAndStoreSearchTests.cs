// <copyright file="S9MatchingAndStoreSearchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.S9Matching;
using HNMO.GameLogic.PlugIns.S9StoreSearch;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Season 9 Party/Guild matching and the server-wide Personal Store search with two (or three) players on one game
/// server: a listing is seen by the other player, a join request reaches the leader, an accept makes the party, a
/// logout removes everything; the store search finds priced items of open stores by name, never bound ones.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class S9MatchingAndStoreSearchTests
{
    /// <summary>Clears the gift registry.</summary>
    [SetUp]
    public void SetUp() => GiftItemRegistry.ResetForTests();

    /// <summary>Clears the gift registry.</summary>
    [TearDown]
    public void TearDown() => GiftItemRegistry.ResetForTests();

    /// <summary>A posts a party listing; B finds it, asks to join; A sees B and accepts; both are in one party.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APartyListingIsFoundJoinedAndAcceptedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var leader = await PlayerAsync(context, 100).ConfigureAwait(false);
        var member = await PlayerAsync(context, 50).ConfigureAwait(false);

        Assert.That((await S9MatchingService.HandleAsync(leader, Command("post", title: "Kalima 3 hunt", min: 40, max: 120)).ConfigureAwait(false)).Success, Is.True);
        var found = await StateAsync(member, Command("list", q: "kalima")).ConfigureAwait(false);
        var listing = found.GetProperty("listings").EnumerateArray().Single();
        Assert.That(listing.GetProperty("leader").GetString(), Is.EqualTo(leader.Name));
        Assert.That(listing.GetProperty("mine").GetBoolean(), Is.False);
        Assert.That((await StateAsync(member, Command("list", q: "devias")).ConfigureAwait(false)).GetProperty("listings").GetArrayLength(), Is.Zero, "keyword");

        var id = listing.GetProperty("id").GetInt32();
        Assert.That((await S9MatchingService.HandleAsync(member, Command("join", id: id)).ConfigureAwait(false)).Success, Is.True);
        Assert.That(Notices(leader), Has.Some.Contains("\"event\":\"applied\""), "the leader is told");
        var leaderState = await StateAsync(leader, Command("applicants")).ConfigureAwait(false);
        Assert.That(leaderState.GetProperty("applicants").EnumerateArray().Single().GetProperty("name").GetString(), Is.EqualTo(member.Name));

        Assert.That((await S9MatchingService.HandleAsync(leader, Command("accept", name: member.Name)).ConfigureAwait(false)).Success, Is.True);
        Assert.That(leader.Party, Is.Not.Null);
        Assert.That(member.Party, Is.SameAs(leader.Party));
        Assert.That(Notices(member), Has.Some.Contains("\"event\":\"accepted\""));
        Assert.That((await StateAsync(member, Command("list")).ConfigureAwait(false)).GetProperty("myApplication").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    /// <summary>Refusals: own listing, level range, already in a party, a member who isn't the master posts, bad input.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PartyMatchingRefusesWhatTheRulesDontAllowAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var leader = await PlayerAsync(context, 100).ConfigureAwait(false);
        var low = await PlayerAsync(context, 10).ConfigureAwait(false);
        var board = S9MatchingBoard.Of(context);

        Assert.That((await board.PostAsync(leader, S9MatchingKind.Party, "  ", 1, 400).ConfigureAwait(false)).Error, Is.EqualTo(S9MatchingError.Invalid), "no title");
        Assert.That((await board.PostAsync(leader, S9MatchingKind.Party, "x", 50, 10).ConfigureAwait(false)).Error, Is.EqualTo(S9MatchingError.Invalid), "levels");
        Assert.That((await board.PostAsync(leader, S9MatchingKind.Party, new string('a', 60), 40, 120).ConfigureAwait(false)).Success, Is.True);
        var listing = board.ListingOf(leader, S9MatchingKind.Party)!;
        Assert.That(listing.Title, Has.Length.EqualTo(S9MatchingBoard.MaximumTitleLength), "the title is cut");

        Assert.That(board.Join(leader, S9MatchingKind.Party, listing.Id).Error, Is.EqualTo(S9MatchingError.Own));
        Assert.That(board.Join(low, S9MatchingKind.Party, listing.Id).Error, Is.EqualTo(S9MatchingError.Level));
        Assert.That(board.Join(low, S9MatchingKind.Party, 9999).Error, Is.EqualTo(S9MatchingError.NotFound));
        Assert.That((await board.AcceptAsync(leader, S9MatchingKind.Party, low.Name).ConfigureAwait(false)).Error, Is.EqualTo(S9MatchingError.NotFound), "not an applicant");
        Assert.That(low.Party, Is.Null);

        // A party member who isn't the master can't post, and can't ask to join another party.
        var other = await PlayerAsync(context, 60).ConfigureAwait(false);
        var third = await PlayerAsync(context, 60).ConfigureAwait(false);
        var party = context.PartyManager.CreateParty();
        await party.AddAsync(other).ConfigureAwait(false);
        await party.AddAsync(third).ConfigureAwait(false);
        Assert.That((await board.PostAsync(third, S9MatchingKind.Party, "mine", 1, 400).ConfigureAwait(false)).Error, Is.EqualTo(S9MatchingError.NotLeader));
        Assert.That(board.Join(third, S9MatchingKind.Party, listing.Id).Error, Is.EqualTo(S9MatchingError.AlreadyMember));
    }

    /// <summary>A rejected applicant is told and goes off the list; a removed listing tells its applicants.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RejectAndRemoveTellTheOthersAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var leader = await PlayerAsync(context, 100).ConfigureAwait(false);
        var a = await PlayerAsync(context, 80).ConfigureAwait(false);
        var b = await PlayerAsync(context, 80).ConfigureAwait(false);
        await S9MatchingService.HandleAsync(leader, Command("post", title: "Party", min: 1, max: 400)).ConfigureAwait(false);
        var id = S9MatchingBoard.Of(context).ListingOf(leader, S9MatchingKind.Party)!.Id;
        await S9MatchingService.HandleAsync(a, Command("join", id: id)).ConfigureAwait(false);
        await S9MatchingService.HandleAsync(b, Command("join", id: id)).ConfigureAwait(false);

        await S9MatchingService.HandleAsync(leader, Command("reject", name: a.Name)).ConfigureAwait(false);
        Assert.That(Notices(a), Has.Some.Contains("\"event\":\"rejected\""));
        Assert.That(S9MatchingBoard.Of(context).ApplicantsOf(leader, S9MatchingKind.Party), Is.EqualTo(new[] { b }));

        await S9MatchingService.HandleAsync(leader, Command("remove")).ConfigureAwait(false);
        Assert.That(Notices(b), Has.Some.Contains("\"event\":\"removed\""));
        Assert.That(S9MatchingBoard.Of(context).Search(S9MatchingKind.Party, null), Is.Empty);
    }

    /// <summary>A logout removes the player's listing and requests and tells the applicants.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ALogoutRemovesTheListingAndTheRequestsAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var leader = await PlayerAsync(context, 100).ConfigureAwait(false);
        var member = await PlayerAsync(context, 80).ConfigureAwait(false);
        var guildLeader = await PlayerAsync(context, 100).ConfigureAwait(false);
        var board = S9MatchingBoard.Of(context);
        await board.PostAsync(leader, S9MatchingKind.Party, "Party", 1, 400).ConfigureAwait(false);
        await board.PostAsync(guildLeader, S9MatchingKind.Party, "Other party", 1, 400).ConfigureAwait(false);
        board.Join(member, S9MatchingKind.Party, board.ListingOf(leader, S9MatchingKind.Party)!.Id);

        await new S9MatchingSessionPlugIn().PlayerStateChangedAsync(leader, PlayerState.EnteredWorld, PlayerState.Disconnected).ConfigureAwait(false);
        Assert.That(board.ListingOf(leader, S9MatchingKind.Party), Is.Null);
        Assert.That(Notices(member), Has.Some.Contains("\"event\":\"removed\""));

        board.Join(member, S9MatchingKind.Party, board.ListingOf(guildLeader, S9MatchingKind.Party)!.Id);
        await new S9MatchingSessionPlugIn().PlayerStateChangedAsync(member, PlayerState.EnteredWorld, PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(board.ApplicantsOf(guildLeader, S9MatchingKind.Party), Is.Empty, "the applicant's request went with the logout");
    }

    /// <summary>Guild matching: only a guild master may post; a player in a guild can't ask to join.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GuildMatchingNeedsAGuildMasterAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerAsync(context, 100).ConfigureAwait(false);
        var board = S9MatchingBoard.Of(context);
        Assert.That((await board.PostAsync(player, S9MatchingKind.Guild, "Join us", 1, 400).ConfigureAwait(false)).Error, Is.EqualTo(S9MatchingError.NotLeader));

        player.GuildStatus = new GuildMemberStatus(1, GuildPosition.GuildMaster);
        Assert.That((await board.PostAsync(player, S9MatchingKind.Guild, "Join us", 1, 400).ConfigureAwait(false)).Success, Is.True);
        var member = await PlayerAsync(context, 100).ConfigureAwait(false);
        member.GuildStatus = new GuildMemberStatus(2, GuildPosition.NormalMember);
        Assert.That(board.Join(member, S9MatchingKind.Guild, board.ListingOf(player, S9MatchingKind.Guild)!.Id).Error, Is.EqualTo(S9MatchingError.AlreadyMember));
        Assert.That(board.Search(S9MatchingKind.Party, null), Is.Empty, "party and guild boards are apart");
    }

    /// <summary>The store search finds priced items of open stores by name, from another player, and never bound ones.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStoreSearchFindsOpenStoresItemsButNotBoundOnesAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var soul = new BasicModel.ItemDefinition { Name = "Jewel of Soul", Group = 14, Number = 14, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(bless);
        context.Configuration.Items.Add(soul);
        var seller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var buyer = await PlayerAsync(context, 100).ConfigureAwait(false);
        var closed = await PlayerAsync(context, 100).ConfigureAwait(false);

        var first = InventoryConstants.FirstStoreItemSlotIndex;
        await AddForSaleAsync(seller, bless, first, 1_000_000).ConfigureAwait(false);
        var bound = await AddForSaleAsync(seller, bless, (byte)(first + 1), 5).ConfigureAwait(false);
        await AddForSaleAsync(seller, soul, (byte)(first + 2), 500_000).ConfigureAwait(false);
        await AddForSaleAsync(seller, bless, (byte)(first + 3), null).ConfigureAwait(false);
        GiftItemRegistry.Register(new GiftItemTag(bound.EnsureSerial(), true, true, Guid.NewGuid(), "Test", "host", "test", DateTimeOffset.UtcNow));
        seller.SelectedCharacter!.StoreName = "Cheap jewels";
        seller.ShopStorage!.StoreOpen = true;
        await AddForSaleAsync(closed, bless, first, 1).ConfigureAwait(false);

        var (hits, total) = await S9StoreSearchService.SearchAndSendAsync(buyer, "bless").ConfigureAwait(false);
        Assert.That(total, Is.EqualTo(1), "one priced, unbound Jewel of Bless in an open store");
        var hit = hits.Single();
        Assert.That(hit.Seller, Is.EqualTo(seller.Name));
        Assert.That(hit.Store, Is.EqualTo("Cheap jewels"));
        Assert.That(hit.Price, Is.EqualTo(1_000_000));
        Assert.That(hit.SellerId, Is.EqualTo(seller.Id));

        Assert.That((await S9StoreSearchService.SearchAndSendAsync(buyer, "jewel").ConfigureAwait(false)).Total, Is.EqualTo(2));
        Assert.That((await S9StoreSearchService.SearchAndSendAsync(buyer, "j").ConfigureAwait(false)).Total, Is.Zero, "too short");
        var json = Mock.Get(buyer.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!).Invocations
            .Where(i => i.Method.Name == nameof(IHnmoS9ServerFeaturesViewPlugIn.ShowStoreSearchResultAsync))
            .Select(i => (string)i.Arguments[0]).ToList();
        Assert.That(json, Has.Count.EqualTo(3));
        Assert.That(json[2], Does.Contain("\"ok\":false"));

        seller.ShopStorage.StoreOpen = false;
        Assert.That((await S9StoreSearchService.SearchAsync(buyer, "bless").ConfigureAwait(false)).Total, Is.Zero, "the store closed");
    }

    private static async Task<Item> AddForSaleAsync(Player seller, BasicModel.ItemDefinition definition, byte slot, int? price)
    {
        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = 1;
        item.StorePrice = price;
        Assert.That(await seller.ShopStorage!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private static async Task<Player> PlayerAsync(IGameContext context, int level)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(context, Guid.NewGuid()).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "P" + Guid.NewGuid().ToString("N")[..8];
        player.Attributes![Stats.Level] = level;
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        }

        await ((GameContext)context).AddPlayerAsync(player).ConfigureAwait(false);
        return player;
    }

    private static string Command(string action, string? q = null, string? title = null, int? min = null, int? max = null, int? id = null, string? name = null)
        => JsonSerializer.Serialize(new { action, kind = "party", q, title, minLevel = min, maxLevel = max, id, name });

    private static async Task<JsonElement> StateAsync(Player player, string command)
    {
        await S9MatchingService.HandleAsync(player, command).ConfigureAwait(false);
        var json = (string)Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!).Invocations
            .Last(i => i.Method.Name == nameof(IHnmoS9ServerFeaturesViewPlugIn.ShowMatchingStateAsync)).Arguments[0];
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static IReadOnlyList<string> Notices(Player player)
        => Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!).Invocations
            .Where(i => i.Method.Name == nameof(IHnmoS9ServerFeaturesViewPlugIn.ShowMatchingNoticeAsync))
            .Select(i => (string)i.Arguments[0]).ToList();
}
