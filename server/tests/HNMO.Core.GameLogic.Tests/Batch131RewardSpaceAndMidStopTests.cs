// <copyright file="Batch131RewardSpaceAndMidStopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.EventBag;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 131 tests verifying checkerboard Width x Height inventory-space rejection across
/// quest, mission, gift code, and event-bag rewards, plus <see cref="RewardGrantOutcome.GoodsGrantedCoinsWaiting"/>
/// idempotency (zero double-grant) for <see cref="GiftCodesPlugIn"/> and <see cref="MissionsPlugIn"/>.
/// </summary>
[TestFixture]
internal sealed class Batch131RewardSpaceAndMidStopTests : ActionTestBase
{
    private const int BagWidth = 8;
    private const int BagHeight = 8;
    private const byte BagStart = 12;

    /// <summary>
    /// Quest completion with a checkerboard bag (32 free 1x1 cells, zero contiguous 2x2 space)
    /// refuses before clearing the quest or taking required items and shows the full-bag message.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task QuestRewardRefusesCheckerboardBagAndKeepsQuestAndItemsAsync()
    {
        var fillerDef = this.AddItemDef(14, 1, 1, 1, "CheckerFillerQuest");
        var rewardDef = this.AddItemDef(0, 50, 2, 2, "BigQuestBlade");

        var quest = new Model.QuestDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 91,
            Name = "Checkerboard Quest",
            MinimumCharacterLevel = 1,
            MaximumCharacterLevel = 0,
            QualifiedCharacter = this.World.Class,
        };
        quest.RequiredItems.Add(new Model.QuestItemRequirement
        {
            Id = Guid.NewGuid(),
            Item = fillerDef,
            MinimumNumber = 1,
        });
        quest.Rewards.Add(new Model.QuestReward
        {
            Id = Guid.NewGuid(),
            RewardType = QuestRewardType.Item,
            Value = 1,
            ItemReward = new Model.Item { Id = Guid.NewGuid(), Definition = rewardDef, Durability = 1 },
        });

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 235, Designation = "QuestNpc" };
        npcDef.Quests.Add(quest);
        var npc = new HNMO.GameLogic.NPC.NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef }, npcDef, this.Player.CurrentMap!);
        typeof(Player).GetProperty(nameof(Player.OpenedNpc))!.SetValue(this.Player, npc);
        Assert.That(await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);

        var state = this.Player.PersistenceContext.CreateNew<CharacterQuestState>();
        state.Group = 0;
        state.ActiveQuest = quest;
        this.Player.SelectedCharacter!.QuestStates.Add(state);

        await this.FillCheckerboardAsync(fillerDef).ConfigureAwait(false);
        var itemsBefore = this.Player.Inventory!.Items.Count;
        this.Views.TakeLog();

        await new QuestCompletionAction().CompleteQuestAsync(this.Player, 0, 91).ConfigureAwait(false);

        var messages = this.Views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(state.ActiveQuest, Is.SameAs(quest), "Quest must remain active when bag has no contiguous 2x2 space.");
            Assert.That(state.LastFinishedQuest, Is.Null, "Quest must not be marked finished.");
            Assert.That(this.Player.Inventory.Items.Count, Is.EqualTo(itemsBefore), "No required items may be consumed.");
            Assert.That(this.Player.Inventory.Items.Any(i => i.Definition == rewardDef), Is.False, "No reward item may be added.");
            Assert.That(messages.Any(m => m.Contains(PlayerMessage.InventoryFull, StringComparison.Ordinal)), Is.True, () => $"Full-bag message must be shown. Got: [{string.Join(" | ", messages)}]");
        });
    }

    /// <summary>
    /// Mission claim with a checkerboard bag (32 free 1x1 cells, zero contiguous 2x2 space)
    /// refuses before marking the mission claimed and returns the full-bag message.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissionRewardRefusesCheckerboardBagBeforeClaimingAsync()
    {
        var fillerDef = this.AddItemDef(14, 2, 1, 1, "CheckerFillerMission");
        var rewardDef = this.AddItemDef(0, 51, 2, 2, "BigMissionBlade");
        await this.FillCheckerboardAsync(fillerDef).ConfigureAwait(false);

        var store = new MemoryStateStore();
        var plugIn = new MissionsPlugIn
        {
            Configuration = new MissionsConfiguration
            {
                TimeZone = "UTC",
                FileName = $"b131-mission-space-{Guid.NewGuid():N}.json",
                Missions =
                [
                    new MissionDefinitionConfig
                    {
                        Id = "b131-checker",
                        Period = "Daily",
                        Kind = "PickUpZen",
                        Target = 1,
                        TitleEn = "Checker mission",
                        TitleVi = "Nhiệm vụ ô cờ",
                        Reward = new HnmoRewardConfig
                        {
                            Zen = 500,
                            Items = [new HnmoRewardItemConfig { Group = rewardDef.Group, Number = rewardDef.Number, Count = 1 }],
                        },
                    },
                ],
            },
        };
        SetMissionStateStore(plugIn, store);

        await plugIn.MoneyPickedUpAsync(this.Player, 10).ConfigureAwait(false);
        var moneyBefore = this.Player.Money;

        var first = await plugIn.ClaimMissionAsync(this.Player, "b131-checker").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first.Success, Is.False, "Mission claim must fail on checkerboard bag.");
            Assert.That(first.Message, Does.Contain("space").IgnoreCase, "Full-bag message must be returned.");
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore), "Zen must not be granted when item cannot fit.");
            Assert.That(this.Player.Inventory!.Items.Any(i => i.Definition == rewardDef), Is.False, "No reward item may be added.");
        });

        // After freeing a contiguous 2x2 block, the mission must still be claimable once.
        await this.FreeTopLeft2x2Async().ConfigureAwait(false);
        var second = await plugIn.ClaimMissionAsync(this.Player, "b131-checker").ConfigureAwait(false);
        Assert.That(second.Success, Is.True, "Mission must remain claimable after freeing contiguous space.");
    }

    /// <summary>
    /// Gift code redemption with a checkerboard bag (32 free 1x1 cells, zero contiguous 2x3 space)
    /// refuses before consuming the code counter and returns the full-bag message.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftCodeRewardRefusesCheckerboardBagBeforeConsumingCodeAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var fillerDef = this.AddItemDef(14, 3, 1, 1, "CheckerFillerGift");
        var rewardDef = this.AddItemDef(0, 52, 2, 3, "HugeGiftSword");
        await this.FillCheckerboardAsync(fillerDef).ConfigureAwait(false);

        var store = new MemoryStateStore();
        var plugIn = new GiftCodesPlugIn
        {
            StateStore = store,
            Configuration = new GiftCodesConfiguration
            {
                FileName = $"b131-gift-space-{Guid.NewGuid():N}.json",
            },
        };
        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition
        {
            Code = "BIGGIFT",
            Enabled = true,
            MaxTotalClaims = 1,
            MaxClaimsPerAccount = 1,
            Zen = 1_000,
            Items = [new HnmoRewardItemConfig { Group = rewardDef.Group, Number = rewardDef.Number, Count = 1 }],
        });

        var moneyBefore = this.Player.Money;
        var first = await plugIn.TryRedeemAsync(this.Player, "BIGGIFT").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first.Success, Is.False, "Gift code redeem must fail on checkerboard bag.");
            Assert.That(first.Message, Does.Contain("space").IgnoreCase, "Full-bag message must be returned.");
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore), "Zen must not be granted when item cannot fit.");
            Assert.That(this.Player.Inventory!.Items.Any(i => i.Definition == rewardDef), Is.False, "No reward item may be added.");
            Assert.That(plugIn.GetClaims(), Is.Empty, "Gift code claim record must not be added.");
        });

        // After freeing a contiguous 2x3 block, the code must still be redeemable once (counter rolled back).
        await this.FreeTopLeft2x3Async().ConfigureAwait(false);
        var second = await plugIn.TryRedeemAsync(this.Player, "BIGGIFT").ConfigureAwait(false);
        Assert.That(second.Success, Is.True, "Gift code must still be redeemable after freeing contiguous space.");
    }

    /// <summary>
    /// Event bag withdrawal of a 2x2 prize with a checkerboard bag (32 free 1x1 cells, zero contiguous 2x2 space)
    /// refuses and leaves the stored entry untouched.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EventBagWithdrawRefusesCheckerboardBagAndKeepsEntryAsync()
    {
        var fillerDef = this.AddItemDef(14, 4, 1, 1, "CheckerFillerEvent");
        var prizeDef = this.AddItemDef(0, 53, 2, 2, "EventPrizeAxe");

        var store = new MemoryStateStore();
        var service = new EventBagService(store, new EventBagConfiguration { Enabled = true, RestrictToSeasonNine = false });
        var prizeItem = await this.AddAsync(BagStart, prizeDef, 1).ConfigureAwait(false);
        var prizeSerial = prizeItem.EnsureSerial();
        var now = this.World.Clock.UtcNow;

        var deposit = await service.DepositAsync(this.Player, BagStart, 0, "event", now).ConfigureAwait(false);
        Assert.That(deposit.Ok, Is.True, "Prize deposit must succeed before checkerboard fill.");

        await this.FillCheckerboardAsync(fillerDef).ConfigureAwait(false);

        var withdraw = await service.WithdrawAsync(this.Player, 0, now).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(withdraw.Ok, Is.False, "Event bag withdraw must fail on checkerboard bag.");
            Assert.That(withdraw.ErrorCode, Is.EqualTo("inventoryFull"), "Error code must report full bag.");
            Assert.That(withdraw.Message, Does.Contain("space").IgnoreCase, "Full-bag message must be returned.");
            Assert.That(service.List(this.Player, now).Entries, Has.Count.EqualTo(1), "Stored event-bag entry must remain intact.");
            Assert.That(this.Player.Inventory!.Items.Any(i => i.Serial == prizeSerial), Is.False, "Prize must not be placed in inventory.");
        });
    }

    /// <summary>
    /// When <see cref="HnmoRewardHelper.TryGrantRewardsDetailedAsync"/> returns <see cref="RewardGrantOutcome.GoodsGrantedCoinsWaiting"/>
    /// (items/Zen saved while coin minting is locked), <see cref="GiftCodesPlugIn.TryRedeemAsync"/> treats the redemption as committed
    /// and rejects any second redeem attempt (zero double-grant).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftCodeGoodsGrantedCoinsWaitingCommitsAndPreventsDoubleGrantAsync()
    {
        var shopPlugIn = new CashShopFeaturePlugIn
        {
            Configuration = new CashShopSettings { CoinMintingLocked = true },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(shopPlugIn);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        var store = new MemoryStateStore();
        var plugIn = new GiftCodesPlugIn
        {
            StateStore = store,
            Configuration = new GiftCodesConfiguration
            {
                FileName = $"b131-gift-waiting-{Guid.NewGuid():N}.json",
            },
        };
        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition
        {
            Code = "WAITCOINS",
            Enabled = true,
            MaxTotalClaims = 5,
            MaxClaimsPerAccount = 1,
            Zen = 2_500,
            Coins = 40,
            CoinType = CashShopCoinType.WCoinC,
        });

        var startMoney = this.Player.Money;
        var startCoins = this.Player.Account!.WCoinC;

        var first = await plugIn.TryRedeemAsync(this.Player, "WAITCOINS").ConfigureAwait(false);
        var second = await plugIn.TryRedeemAsync(this.Player, "WAITCOINS").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first.Success, Is.True, "Redemption with GoodsGrantedCoinsWaiting must be treated as committed.");
            Assert.That(second.Success, Is.False, "Second redeem attempt must be rejected.");
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 2_500), "Zen must be granted exactly once.");
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(startCoins), "Coins must not be minted while locked.");
            Assert.That(plugIn.GetClaims(), Has.Count.EqualTo(1), "Claim record must be persisted once.");
        });
    }

    /// <summary>
    /// When <see cref="HnmoRewardHelper.TryGrantRewardsDetailedAsync"/> returns <see cref="RewardGrantOutcome.GoodsGrantedCoinsWaiting"/>
    /// (items/Zen saved while coin minting is locked), <see cref="MissionsPlugIn.ClaimMissionAsync"/> marks the slot claimed
    /// and rejects any second claim attempt (zero double-grant).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissionGoodsGrantedCoinsWaitingCommitsAndPreventsDoubleGrantAsync()
    {
        var shopPlugIn = new CashShopFeaturePlugIn
        {
            Configuration = new CashShopSettings { CoinMintingLocked = true },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(shopPlugIn);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        var store = new MemoryStateStore();
        var plugIn = new MissionsPlugIn
        {
            Configuration = new MissionsConfiguration
            {
                TimeZone = "UTC",
                FileName = $"b131-mission-waiting-{Guid.NewGuid():N}.json",
                Missions =
                [
                    new MissionDefinitionConfig
                    {
                        Id = "b131-wait-coins",
                        Period = "Daily",
                        Kind = "PickUpZen",
                        Target = 1,
                        TitleEn = "Waiting coins mission",
                        TitleVi = "Nhiệm vụ chờ xu",
                        Reward = new HnmoRewardConfig
                        {
                            Zen = 3_000,
                            Coins = 25,
                            CoinType = CashShopCoinType.WCoinC,
                        },
                    },
                ],
            },
        };
        SetMissionStateStore(plugIn, store);

        await plugIn.MoneyPickedUpAsync(this.Player, 10).ConfigureAwait(false);
        var startMoney = this.Player.Money;
        var startCoins = this.Player.Account!.WCoinC;

        var first = await plugIn.ClaimMissionAsync(this.Player, "b131-wait-coins").ConfigureAwait(false);
        var second = await plugIn.ClaimMissionAsync(this.Player, "b131-wait-coins").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first.Success, Is.True, "Mission claim with GoodsGrantedCoinsWaiting must be treated as committed.");
            Assert.That(second.Success, Is.False, "Second mission claim attempt must be rejected.");
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 3_000), "Zen must be granted exactly once.");
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(startCoins), "Coins must not be minted while locked.");
        });
    }

    private Model.ItemDefinition AddItemDef(byte group, short number, byte width, byte height, string name)
    {
        var def = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = group,
            Number = number,
            Width = width,
            Height = height,
            Durability = 1,
            Name = name,
            IsActive = true,
        };
        def.QualifiedCharacters.Add(this.World.Class);
        this.World.Configuration.Items.Add(def);
        return def;
    }

    private async Task FillCheckerboardAsync(Model.ItemDefinition fillerDef)
    {
        for (var y = 0; y < BagHeight; y++)
        {
            for (var x = 0; x < BagWidth; x++)
            {
                if ((x + y) % 2 != 0)
                {
                    continue;
                }

                var slot = (byte)(BagStart + (y * BagWidth) + x);
                await this.AddAsync(slot, fillerDef, 1).ConfigureAwait(false);
            }
        }
    }

    private async Task FreeTopLeft2x2Async()
    {
        await this.RemoveSlotIfPresentAsync(BagStart).ConfigureAwait(false);
        await this.RemoveSlotIfPresentAsync((byte)(BagStart + BagWidth + 1)).ConfigureAwait(false);
    }

    private async Task FreeTopLeft2x3Async()
    {
        await this.FreeTopLeft2x2Async().ConfigureAwait(false);
        await this.RemoveSlotIfPresentAsync((byte)(BagStart + (2 * BagWidth))).ConfigureAwait(false);
    }

    private async Task RemoveSlotIfPresentAsync(byte slot)
    {
        if (this.Player.Inventory?.GetItem(slot) is { } existing)
        {
            await this.Player.Inventory.RemoveItemAsync(existing).ConfigureAwait(false);
        }
    }

    private static void SetMissionStateStore(MissionsPlugIn plugIn, IHnmoStateStore store)
    {
        typeof(MissionsPlugIn)
            .GetProperty("StateStore", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(plugIn, store);
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}:{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._sections.TryGetValue(key, out var value) ? value as T : null);
            this._sections[key] = next;
            return next;
        }
    }
}
