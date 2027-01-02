// <copyright file="S9MatchingAndStoreSearchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.S9Matching;
using HNMO.GameLogic.PlugIns.S9StoreSearch;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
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
    private DateTime _now;

    /// <summary>Clears the gift registry; a clock which moves 10 seconds per read (no cooldown unless a test stops it).</summary>
    [SetUp]
    public void SetUp()
    {
        GiftItemRegistry.ResetForTests();
        this._now = new DateTime(2026, 12, 12, 1, 0, 0, DateTimeKind.Utc);
        S9MatchingBoard.UtcNow = () => this._now = this._now.AddSeconds(10);
        S9StoreSearchService.UtcNow = () => this._now = this._now.AddSeconds(10);
    }

    /// <summary>Clears the gift registry and puts the clocks back.</summary>
    [TearDown]
    public void TearDown()
    {
        GiftItemRegistry.ResetForTests();
        S9MatchingBoard.UtcNow = () => DateTime.UtcNow;
        S9StoreSearchService.UtcNow = () => DateTime.UtcNow;
    }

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

    /// <summary>
    /// A guild accept end to end with a fake guild server: the applicant becomes a member through the guild server; a
    /// character below level 6 can neither ask to join nor be accepted (the rule of a guild request by hand).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AGuildAcceptMakesAMemberFromLevelSixAsync()
    {
        const uint guildId = 77;
        var guildServer = new Mock<IGuildServer>();
        guildServer.Setup(g => g.GetGuildAsync(guildId)).ReturnsAsync(new HNMO.Persistence.BasicModel.Guild { Name = "Knights" });
        guildServer.Setup(g => g.GetGuildListAsync(guildId)).ReturnsAsync(System.Collections.Immutable.ImmutableList.Create(new GuildListEntry { PlayerName = "Master" }));
        var created = new List<(uint Guild, Guid Character, string Name, GuildPosition Position)>();
        Player? joining = null;
        guildServer.Setup(g => g.CreateGuildMemberAsync(It.IsAny<uint>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<GuildPosition>(), It.IsAny<byte>()))
            .Callback<uint, Guid, string, GuildPosition, byte>((guild, character, name, position, _) =>
            {
                created.Add((guild, character, name, position));
                joining!.GuildStatus = new GuildMemberStatus(guild, position);
            })
            .Returns(ValueTask.FromResult(true));
        var context = CreateGameServer(guildServer.Object);
        var master = await PlayerAsync(context, 200).ConfigureAwait(false);
        master.GuildStatus = new GuildMemberStatus(guildId, GuildPosition.GuildMaster);
        var applicant = await PlayerAsync(context, 50).ConfigureAwait(false);
        var low = await PlayerAsync(context, 5).ConfigureAwait(false);
        var board = S9MatchingBoard.Of(context);

        Assert.That((await board.PostAsync(master, S9MatchingKind.Guild, "Knights recruit", 1, 400).ConfigureAwait(false)).Success, Is.True);
        var listing = board.ListingOf(master, S9MatchingKind.Guild)!;
        Assert.That(listing.Guild, Is.EqualTo("Knights"));
        Assert.That(board.Join(low, S9MatchingKind.Guild, listing.Id).Error, Is.EqualTo(S9MatchingError.GuildLevel), "below level 6 can't ask");
        Assert.That(board.Join(applicant, S9MatchingKind.Guild, listing.Id).Success, Is.True);

        // An applicant who fell below level 6 (e.g. another character on a reconnect) can't be accepted either.
        applicant.Attributes![Stats.Level] = 5;
        Assert.That((await board.AcceptAsync(master, S9MatchingKind.Guild, applicant.Name).ConfigureAwait(false)).Error, Is.EqualTo(S9MatchingError.GuildLevel));
        Assert.That(created, Is.Empty);

        applicant.Attributes[Stats.Level] = 50;
        joining = applicant;
        var accepted = await board.AcceptAsync(master, S9MatchingKind.Guild, applicant.Name).ConfigureAwait(false);
        Assert.That(accepted.Success, Is.True);
        Assert.That(created, Is.EqualTo(new[] { (guildId, applicant.SelectedCharacter!.Id, applicant.SelectedCharacter.Name, GuildPosition.NormalMember) }));
        Assert.That(applicant.GuildStatus?.GuildId, Is.EqualTo(guildId));
        Assert.That(accepted.Notices.Single(), Is.EqualTo((applicant, "accepted", master.Name)));
        Assert.That(board.ApplicantsOf(master, S9MatchingKind.Guild), Is.Empty);
    }

    [Test]
    public async Task AGuildAcceptReturnsBusyWhenGuildServerRefusesOrFailsAsync()
    {
        const uint guildId = 78;
        var guildServer = new Mock<IGuildServer>();
        guildServer.Setup(g => g.GetGuildAsync(guildId)).ReturnsAsync(new HNMO.Persistence.BasicModel.Guild { Name = "Shield" });
        guildServer.Setup(g => g.GetGuildListAsync(guildId)).ReturnsAsync(System.Collections.Immutable.ImmutableList.Create(new GuildListEntry { PlayerName = "Master" }));
        guildServer.Setup(g => g.CreateGuildMemberAsync(It.IsAny<uint>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<GuildPosition>(), It.IsAny<byte>()))
            .Returns(ValueTask.FromResult(false));

        var context = CreateGameServer(guildServer.Object);
        var master = await PlayerAsync(context, 200).ConfigureAwait(false);
        master.GuildStatus = new GuildMemberStatus(guildId, GuildPosition.GuildMaster);
        var applicant = await PlayerAsync(context, 50).ConfigureAwait(false);
        var board = S9MatchingBoard.Of(context);

        Assert.That((await board.PostAsync(master, S9MatchingKind.Guild, "Shield recruit", 1, 400).ConfigureAwait(false)).Success, Is.True);
        var listing = board.ListingOf(master, S9MatchingKind.Guild)!;
        Assert.That(board.Join(applicant, S9MatchingKind.Guild, listing.Id).Success, Is.True);

        var result = await board.AcceptAsync(master, S9MatchingKind.Guild, applicant.Name).ConfigureAwait(false);
        Assert.That(result.Error, Is.EqualTo(S9MatchingError.Busy));
    }

    /// <summary>A player can post or ask to join once per 3 seconds; the window gets a clear message.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MatchingPostsAndJoinsHaveACooldownAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var leader = await PlayerAsync(context, 100).ConfigureAwait(false);
        var member = await PlayerAsync(context, 100).ConfigureAwait(false);
        var board = S9MatchingBoard.Of(context);
        S9MatchingBoard.UtcNow = () => this._now;

        Assert.That((await board.PostAsync(leader, S9MatchingKind.Party, "First", 1, 400).ConfigureAwait(false)).Success, Is.True);
        Assert.That((await board.PostAsync(leader, S9MatchingKind.Party, "Second", 1, 400).ConfigureAwait(false)).Error, Is.EqualTo(S9MatchingError.TooFast));
        var id = board.ListingOf(leader, S9MatchingKind.Party)!.Id;
        Assert.That(board.Join(member, S9MatchingKind.Party, id).Success, Is.True, "another player has a cooldown of their own");
        Assert.That(board.Join(member, S9MatchingKind.Party, id).Error, Is.EqualTo(S9MatchingError.TooFast));

        var state = await StateAsync(leader, Command("post", title: "Third", min: 1, max: 400)).ConfigureAwait(false);
        Assert.That(state.GetProperty("error").GetString(), Is.EqualTo("tooFast"));
        Assert.That(state.GetProperty("message").GetString(), Does.Contain("Wait 3 seconds"));

        this._now = this._now.AddSeconds(3);
        Assert.That((await board.PostAsync(leader, S9MatchingKind.Party, "Fourth", 1, 400).ConfigureAwait(false)).Success, Is.True, "after 3 seconds");
        Assert.That(board.ListingOf(leader, S9MatchingKind.Party)!.Title, Is.EqualTo("Fourth"));
    }

    /// <summary>The listing shows the party size of the server's configuration, not a fixed 5.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheListingShowsTheConfiguredPartySizeAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.MaximumPartySize = 7;
        var leader = await PlayerAsync(context, 100).ConfigureAwait(false);
        await S9MatchingService.HandleAsync(leader, Command("post", title: "Seven", min: 1, max: 400)).ConfigureAwait(false);
        var listing = (await StateAsync(leader, Command("list")).ConfigureAwait(false)).GetProperty("listings").EnumerateArray().Single();
        Assert.That(listing.GetProperty("members").GetInt32(), Is.EqualTo(1));
        Assert.That(listing.GetProperty("maxMembers").GetInt32(), Is.EqualTo(7));
    }

    /// <summary>
    /// The store search checks the name first: an item whose name doesn't match never asks the gift registry (which can
    /// ask the database); a matching one does.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStoreSearchChecksTheNameBeforeTheBoundTagAsync()
    {
        var store = new CountingGiftStore();
        GiftItemRegistry.Configure(store);
        var context = GameContextTestHelper.CreateGameContext();
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var soul = new BasicModel.ItemDefinition { Name = "Jewel of Soul", Group = 14, Number = 14, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(bless);
        context.Configuration.Items.Add(soul);
        var seller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var buyer = await PlayerAsync(context, 100).ConfigureAwait(false);
        var first = InventoryConstants.FirstStoreItemSlotIndex;
        for (var i = 0; i < 5; i++)
        {
            (await AddForSaleAsync(seller, soul, (byte)(first + i), 10).ConfigureAwait(false)).EnsureSerial();
        }

        (await AddForSaleAsync(seller, bless, (byte)(first + 5), 10).ConfigureAwait(false)).EnsureSerial();
        seller.ShopStorage!.StoreOpen = true;

        Assert.That((await S9StoreSearchService.SearchAsync(buyer, "bless").ConfigureAwait(false)).Total, Is.EqualTo(1));
        Assert.That(store.Reads, Is.EqualTo(1), "only the matching item asks for its tag");
    }

    /// <summary>A player can search once per 2 seconds; the answer says why, and the search runs again after.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStoreSearchHasACooldownAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(bless);
        var seller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var buyer = await PlayerAsync(context, 100).ConfigureAwait(false);
        await AddForSaleAsync(seller, bless, InventoryConstants.FirstStoreItemSlotIndex, 10).ConfigureAwait(false);
        seller.ShopStorage!.StoreOpen = true;
        S9StoreSearchService.UtcNow = () => this._now;

        Assert.That((await S9StoreSearchService.SearchAndSendAsync(buyer, "bless").ConfigureAwait(false)).Total, Is.EqualTo(1));
        Assert.That((await S9StoreSearchService.SearchAndSendAsync(buyer, "bless").ConfigureAwait(false)).Total, Is.Zero, "too soon");
        Assert.That((await S9StoreSearchService.SearchAndSendAsync(seller, "bless").ConfigureAwait(false)).Total, Is.EqualTo(1), "another player");
        var last = Mock.Get(buyer.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!).Invocations
            .Last(i => i.Method.Name == nameof(IHnmoS9ServerFeaturesViewPlugIn.ShowStoreSearchResultAsync)).Arguments[0] as string;
        Assert.That(last, Does.Contain("\"error\":\"cooldown\"").And.Contain("Wait 2 seconds"));

        this._now = this._now.AddSeconds(2);
        Assert.That((await S9StoreSearchService.SearchAndSendAsync(buyer, "bless").ConfigureAwait(false)).Total, Is.EqualTo(1), "after 2 seconds");
    }

    /// <summary>One search looks at no more than <see cref="S9StoreSearchService.MaximumItemsScanned"/> store items and says so.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStoreSearchScansAtMostTheCapAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(bless);
        var buyer = await PlayerAsync(context, 100).ConfigureAwait(false);
        var perStore = InventoryConstants.StoreSize;
        var sellers = (S9StoreSearchService.MaximumItemsScanned / perStore) + 2;
        for (var s = 0; s < sellers; s++)
        {
            var seller = await PlayerAsync(context, 100).ConfigureAwait(false);
            for (var i = 0; i < perStore; i++)
            {
                await AddForSaleAsync(seller, bless, (byte)(InventoryConstants.FirstStoreItemSlotIndex + i), 10).ConfigureAwait(false);
            }

            seller.ShopStorage!.StoreOpen = true;
        }

        var (_, total, partial) = await S9StoreSearchService.SearchWithScanAsync(buyer, "bless").ConfigureAwait(false);
        Assert.That(partial, Is.True);
        Assert.That(total, Is.EqualTo(S9StoreSearchService.MaximumItemsScanned));
        await S9StoreSearchService.SearchAndSendAsync(buyer, "bless").ConfigureAwait(false);
        var json = Mock.Get(buyer.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!).Invocations
            .Last(i => i.Method.Name == nameof(IHnmoS9ServerFeaturesViewPlugIn.ShowStoreSearchResultAsync)).Arguments[0] as string;
        Assert.That(json, Does.Contain("\"partial\":true").And.Contain("only a part was searched"));
    }

    /// <summary>
    /// Restricted maps (event mini-game entrance maps and battle zones) are excluded from search results,
    /// while normal public maps keep map + X/Y (T3).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoreSearchExcludesRestrictedMapsWhileKeepingPublicMapCoordinatesAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(bless);

        var publicMap = await context.GetMapAsync(0).ConfigureAwait(false);
        var eventMapDef = new BasicModel.GameMapDefinition { Number = 11, Name = "Blood Castle 1", TerrainData = new byte[ushort.MaxValue + 3] };
        var battleMapDef = new BasicModel.GameMapDefinition { Number = 63, Name = "Vulcanus", BattleZone = new BasicModel.BattleZoneDefinition(), TerrainData = new byte[ushort.MaxValue + 3] };
        context.Configuration.Maps.Add(eventMapDef);
        context.Configuration.Maps.Add(battleMapDef);
        context.Configuration.MiniGameDefinitions.Add(new BasicModel.MiniGameDefinition
        {
            Type = HNMO.DataModel.Configuration.MiniGameType.BloodCastle,
            Entrance = new BasicModel.ExitGate { Map = eventMapDef },
        });
        var eventMap = await context.GetMapAsync(11).ConfigureAwait(false);
        var battleMap = await context.GetMapAsync(63).ConfigureAwait(false);

        var buyer = await PlayerAsync(context, 100).ConfigureAwait(false);
        var publicSeller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var eventSeller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var battleSeller = await PlayerAsync(context, 100).ConfigureAwait(false);

        await publicSeller.WarpToAsync(new BasicModel.ExitGate { Map = publicMap!.Definition, X1 = 120, X2 = 120, Y1 = 130, Y2 = 130 }).ConfigureAwait(false);
        await publicSeller.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await eventSeller.WarpToAsync(new BasicModel.ExitGate { Map = eventMap!.Definition, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }).ConfigureAwait(false);
        await eventSeller.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await battleSeller.WarpToAsync(new BasicModel.ExitGate { Map = battleMap!.Definition, X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }).ConfigureAwait(false);
        await battleSeller.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        await AddForSaleAsync(publicSeller, bless, InventoryConstants.FirstStoreItemSlotIndex, 500).ConfigureAwait(false);
        await AddForSaleAsync(eventSeller, bless, InventoryConstants.FirstStoreItemSlotIndex, 500).ConfigureAwait(false);
        await AddForSaleAsync(battleSeller, bless, InventoryConstants.FirstStoreItemSlotIndex, 500).ConfigureAwait(false);
        publicSeller.ShopStorage!.StoreOpen = true;
        eventSeller.ShopStorage!.StoreOpen = true;
        battleSeller.ShopStorage!.StoreOpen = true;

        var (hits, total) = await S9StoreSearchService.SearchAsync(buyer, "bless").ConfigureAwait(false);
        Assert.That(total, Is.EqualTo(1));
        Assert.That(hits, Has.Count.EqualTo(1));
        Assert.That(hits[0].Seller, Is.EqualTo(publicSeller.Name));
        Assert.That(hits[0].Map, Is.EqualTo(0));
        Assert.That((hits[0].X, hits[0].Y), Is.EqualTo((120, 130)));
    }

    /// <summary>
    /// Store search uses the server's WarpList rule: Lorencia is found while Land of Trials, Kalima 1,
    /// Kalima 7, and event maps are excluded.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoreSearchExcludesNonWarpableMapsLikeLandOfTrialsAndKalimaAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(bless);

        var lorenciaDef = context.Configuration.Maps.First(m => m.Number == 0);
        var lorenciaGate = new BasicModel.ExitGate { Map = lorenciaDef, X1 = 120, X2 = 120, Y1 = 130, Y2 = 130 };
        context.Configuration.WarpList.Add(new BasicModel.WarpInfo { Index = 1, Name = "Lorencia", Gate = lorenciaGate });

        var landOfTrialsDef = new BasicModel.GameMapDefinition { Number = 31, Name = "Land of Trials", TerrainData = new byte[ushort.MaxValue + 3] };
        var kalima1Def = new BasicModel.GameMapDefinition { Number = 24, Name = "Kalima 1", TerrainData = new byte[ushort.MaxValue + 3] };
        var kalima7Def = new BasicModel.GameMapDefinition { Number = 36, Name = "Kalima 7", TerrainData = new byte[ushort.MaxValue + 3] };
        var eventMapDef = new BasicModel.GameMapDefinition { Number = 11, Name = "Blood Castle 1", TerrainData = new byte[ushort.MaxValue + 3] };
        context.Configuration.Maps.Add(landOfTrialsDef);
        context.Configuration.Maps.Add(kalima1Def);
        context.Configuration.Maps.Add(kalima7Def);
        context.Configuration.Maps.Add(eventMapDef);
        context.Configuration.MiniGameDefinitions.Add(new BasicModel.MiniGameDefinition
        {
            Type = HNMO.DataModel.Configuration.MiniGameType.BloodCastle,
            Entrance = new BasicModel.ExitGate { Map = eventMapDef },
        });

        var buyer = await PlayerAsync(context, 100).ConfigureAwait(false);
        var lorenciaSeller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var trialsSeller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var kalima1Seller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var kalima7Seller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var eventSeller = await PlayerAsync(context, 100).ConfigureAwait(false);

        await lorenciaSeller.WarpToAsync(lorenciaGate).ConfigureAwait(false);
        await lorenciaSeller.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await trialsSeller.WarpToAsync(new BasicModel.ExitGate { Map = landOfTrialsDef, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }).ConfigureAwait(false);
        await trialsSeller.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await kalima1Seller.WarpToAsync(new BasicModel.ExitGate { Map = kalima1Def, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }).ConfigureAwait(false);
        await kalima1Seller.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await kalima7Seller.WarpToAsync(new BasicModel.ExitGate { Map = kalima7Def, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }).ConfigureAwait(false);
        await kalima7Seller.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await eventSeller.WarpToAsync(new BasicModel.ExitGate { Map = eventMapDef, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }).ConfigureAwait(false);
        await eventSeller.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        foreach (var seller in new[] { lorenciaSeller, trialsSeller, kalima1Seller, kalima7Seller, eventSeller })
        {
            await AddForSaleAsync(seller, bless, InventoryConstants.FirstStoreItemSlotIndex, 500).ConfigureAwait(false);
            seller.ShopStorage!.StoreOpen = true;
        }

        var (hits, total) = await S9StoreSearchService.SearchAsync(buyer, "bless").ConfigureAwait(false);
        Assert.That(total, Is.EqualTo(1));
        Assert.That(hits, Has.Count.EqualTo(1));
        Assert.That(hits[0].Seller, Is.EqualTo(lorenciaSeller.Name));
        Assert.That(hits[0].Map, Is.EqualTo(0));
    }

    /// <summary>
    /// Two buyers racing for the same personal store item: serialized by StoreLock so exactly one succeeds and pays (T3).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoBuyersRacingForSamePersonalStoreItemAllowsOnlyOnePurchaseAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.MaximumInventoryMoney = int.MaxValue;
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, IsPersonalStoreSellable = true };
        context.Configuration.Items.Add(bless);

        var seller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var buyer1 = await PlayerAsync(context, 100).ConfigureAwait(false);
        var buyer2 = await PlayerAsync(context, 100).ConfigureAwait(false);
        buyer1.Money = 10_000;
        buyer2.Money = 10_000;

        await AddForSaleAsync(seller, bless, InventoryConstants.FirstStoreItemSlotIndex, 1_000).ConfigureAwait(false);
        seller.ShopStorage!.StoreOpen = true;

        var action = new HNMO.GameLogic.PlayerActions.PlayerStore.BuyRequestAction();
        using (await seller.ShopStorage.StoreLock.LockAsync().ConfigureAwait(false))
        {
            var t1 = action.BuyItemAsync(buyer1, seller, InventoryConstants.FirstStoreItemSlotIndex).AsTask();
            var t2 = action.BuyItemAsync(buyer2, seller, InventoryConstants.FirstStoreItemSlotIndex).AsTask();
            // Release StoreLock so both queued buyers race.
            await Task.Delay(20).ConfigureAwait(false);
            // Lock is disposed at end of using block.
            _ = (t1, t2);
        }

        // Re-run with explicit barrier: hold StoreLock, start both tasks, release lock, await both.
        var seller2 = await PlayerAsync(context, 100).ConfigureAwait(false);
        var b1 = await PlayerAsync(context, 100).ConfigureAwait(false);
        var b2 = await PlayerAsync(context, 100).ConfigureAwait(false);
        b1.Money = 10_000;
        b2.Money = 10_000;
        await AddForSaleAsync(seller2, bless, InventoryConstants.FirstStoreItemSlotIndex, 1_000).ConfigureAwait(false);
        seller2.ShopStorage!.StoreOpen = true;

        Task race1;
        Task race2;
        using (await seller2.ShopStorage.StoreLock.LockAsync().ConfigureAwait(false))
        {
            race1 = action.BuyItemAsync(b1, seller2, InventoryConstants.FirstStoreItemSlotIndex).AsTask();
            race2 = action.BuyItemAsync(b2, seller2, InventoryConstants.FirstStoreItemSlotIndex).AsTask();
        }

        await Task.WhenAll(race1, race2).ConfigureAwait(false);

        var b1Items = b1.Inventory!.Items.Count(i => i.Definition == bless);
        var b2Items = b2.Inventory!.Items.Count(i => i.Definition == bless);
        Assert.That(b1Items + b2Items, Is.EqualTo(1), "Exactly one buyer must receive the item.");
        Assert.That(b1.Money + b2.Money, Is.EqualTo(19_000), "Exactly one buyer must be debited 1,000.");
        Assert.That(seller2.Money, Is.EqualTo(1_000));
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

    private static IGameServerContext CreateGameServer(IGuildServer guildServer)
    {
        var gameConfiguration = new BasicModel.GameConfiguration { MaximumPartySize = 5 };
        gameConfiguration.Maps.Add(new BasicModel.GameMapDefinition { TerrainData = new byte[ushort.MaxValue + 3] });
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameServer = new GameServerContext(
            new BasicModel.GameServerDefinition { GameConfiguration = gameConfiguration, ServerConfiguration = new HNMO.DataModel.Configuration.GameServerConfiguration() },
            guildServer,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(new List<PlugInConfiguration>(), new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameServer.PlugInManager;
        mapInitializer.PathFinderPool = gameServer.PathFinderPool;
        return gameServer;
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

    private sealed class CountingGiftStore : IGiftItemStore
    {
        private readonly Dictionary<Guid, GiftItemTag> _tags = [];

        public int Reads { get; private set; }

        public void Upsert(GiftItemTag tag) => this._tags[tag.Serial] = tag;

        public GiftItemTag? TryGet(Guid serial)
        {
            this.Reads++;
            return this._tags.GetValueOrDefault(serial);
        }
    }

    /// <summary>Currency name lookup runs inside <see cref="CultureHelper.SetTemporaryCulture"/> with the searching player's culture.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task StoreSearchResolvesCurrencyNameWithPlayerCultureAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(bless);
        var seller = await PlayerAsync(context, 100).ConfigureAwait(false);
        var buyer = await PlayerAsync(context, 100).ConfigureAwait(false);
        buyer.Culture = System.Globalization.CultureInfo.GetCultureInfo("vi");
        await AddForSaleAsync(seller, bless, InventoryConstants.FirstStoreItemSlotIndex, 10).ConfigureAwait(false);
        seller.ShopStorage!.StoreOpen = true;

        var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
        try
        {
            var (hits, total) = await S9StoreSearchService.SearchAsync(buyer, "bless").ConfigureAwait(false);
            Assert.That(total, Is.EqualTo(1));
            Assert.That(hits[0].Currency, Is.Not.Empty);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
