// <copyright file="GremoryCaseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.Interfaces;
using HNMO.Persistence;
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

    /// <summary>The mini game sources and the switch for mini game rewards.</summary>
    [Test]
    public void MiniGameRewardsGoToTheCaseOnSeasonNineOnly()
    {
        Assert.That(GremoryCaseService.SourceOf(MiniGameType.BloodCastle), Is.EqualTo(GremoryCaseSource.BloodCastle));
        Assert.That(GremoryCaseService.SourceOf(MiniGameType.DevilSquare), Is.EqualTo(GremoryCaseSource.DevilSquare));
        Assert.That(GremoryCaseService.SourceOf(MiniGameType.ChaosCastle), Is.EqualTo(GremoryCaseSource.ChaosCastle));
        Assert.That(GremoryCaseService.SourceOf(MiniGameType.IllusionTemple), Is.EqualTo(GremoryCaseSource.IllusionTemple));
        Assert.That(GremoryCaseService.KeepsMiniGameRewards, Is.EqualTo(HnmoSeasonInstance.IsSeasonNine));
    }

    /// <summary>An item which didn't fit (an event reward) lands in the character's case.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnEventRewardLandsInTheCharactersCaseAsync()
    {
        var (player, jewel) = await CreatePlayerAsync().ConfigureAwait(false);
        var item = new TemporaryItem { Definition = jewel, Durability = 1 };

        Assert.That(await GremoryCaseService.AddForCharacterAsync(player, item, GremoryCaseSource.DevilSquare, GremoryCaseService.EventRewardExpiryDays).ConfigureAwait(false), Is.True);
        var entry = (await this.ListAsync(player).ConfigureAwait(false)).Single();
        Assert.That(entry.Reward.Storage, Is.EqualTo(GremoryCaseStorage.Character));
        Assert.That(entry.Reward.Source, Is.EqualTo(GremoryCaseSource.DevilSquare));
        Assert.That(entry.Reward.ExpiresAtUnixMs, Is.EqualTo(new DateTimeOffset(this._now.AddDays(7)).ToUnixTimeMilliseconds()));
        Assert.That(entry.Reward.IsGift, Is.False);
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
}
