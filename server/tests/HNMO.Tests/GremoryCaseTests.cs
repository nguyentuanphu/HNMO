// <copyright file="GremoryCaseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The Gremory Case (in memory): the claim is checked by the server and given once; a full bag, a busy player, a
/// failed save, an expired reward, another Realm, a wrong auth code or another owner change nothing; at most 50 rewards
/// per view, the oldest goes first.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class GremoryCaseTests
{
    private const byte FirstBagSlot = 12;

    private DateTime _now;

    /// <summary>A fixed clock and the Season 9 Realm.</summary>
    [SetUp]
    public void SetUp()
    {
        this._now = new DateTime(2026, 12, 12, 1, 0, 0, DateTimeKind.Utc);
        GremoryCaseStore.UtcNow = () => this._now;
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.SeasonNine;
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>Puts the clock and the Realm back.</summary>
    [TearDown]
    public void TearDown()
    {
        GremoryCaseStore.UtcNow = () => DateTime.UtcNow;
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.Current;
        GremoryCaseService.KeepsMiniGameRewardsOverride = null;
        GremoryCaseService.EventRewardExpiryDaysOverride = null;
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>A claim puts the item in the bag and takes the reward; a second claim (double click) gets "gone".</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClaimGivesTheItemOnceAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Gone));

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1), "one item");
        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Is.Empty, "the reward is gone from the list");
        var rows = await RowsAsync(player).ConfigureAwait(false);
        Assert.That(rows.Count(r => r.Kind == GremoryCaseStore.ClaimKind), Is.EqualTo(1), "one claim row");
        Assert.That(rows.Single(r => r.Id == id).PendingCount, Is.Zero);
    }

    /// <summary>Two claims of the same reward at the same time give it once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoClaimsAtOnceGiveItOnceAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        var results = await Task.WhenAll(
            GremoryCaseClaim.ClaimAsync(player, id, auth).AsTask(),
            GremoryCaseClaim.ClaimAsync(player, id, auth).AsTask()).ConfigureAwait(false);

        Assert.That(results.Count(r => r == GremoryCaseClaimError.None), Is.EqualTo(1));
        Assert.That(results.Count(r => r == GremoryCaseClaimError.Gone), Is.EqualTo(1));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
    }

    /// <summary>A reconnect (the session forgets the list) and a claim of an already claimed reward: nothing more.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AReconnectCantClaimAgainAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));

        GremoryCaseClaim.Forget(player);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NotLoaded), "not loaded after the reconnect");
        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Is.Empty);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Gone));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
    }

    /// <summary>Without a loaded list the claim is refused (the reference's "data not loaded").</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClaimNeedsTheLoadedListAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = (await GremoryCaseStore.ListAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, player.Account!.GetId(), player.SelectedCharacter!.GetId(), NullLogger.Instance).ConfigureAwait(false)).Single().Reward.AuthCode;

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NotLoaded));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
    }

    /// <summary>A wrong auth code, an unknown id and a reward of another account are "not found".</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AWrongAuthCodeOrOwnerIsNotFoundAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth == int.MaxValue ? 1 : auth + 1).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NotFound), "wrong auth code");
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, Guid.NewGuid(), auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NotFound), "unknown id");

        // Another account on the same server, with the right id and code.
        var other = await CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        await this.ListAsync(other.Player).ConfigureAwait(false);
        Assert.That(await GremoryCaseClaim.ClaimAsync(other.Player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NotFound), "another account");

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel) + other.Player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None), "the owner still can");
    }

    /// <summary>A character reward is only in its own character's view; an account reward is in every character's.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ViewsFollowTheStorageAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var own = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var shared = await AddAsync(player, jewel, GremoryCaseStorage.Account).ConfigureAwait(false);

        // The same account with another character.
        var second = await CreatePlayerAsync(player.GameContext, player.Account).ConfigureAwait(false);
        var list = await this.ListAsync(second.Player).ConfigureAwait(false);
        Assert.That(list.Select(e => e.Id), Is.EqualTo(new[] { shared }), "only the account reward");
        var ownAuth = await this.AuthOfAsync(player, own).ConfigureAwait(false);
        Assert.That(await GremoryCaseClaim.ClaimAsync(second.Player, own, ownAuth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NotFound), "another character's reward");
        Assert.That(await GremoryCaseClaim.ClaimAsync(second.Player, shared, list.Single().Reward.AuthCode).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None), "the account reward");

        var first = await this.ListAsync(player).ConfigureAwait(false);
        Assert.That(first.Select(e => e.Id), Is.EqualTo(new[] { own }), "the account reward was claimed by the other character");
    }

    /// <summary>A full bag leaves the reward where it is; with room it is claimed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFullBagKeepsTheRewardAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);
        var fillers = await FillBagAsync(player).ConfigureAwait(false);

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NoSpace));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Has.Count.EqualTo(1), "still waiting");

        await player.Inventory.RemoveItemAsync(fillers[0]).ConfigureAwait(false);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
        Assert.That(player.Inventory.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
    }

    /// <summary>A busy player (an NPC window, an open personal store, dead) can't claim.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABusyPlayerCantClaimAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        player.IsAlive = false;
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Busy), "dead");
        player.IsAlive = true;

        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Busy), "NPC window");
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.True);

        player.ShopStorage!.StoreOpen = true;
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Busy), "store open");
        player.ShopStorage.StoreOpen = false;

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None), "not busy any more");
    }

    /// <summary>A save which fails takes the item out of the bag again; the reward waits and is claimed once later.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFailedSaveChangesNothingAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);
        var fails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => fails);

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.SaveFailed));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero, "taken back");
        Assert.That((await RowsAsync(player).ConfigureAwait(false)).Single(r => r.Id == id).PendingCount, Is.EqualTo(1), "still waiting");

        fails = false;
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
        Assert.That(player.Inventory.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
    }

    /// <summary>An expired reward is removed when the list is read, and a claim of it is "gone".</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnExpiredRewardIsRemovedAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character, days: 7).ConfigureAwait(false);
        var keep = await AddAsync(player, jewel, GremoryCaseStorage.Character, days: 0).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        this._now = this._now.AddDays(7);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Gone), "expired at the claim");
        Assert.That((await this.ListAsync(player).ConfigureAwait(false)).Select(e => e.Id), Is.EqualTo(new[] { keep }), "no expiry stays");
        var rows = await RowsAsync(player).ConfigureAwait(false);
        Assert.That(rows.Single(r => r.Id == id).PendingCount, Is.Zero);
        Assert.That(rows.Count(r => r.Kind == GremoryCaseStore.RemovedKind), Is.EqualTo(1), "one removal row");
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
    }

    /// <summary>The 51st reward of a view removes the oldest; an account reward counts in every character's view.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheFiftyFirstRewardRemovesTheOldestAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var ids = new List<Guid>();
        for (var i = 0; i < GremoryCaseStore.MaximumPerView; i++)
        {
            ids.Add(await AddAsync(player, jewel, i == 0 ? GremoryCaseStorage.Account : GremoryCaseStorage.Character).ConfigureAwait(false));
            this._now = this._now.AddSeconds(1);
        }

        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Has.Count.EqualTo(50));
        var newest = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);

        var list = await this.ListAsync(player).ConfigureAwait(false);
        Assert.That(list, Has.Count.EqualTo(50));
        Assert.That(list.Select(e => e.Id), Does.Not.Contain(ids[0]), "the oldest (the account reward) went");
        Assert.That(list.Select(e => e.Id), Does.Contain(newest));
        Assert.That(list.Select(e => e.Id), Does.Contain(ids[1]));
    }

    /// <summary>A reward of the other Realm (written by the Season 6.3 server) is neither listed nor claimable.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnotherRealmsRewardIsRefusedAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.SeasonSix;
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Account).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.SeasonNine;
        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Is.Empty);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NotFound));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
    }

    /// <summary>A gift arrives bound with its K3 trace; an event reward has no gift tag.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AGiftArrivesBoundAndTracedAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var gift = await AddAsync(player, jewel, GremoryCaseStorage.Account, gift: (true, "host", "Compensation for the outage")).ConfigureAwait(false);
        var reward = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var giftAuth = await this.AuthOfAsync(player, gift).ConfigureAwait(false);
        var rewardAuth = await this.AuthOfAsync(player, reward).ConfigureAwait(false);

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, gift, giftAuth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
        var giftItem = player.Inventory!.Items.Single(i => i.Definition == jewel);
        var tag = GiftItemRegistry.GetTag(giftItem.Serial);
        Assert.That(tag, Is.Not.Null);
        Assert.That(tag!.IsBound, Is.True);
        Assert.That(tag.Source, Is.EqualTo("GremoryCase"));
        Assert.That(tag.GrantedBy, Is.EqualTo("host"));
        Assert.That(tag.Reason, Is.EqualTo("Compensation for the outage"));
        Assert.That(tag.GiftId, Is.EqualTo(gift));

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, reward, rewardAuth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
        var eventItem = player.Inventory.Items.Single(i => i.Definition == jewel && i != giftItem);
        Assert.That(GiftItemRegistry.GetTag(eventItem.Serial), Is.Null, "an event reward is no gift");
    }

    /// <summary>
    /// K3: a bound item put into the case (an overflow) is kept as a bound reward with its trace, and the item made
    /// when it's claimed is bound again; a free item comes back free.
    /// </summary>
    /// <param name="bound">Whether the item is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABoundItemPutInTheCaseComesBackBoundAsync(bool bound)
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var item = new TemporaryItem { Definition = jewel, Durability = 1 };
        if (bound)
        {
            GiftItemRegistry.Register(new GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Launch event winner", DateTimeOffset.UtcNow));
        }

        var added = await GremoryCaseService.AddForCharacterAsync(player, item, GremoryCaseSource.BloodCastle, 7).ConfigureAwait(false);
        Assert.That(added.Added, Is.True);
        var auth = await this.AuthOfAsync(player, added.Id).ConfigureAwait(false);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, added.Id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));

        var claimed = player.Inventory!.Items.Single(i => i.Definition == jewel);
        Assert.That(claimed.Serial, Is.Not.EqualTo(item.Serial), "a new item is made");
        Assert.That(GiftItemRegistry.IsBound(claimed.Serial), Is.EqualTo(bound));
        if (bound)
        {
            Assert.That(GiftItemRegistry.GetTag(claimed.Serial)!.GrantedBy, Is.EqualTo("host"));
        }
    }

    /// <summary>
    /// K3: a bound item that goes through the case keeps its binding time, so the auto-unbind clock doesn't start again
    /// when it's claimed. Before, the claimed item's tag had the claim time.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClaimedBoundItemKeepsItsBindingTimeAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var item = new TemporaryItem { Definition = jewel, Durability = 1 };
        var boundAt = DateTimeOffset.UtcNow.AddDays(-10);
        GiftItemRegistry.Register(new GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Launch event winner", boundAt));

        var added = await GremoryCaseService.AddForCharacterAsync(player, item, GremoryCaseSource.BloodCastle, 7).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, added.Id).ConfigureAwait(false);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, added.Id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));

        var claimed = player.Inventory!.Items.Single(i => i.Definition == jewel);
        Assert.That(GiftItemRegistry.GetTag(claimed.Serial)!.CreatedAtUtc, Is.EqualTo(boundAt));
        Assert.That(HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(GremoryCaseService.BoundOriginKey(added.Id)), Is.Null, "N4: the marker is closed on claim");
    }

    /// <summary>
    /// K3 (N4): the binding-time marker of a bound reward is closed when the reward is removed (cap eviction, expiry),
    /// so no marker outlives its reward; while it waits the marker is there.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARemovedBoundRewardClosesItsMarkerAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var item = new TemporaryItem { Definition = jewel, Durability = 1 };
        GiftItemRegistry.Register(new GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Launch event winner", DateTimeOffset.UtcNow.AddDays(-3)));
        var added = await GremoryCaseService.AddForCharacterAsync(player, item, GremoryCaseSource.BloodCastle, 7).ConfigureAwait(false);
        var key = GremoryCaseService.BoundOriginKey(added.Id);
        Assert.That(HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(key), Is.Not.Null, "the marker waits with the reward");

        Assert.That(await GremoryCaseStore.RemoveAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, player.Account!.GetId(), added.Id, "cap", NullLogger.Instance).ConfigureAwait(false), Is.True);

        Assert.That(HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(key), Is.Null);
    }

    /// <summary>The item comes back with its level, durability, skill and options.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheItemKeepsItsDataAsync()
    {
        var (player, _) = await CreatePlayerAsync().ConfigureAwait(false);
        var luck = new BasicModel.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Luck, Number = 0 };
        var excellent = new BasicModel.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Excellent, Number = 2 };
        var options = new BasicModel.ItemOptionDefinition { Name = "sword options" };
        options.PossibleOptions.Add(luck);
        options.PossibleOptions.Add(excellent);
        var sword = new BasicModel.ItemDefinition { Name = "Test Sword", Group = 0, Number = 77, Width = 1, Height = 3, Durability = 40, MaximumItemLevel = 15 };
        sword.PossibleItemOptions.Add(options);
        player.GameContext.Configuration.Items.Add(sword);

        var source = new TemporaryItem { Definition = sword, Level = 9, Durability = 33, HasSkill = false };
        source.ItemOptions.Add(new ItemOptionLink { ItemOption = luck });
        source.ItemOptions.Add(new ItemOptionLink { ItemOption = excellent });
        var data = GremoryCaseItem.From(source);
        Assert.That(data.HasLuck(), Is.True);
        Assert.That(data.ExcellentBits(), Is.EqualTo(2));

        var result = await GremoryCaseStore.AddAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, player.Account!.GetId(), GremoryCaseStorage.Character, player.SelectedCharacter!.GetId(), player.Name, data, GremoryCaseSource.BloodCastle, 7, null, "game", NullLogger.Instance).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, result.Id).ConfigureAwait(false);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, result.Id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));

        var item = player.Inventory!.Items.Single(i => i.Definition == sword);
        Assert.That(item.Level, Is.EqualTo(9));
        Assert.That(item.Durability, Is.EqualTo(33));
        Assert.That(item.ItemOptions.Select(o => o.ItemOption), Is.EquivalentTo(new[] { luck, excellent }));
    }

    /// <summary>The Gremory Case source of each mini game.</summary>
    [Test]
    public void MiniGamesMapToTheirSources()
    {
        Assert.That(GremoryCaseService.SourceOf(MiniGameType.BloodCastle), Is.EqualTo(GremoryCaseSource.BloodCastle));
        Assert.That(GremoryCaseService.SourceOf(MiniGameType.DevilSquare), Is.EqualTo(GremoryCaseSource.DevilSquare));
        Assert.That(GremoryCaseService.SourceOf(MiniGameType.ChaosCastle), Is.EqualTo(GremoryCaseSource.ChaosCastle));
        Assert.That(GremoryCaseService.SourceOf(MiniGameType.IllusionTemple), Is.EqualTo(GremoryCaseSource.IllusionTemple));
    }

    /// <summary>Season 9, full bag: the real mini game reward goes to the case (the host's expiry), nothing on the ground.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SeasonNineFullBagRewardGoesToTheCaseAsync()
    {
        GremoryCaseService.KeepsMiniGameRewardsOverride = true;
        GremoryCaseService.EventRewardExpiryDaysOverride = 3;
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        await FillBagAsync(player).ConfigureAwait(false);

        await GiveMiniGameRewardAsync(player, jewel).ConfigureAwait(false);

        var entry = (await this.ListAsync(player).ConfigureAwait(false)).Single();
        Assert.That(entry.Reward.Item.Number, Is.EqualTo(jewel.Number));
        Assert.That(entry.Reward.ExpiresAtUnixMs, Is.EqualTo(new DateTimeOffset(this._now.AddDays(3)).ToUnixTimeMilliseconds()), "the host's expiry");
        Assert.That(Drops(player), Is.Empty);
        Assert.That(GremoryNotices(player), Has.Count.EqualTo(1));
    }

    /// <summary>Season 6, full bag: the real mini game reward drops on the ground as before; the case stays empty.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SeasonSixFullBagRewardDropsAsync()
    {
        GremoryCaseService.KeepsMiniGameRewardsOverride = false;
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        await FillBagAsync(player).ConfigureAwait(false);

        await GiveMiniGameRewardAsync(player, jewel).ConfigureAwait(false);

        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Is.Empty);
        Assert.That(Drops(player).Select(d => d.Item.Definition), Is.EqualTo(new[] { jewel }));
    }

    /// <summary>A bag with space gets the real mini game reward, on Season 9 too; the case and the ground stay empty.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABagWithSpaceGetsTheRewardAsync()
    {
        GremoryCaseService.KeepsMiniGameRewardsOverride = true;
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);

        await GiveMiniGameRewardAsync(player, jewel).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Is.Empty);
        Assert.That(Drops(player), Is.Empty);
    }

    /// <summary>
    /// The case add loses its answer and the receipt can't be read either: the reward is "uncertain" and is NOT dropped
    /// too (it may be in the case already); the log tells the host.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnUncertainCaseAddIsNotDroppedAsync()
    {
        GremoryCaseService.KeepsMiniGameRewardsOverride = true;
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        await FillBagAsync(player).ConfigureAwait(false);
        var faults = FaultyPersistence.Install(player.GameContext);
        faults.CommitThenThrow = true;
        faults.ReceiptReadThrows = true;

        await GiveMiniGameRewardAsync(player, jewel).ConfigureAwait(false);

        Assert.That(faults.Commits, Is.EqualTo(1), "it went through, but nobody could tell");
        Assert.That(Drops(player), Is.Empty, "not dropped as well");
        faults.CommitThenThrow = false;
        faults.ReceiptReadThrows = false;
        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Has.Count.EqualTo(1), "once, in the case");
    }

    /// <summary>The add loses its answer after it went through: the receipt settles it as added (not a false error).</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ALostAddAnswerIsSettledByTheReceiptAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var faults = FaultyPersistence.Install(player.GameContext);
        faults.CommitThenThrow = true;
        var result = await AddRawAsync(player, jewel, GremoryCaseStorage.Character, Guid.NewGuid()).ConfigureAwait(false);
        Assert.That(result.Added, Is.True, result.Error);

        faults.CommitThenThrow = false;
        faults.ThrowBeforeCommit = true;
        var failed = await AddRawAsync(player, jewel, GremoryCaseStorage.Character, Guid.NewGuid()).ConfigureAwait(false);
        Assert.That((failed.Added, failed.Error), Is.EqualTo((false, "dbError")), "not written: the receipt shows nothing");

        faults.ReceiptReadThrows = true;
        var unknown = await AddRawAsync(player, jewel, GremoryCaseStorage.Character, Guid.NewGuid()).ConfigureAwait(false);
        Assert.That(unknown.Uncertain, Is.True);
        faults.ReceiptReadThrows = false;
        faults.ThrowBeforeCommit = false;
        Assert.That(await this.ListAsync(player).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>The same reward id with another item, storage or bound choice is a conflict, never a false "added".</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheSameIdWithAnotherPayloadIsAConflictAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var soul = new BasicModel.ItemDefinition { Name = "Jewel of Soul", Group = 14, Number = 14, Width = 1, Height = 1, Durability = 1 };
        player.GameContext.Configuration.Items.Add(soul);
        var id = Guid.NewGuid();
        Assert.That((await AddRawAsync(player, jewel, GremoryCaseStorage.Character, id).ConfigureAwait(false)).Added, Is.True);

        Assert.That((await AddRawAsync(player, jewel, GremoryCaseStorage.Character, id).ConfigureAwait(false)).Added, Is.True, "the same reward again: added once");
        var otherItem = await AddRawAsync(player, soul, GremoryCaseStorage.Character, id).ConfigureAwait(false);
        Assert.That((otherItem.Added, otherItem.Error), Is.EqualTo((false, "conflict")), "another item");
        var otherStorage = await AddRawAsync(player, jewel, GremoryCaseStorage.Account, id).ConfigureAwait(false);
        Assert.That((otherStorage.Added, otherStorage.Error), Is.EqualTo((false, "conflict")), "another storage");
        var otherBound = await AddRawAsync(player, jewel, GremoryCaseStorage.Character, id, (true, "host", "why")).ConfigureAwait(false);
        Assert.That((otherBound.Added, otherBound.Error), Is.EqualTo((false, "conflict")), "another bound choice");

        var entry = (await this.ListAsync(player).ConfigureAwait(false)).Single();
        Assert.That(entry.Reward.Item.Number, Is.EqualTo(jewel.Number));
    }

    /// <summary>
    /// A full case evicts the oldest only after the new reward is written: a failed add removes nothing; a good one
    /// removes the oldest and tells the player which (F5 66); the admin preview shows the same one.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheCapEvictsOnlyAfterTheNewRewardIsWrittenAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var ids = new List<Guid>();
        for (var i = 0; i < GremoryCaseStore.MaximumPerView; i++)
        {
            ids.Add(await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false));
            this._now = this._now.AddSeconds(1);
        }

        var preview = await GremoryCaseStore.PreviewEvictionAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, player.Account!.GetId(), GremoryCaseStorage.Character, player.SelectedCharacter!.GetId()).ConfigureAwait(false);
        Assert.That(preview.Select(e => e.Id), Is.EqualTo(new[] { ids[0] }), "the preview names the oldest");

        var faults = FaultyPersistence.Install(player.GameContext);
        faults.ThrowBeforeCommit = true;
        var failed = await GremoryCaseService.AddForCharacterAsync(player, new TemporaryItem { Definition = jewel, Durability = 1 }, GremoryCaseSource.BloodCastle, 7).ConfigureAwait(false);
        faults.ThrowBeforeCommit = false;
        Assert.That(failed.Added, Is.False);
        Assert.That((await this.ListAsync(player).ConfigureAwait(false)).Select(e => e.Id), Does.Contain(ids[0]), "nothing evicted for a reward which wasn't written");

        var added = await GremoryCaseService.AddForCharacterAsync(player, new TemporaryItem { Definition = jewel, Durability = 1 }, GremoryCaseSource.BloodCastle, 7).ConfigureAwait(false);
        Assert.That(added.Added, Is.True);
        Assert.That(added.Evicted.Select(e => e.Id), Is.EqualTo(new[] { ids[0] }));
        var list = await this.ListAsync(player).ConfigureAwait(false);
        Assert.That(list, Has.Count.EqualTo(50));
        Assert.That(list.Select(e => e.Id), Does.Not.Contain(ids[0]).And.Contain(added.Id));
        var removedNotice = GremoryNotices(player).Single(n => n.Contains("\"event\":\"removed\"", StringComparison.Ordinal));
        Assert.That(removedNotice, Does.Contain("Jewel of Bless").And.Contain("oldest"));
    }

    /// <summary>Deleting a character removes its case rewards (as in the reference); the account's rewards stay.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeletingACharacterRemovesItsRewardsAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var account = (BasicModel.Account)player.Account!;
        var character = new BasicModel.Character { Id = player.SelectedCharacter!.GetId(), Name = player.SelectedCharacter!.Name };
        account.Characters.Add(character);
        account.SecurityCode = "1234";
        var mine = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
        var shared = await AddAsync(player, jewel, GremoryCaseStorage.Account).ConfigureAwait(false);
        var (other, _) = await CreatePlayerAsync(player.GameContext, account).ConfigureAwait(false);
        var others = await AddAsync(other, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);

        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.CharacterSelection));
        await new HNMO.GameLogic.PlayerActions.Character.DeleteCharacterAction().DeleteCharacterAsync(player, character.Name, "1234").ConfigureAwait(false);
        Assert.That(account.Characters, Does.Not.Contain(character));

        var waiting = (await GremoryCaseStore.ListAccountAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, account.Id).ConfigureAwait(false)).Select(e => e.Id).ToList();
        Assert.That(waiting, Does.Not.Contain(mine), "the deleted character's reward went");
        Assert.That(waiting, Does.Contain(shared).And.Contain(others), "account rewards and other characters' stay");
    }

    /// <summary>
    /// A claim whose outcome nobody can read takes the item out of the bag in memory, and (K3 round 9) disconnects the
    /// player without a save; after the relog (the same character, loaded again) the reward is claimed exactly once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnUncertainClaimLeavesNoItemInTheBagAsync()
    {
        AssetOperationCommitter.OutcomeReadDelay = TimeSpan.FromMilliseconds(1);
        try
        {
            var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
            var id = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
            var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);
            var fails = true;
            var faults = FaultyPersistence.Install(player.GameContext);

            // The commit fails, and from then on the database can't tell the outcome either.
            CashShopActionsTest.SaveFailingContext.Install(player, () =>
            {
                faults.ReceiptReadThrows |= fails;
                return fails;
            });

            var characterId = player.SelectedCharacter!.GetId();
            Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.SaveFailed));
            Assert.That(player.SavesDisabled, Is.True, "disconnected without a save");
            await player.DisconnectWithoutSaveTask!.ConfigureAwait(false);
            Assert.That(player.PlayerState.CurrentState, Is.AnyOf(PlayerState.Disconnected, PlayerState.Finished), "disconnected");

            faults.ReceiptReadThrows = false;
            fails = false;
            var relogged = await PlayerTestHelper.CreatePlayerAsync(player.GameContext, characterId).ConfigureAwait(false);
            await relogged.SetAccountAsync(player.Account!).ConfigureAwait(false);
            await relogged.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            relogged.IsAlive = true;
            var reloggedAuth = await this.AuthOfAsync(relogged, id).ConfigureAwait(false);
            Assert.That(await GremoryCaseClaim.ClaimAsync(relogged, id, reloggedAuth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
            Assert.That(relogged.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1), "exactly once");
        }
        finally
        {
            AssetOperationCommitter.OutcomeReadDelay = TimeSpan.FromSeconds(2);
        }
    }

    /// <summary>A gift tag which can't be written: no item, the reward waits, and the player gets an F5 64 error.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFailedGiftTagGivesAnErrorAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var id = await AddAsync(player, jewel, GremoryCaseStorage.Character, gift: (true, "host", "why")).ConfigureAwait(false);
        await this.AuthOfAsync(player, id).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);
        GiftItemRegistry.Configure(new FailingGiftStore());

        await GremoryCaseService.ClaimAsync(player, id, auth).ConfigureAwait(false);

        var result = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!).Invocations
            .Last(i => i.Method.Name == nameof(IHnmoS9ServerFeaturesViewPlugIn.ShowGremoryCaseClaimResultAsync)).Arguments[0] as string;
        Assert.That(result, Does.Contain("\"ok\":false").And.Contain("saveFailed"));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
        Assert.That((await RowsAsync(player).ConfigureAwait(false)).Single(r => r.Id == id).PendingCount, Is.EqualTo(1));
    }

    /// <summary>The event reward expiry is the host setting (1-365), 7 when unset or out of range.</summary>
    [Test]
    public void TheEventRewardExpiryIsAHostSetting()
    {
        var path = Path.Combine(Path.GetTempPath(), "hnmo-gremory-" + Guid.NewGuid().ToString("N") + ".json");
        GremoryCaseService.SettingsPathOverride = path;
        try
        {
            GremoryCaseService.RefreshSettings();
            Assert.That(GremoryCaseService.EventRewardExpiryDays, Is.EqualTo(7), "no file: the default");

            HostSettingsStore.Save(path, new HostSettings { GremoryEventRewardDays = 30 });
            GremoryCaseService.RefreshSettings();
            Assert.That(GremoryCaseService.EventRewardExpiryDays, Is.EqualTo(30));

            HostSettingsStore.Save(path, new HostSettings { GremoryEventRewardDays = 0 });
            GremoryCaseService.RefreshSettings();
            Assert.That(GremoryCaseService.EventRewardExpiryDays, Is.EqualTo(7), "out of range: the default");
        }
        finally
        {
            GremoryCaseService.SettingsPathOverride = null;
            GremoryCaseService.RefreshSettings();
            File.Delete(path);
        }
    }

    /// <summary>An item which didn't fit (an event reward) lands in the character's case.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnEventRewardLandsInTheCharactersCaseAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var item = new TemporaryItem { Definition = jewel, Durability = 1 };

        Assert.That((await GremoryCaseService.AddForCharacterAsync(player, item, GremoryCaseSource.DevilSquare, 7).ConfigureAwait(false)).Added, Is.True);
        var entry = (await this.ListAsync(player).ConfigureAwait(false)).Single();
        Assert.That(entry.Reward.Storage, Is.EqualTo(GremoryCaseStorage.Character));
        Assert.That(entry.Reward.Source, Is.EqualTo(GremoryCaseSource.DevilSquare));
        Assert.That(entry.Reward.ExpiresAtUnixMs, Is.EqualTo(new DateTimeOffset(this._now.AddDays(7)).ToUnixTimeMilliseconds()));
        Assert.That(entry.Reward.IsGift, Is.False);
    }

    /// <summary>
    /// K4: a claim writes the item's origin only once it is committed. A claim whose save fails writes none; a gift
    /// claim gets its gift origin (admin, gift id), an event reward a Gremory Case origin naming the reward and source.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClaimWritesItsOriginOnlyOnceCommittedAsync()
    {
        ItemTraceRegistry.ResetForTests();
        try
        {
            var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
            var reward = await AddAsync(player, jewel, GremoryCaseStorage.Character).ConfigureAwait(false);
            var gift = await AddAsync(player, jewel, GremoryCaseStorage.Account, gift: (true, "host", "Outage")).ConfigureAwait(false);
            var rewardAuth = await this.AuthOfAsync(player, reward).ConfigureAwait(false);
            var giftAuth = await this.AuthOfAsync(player, gift).ConfigureAwait(false);
            var fails = true;
            CashShopActionsTest.SaveFailingContext.Install(player, () => fails);

            Assert.That(await GremoryCaseClaim.ClaimAsync(player, reward, rewardAuth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.SaveFailed));
            Assert.That(await GremoryCaseClaim.ClaimAsync(player, gift, giftAuth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.SaveFailed));
            await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Assert.That(ItemTraceRegistry.EnqueuedCount, Is.Zero, "an uncommitted claim writes no origin");

            fails = false;
            Assert.That(await GremoryCaseClaim.ClaimAsync(player, reward, rewardAuth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
            var rewardItem = player.Inventory!.Items.Single(i => i.Definition == jewel);
            var rewardOrigin = await K4Trace.OriginAsync(rewardItem).ConfigureAwait(false);
            Assert.That(rewardOrigin?.SourceKind, Is.EqualTo(ItemOriginKinds.GremoryCase));
            Assert.That(rewardOrigin!.SourceDetail, Does.Contain(reward.ToString("N")).And.Contain(nameof(GremoryCaseSource.BloodCastle)));
            Assert.That((rewardOrigin.OwnerAccount, rewardOrigin.OwnerCharacter), Is.EqualTo((player.Account!.LoginName, player.SelectedCharacter!.Name)));

            Assert.That(await GremoryCaseClaim.ClaimAsync(player, gift, giftAuth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
            var giftItem = player.Inventory.Items.Single(i => i.Definition == jewel && i != rewardItem);
            var giftOrigin = await K4Trace.OriginAsync(giftItem).ConfigureAwait(false);
            Assert.That(giftOrigin?.AdminUser, Is.EqualTo("host"));
            Assert.That(giftOrigin!.GiftId, Is.EqualTo(gift));
            Assert.That(giftOrigin.Reason, Is.EqualTo("Outage"));
            Assert.That(ItemTraceRegistry.IsAdminMade(giftItem.Serial), Is.True, "a gift counts as admin-made");
        }
        finally
        {
            ItemTraceRegistry.ResetForTests();
        }
    }

    /// <summary>K4: a Season 9 mini game reward that waited in the case gets its origin (source and reward id) when it is claimed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AMiniGameRewardFromTheCaseGetsAnOriginAsync()
    {
        ItemTraceRegistry.ResetForTests();
        try
        {
            GremoryCaseService.KeepsMiniGameRewardsOverride = true;
            var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
            var fillers = await FillBagAsync(player).ConfigureAwait(false);
            await GiveMiniGameRewardAsync(player, jewel).ConfigureAwait(false);
            var entry = (await this.ListAsync(player).ConfigureAwait(false)).Single();
            foreach (var filler in fillers)
            {
                await player.Inventory!.RemoveItemAsync(filler).ConfigureAwait(false);
            }

            Assert.That(await GremoryCaseClaim.ClaimAsync(player, entry.Id, entry.Reward.AuthCode).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
            var origin = await K4Trace.OriginAsync(player.Inventory!.Items.Single(i => i.Definition == jewel)).ConfigureAwait(false);
            Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.GremoryCase));
            Assert.That(origin!.SourceDetail, Does.Contain(entry.Id.ToString("N")).And.Contain(nameof(GremoryCaseSource.BloodCastle)));
        }
        finally
        {
            ItemTraceRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// The claim's 16 id bytes are the reward id's 32 hex digits in written order (as the web client sends them), and
    /// the list writes the id as those 32 digits.
    /// </summary>
    [Test]
    public void TheClaimIdBytesAreTheHexDigitsInOrder()
    {
        byte[] bytes = [0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff];
        Assert.That(HNMO.GameServer.MessageHandler.HnmoGremoryCaseClaimHandlerPlugIn.TryReadId(bytes, out var id), Is.True);
        Assert.That(id.ToString("N"), Is.EqualTo("00112233445566778899aabbccddeeff"));
        Assert.That(HNMO.GameServer.MessageHandler.HnmoGremoryCaseClaimHandlerPlugIn.TryReadId(bytes.AsSpan(0, 15), out _), Is.False);
    }

    private static async Task<Guid> AddAsync(Player player, BasicModel.ItemDefinition definition, GremoryCaseStorage storage, int days = 7, (bool Bound, string GrantedBy, string Reason)? gift = null)
    {
        var item = new GremoryCaseItem { Group = definition.Group, Number = definition.Number, Durability = 1 };
        var result = await GremoryCaseStore.AddAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            player.Account!.GetId(),
            storage,
            player.SelectedCharacter!.GetId(),
            player.Name,
            item,
            gift is null ? GremoryCaseSource.BloodCastle : GremoryCaseSource.Gift,
            days,
            gift,
            "game",
            NullLogger.Instance).ConfigureAwait(false);
        Assert.That(result.Added, Is.True, result.Error);
        return result.Id;
    }

    private static async Task<GremoryCaseAddResult> AddRawAsync(Player player, BasicModel.ItemDefinition definition, GremoryCaseStorage storage, Guid id, (bool Bound, string GrantedBy, string Reason)? gift = null)
        => await GremoryCaseStore.AddAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            player.Account!.GetId(),
            storage,
            player.SelectedCharacter!.GetId(),
            player.Name,
            new GremoryCaseItem { Group = definition.Group, Number = definition.Number, Durability = 1 },
            GremoryCaseSource.BloodCastle,
            7,
            gift,
            "game",
            NullLogger.Instance,
            id).ConfigureAwait(false);

    private static async Task GiveMiniGameRewardAsync(Player player, BasicModel.ItemDefinition definition)
    {
        var group = new BasicModel.DropItemGroup { Chance = 1 };
        group.PossibleItems.Add(definition);
        var reward = new BasicModel.MiniGameReward { Rank = 1, RewardType = MiniGameRewardType.Item, RewardAmount = 1, ItemReward = group };
        var miniGame = new BasicModel.MiniGameDefinition { Type = MiniGameType.BloodCastle };
        miniGame.Rewards.Add(reward);
        var generator = new Mock<IDropGenerator>();
        generator.Setup(g => g.GenerateItemDrop(It.IsAny<DropItemGroup>())).Returns(() => new TemporaryItem { Definition = definition, Durability = 1 });
        var service = new HNMO.GameLogic.MiniGames.MiniGameRewardService(miniGame, player.GameContext, player.CurrentMap!, () => generator.Object, () => TimeSpan.Zero, () => null, _ => false, _ => false, NullLogger.Instance, miniGame);
        await service.GiveRewardsAndGetBonusScoreAsync(player, 1).ConfigureAwait(false);
    }

    private static IReadOnlyList<HNMO.GameLogic.DroppedItem> Drops(Player player)
        => player.CurrentMap!.GetDropsInRange(new HNMO.Pathfinding.Point(128, 128), 255).OfType<HNMO.GameLogic.DroppedItem>().ToList();

    private static IReadOnlyList<string> GremoryNotices(Player player)
        => Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!).Invocations
            .Where(i => i.Method.Name == nameof(IHnmoS9ServerFeaturesViewPlugIn.ShowGremoryCaseNoticeAsync))
            .Select(i => (string)i.Arguments[0]!).ToList();

    private static async Task<List<AssetOperation>> RowsAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Where(r => r.AccountId == player.Account!.GetId()).ToList();
    }

    private static async Task<List<Item>> FillBagAsync(Player player)
    {
        var filler = new BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };
        player.GameContext.Configuration.Items.Add(filler);
        var items = new List<Item>();
        for (var slot = FirstBagSlot; slot < FirstBagSlot + 64; slot++)
        {
            if (player.Inventory!.GetItem((byte)slot) is not null)
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            item.ItemSlot = (byte)slot;
            await player.Inventory.AddItemAsync((byte)slot, item).ConfigureAwait(false);
            items.Add(item);
        }

        return items;
    }

    private static async Task<(Player Player, BasicModel.ItemDefinition Jewel)> CreatePlayerAsync(IGameContext? context = null, Account? account = null)
    {
        context ??= GameContextTestHelper.CreateGameContext();
        var jewel = context.Configuration.Items.OfType<BasicModel.ItemDefinition>().FirstOrDefault(d => d.Group == 14 && d.Number == 13);
        if (jewel is null)
        {
            jewel = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
            context.Configuration.Items.Add(jewel);
        }

        var player = await PlayerTestHelper.CreatePlayerAsync(context, Guid.NewGuid()).ConfigureAwait(false);
        player.Account = account ?? new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "gremory" + Guid.NewGuid().ToString("N")[..6] };
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        }

        player.IsAlive = true;
        return (player, jewel);
    }

    private async Task<IReadOnlyList<GremoryCaseEntry>> ListAsync(Player player)
    {
        var entries = await GremoryCaseStore.ListAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, player.Account!.GetId(), player.SelectedCharacter!.GetId(), NullLogger.Instance).ConfigureAwait(false);
        GremoryCaseClaim.MarkLoaded(player);
        return entries;
    }

    private async Task<int> AuthOfAsync(Player player, Guid id)
    {
        await this.ListAsync(player).ConfigureAwait(false);
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        return GremoryCaseStore.Read((await context.GetAssetOperationAsync(id).ConfigureAwait(false))!.Detail)!.AuthCode;
    }

    private sealed class FailingGiftStore : IGiftItemStore
    {
        public void Upsert(GiftItemTag tag) => throw new InvalidOperationException("The gift store can't be reached.");

        public GiftItemTag? TryGet(Guid serial) => null;
    }
}
