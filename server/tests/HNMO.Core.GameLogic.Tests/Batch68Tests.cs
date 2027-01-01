// <copyright file="Batch68Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.AccountWatch;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Dismantle;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Seasons;

/// <summary>Tests for Batch #68 Topics 1 (dismantling), 4 (account watch), and 5 (class-change quest preservation).</summary>
[TestFixture]
internal sealed class Batch68Tests
{
    private static readonly IReadOnlyList<ItemDefinition> JewelCatalog =
    [
        new() { Group = 14, Number = 13, Name = "Jewel of Bless" },
        new() { Group = 14, Number = 14, Name = "Jewel of Soul" },
        new() { Group = 12, Number = 15, Name = "Jewel of Chaos" },
    ];

    /// <summary>Dismantling enforces off-default, Arena ban, restrictions, scaling, merchant cap, bot-sold jewel suppression, missing jewel refusal, and 15s two-step confirmation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DismantleServiceCoversEligibilityYieldSuppressionAndTwoStepConfirmAsync()
    {
        var botStore = new FailingBotStateStore();
        var botService = new BotStoreService(botStore, new BotStoreConfiguration { FileName = "bot-sold.json" });
        var svc = new DismantleService(new DismantleConfiguration { Enabled = false }, botService);
        var t0 = new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var serial = Guid.NewGuid();
        var charId = Guid.NewGuid();
        var bagSlot = (byte)StorageLayout.Inventory.SingleSlotCount;

        var baseItem = new DismantleItemContext
        {
            Realm = RealmKind.SeasonSix,
            CharacterId = charId,
            Slot = bagSlot,
            ItemSerial = serial,
            Group = 0,
            Number = 14,
            Level = 9,
            MerchantSellPrice = 50_000,
            CurrentZen = 100,
            MaximumZen = 2_000_000_000,
        };

        var disabledRes = await svc.RequestAsync(baseItem, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);
        svc.Configuration.Enabled = true;

        var arenaRes = await svc.RequestAsync(baseItem with { Realm = RealmKind.Arena }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);
        var equippedRes = await svc.RequestAsync(baseItem with { Slot = 0 }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);
        var windowRes = await svc.RequestAsync(baseItem with { AnyBlockingWindowOpen = true }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);
        var giftRes = await svc.RequestAsync(baseItem with { IsHostGiftItem = true }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);
        var lockedRes = await svc.RequestAsync(baseItem with { HasActiveSaleLock = true }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);
        var plainRes = await svc.RequestAsync(baseItem with { Level = 0 }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);
        var missingJewel = await svc.RequestAsync(baseItem, [], t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);
        var zenOverflow = await svc.RequestAsync(baseItem with { CurrentZen = 2_000_000_000 }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);

        // Ancient +9 yields capped Zen + Bless + Soul (first call previews, second call within 15s saves & completes).
        var ancientItem = baseItem with { IsAncient = true, MerchantSellPrice = 8_000 };
        var savedCount = 0;
        var preview = await svc.RequestAsync(ancientItem, JewelCatalog, t0, _ => { savedCount++; return new ValueTask<bool>(true); }).ConfigureAwait(false);
        var expiredConfirm = await svc.RequestAsync(ancientItem, JewelCatalog, t0.AddSeconds(16), _ => { savedCount++; return new ValueTask<bool>(true); }).ConfigureAwait(false);
        var confirmed = await svc.RequestAsync(ancientItem, JewelCatalog, t0.AddSeconds(20), _ => { savedCount++; return new ValueTask<bool>(true); }).ConfigureAwait(false);

        // Bot-sold unreadable store fails closed -> zero jewels, still caps Zen.
        botStore.ShouldThrow = true;
        var botPreview = await svc.RequestAsync(baseItem with { ItemSerial = Guid.NewGuid() }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);

        // Merchant-sold plain item suppresses jewels.
        var merchantPreview = await svc.RequestAsync(baseItem with { ItemSerial = Guid.NewGuid(), SoldByRegularMerchantAtOrAboveLevel = true }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);

        // +6..+8 gives Chaos jewel when readable.
        botStore.ShouldThrow = false;
        var plus7Preview = await svc.RequestAsync(baseItem with { ItemSerial = Guid.NewGuid(), Level = 7 }, JewelCatalog, t0, _ => new ValueTask<bool>(true)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(disabledRes.ErrorCode, Is.EqualTo("disabled"));
            Assert.That(arenaRes.ErrorCode, Is.EqualTo("arenaDisabled"));
            Assert.That(equippedRes.ErrorCode, Is.EqualTo("equippedSlot"));
            Assert.That(windowRes.ErrorCode, Is.EqualTo("windowOpen"));
            Assert.That(giftRes.ErrorCode, Is.EqualTo("restrictedItem"));
            Assert.That(lockedRes.ErrorCode, Is.EqualTo("saleLocked"));
            Assert.That(plainRes.ErrorCode, Is.EqualTo("notEligible"));
            Assert.That(missingJewel.ErrorCode, Is.EqualTo("missingJewelCatalog"));
            Assert.That(zenOverflow.ErrorCode, Is.EqualTo("zenOverflow"));

            Assert.That(preview.NeedsConfirmation, Is.True);
            Assert.That(preview.Preview!.Zen, Is.EqualTo(8_000));
            Assert.That(preview.Preview.Jewels, Has.Count.EqualTo(2));
            Assert.That(expiredConfirm.NeedsConfirmation, Is.True);
            Assert.That(confirmed.Success, Is.True);
            Assert.That(savedCount, Is.EqualTo(1));

            Assert.That(botPreview.Preview!.JewelsSuppressed, Is.True);
            Assert.That(botPreview.Preview.Jewels, Is.Empty);
            Assert.That(merchantPreview.Preview!.JewelsSuppressed, Is.True);
            Assert.That(plus7Preview.Preview!.Jewels.Select(j => j.Name), Is.EqualTo(new[] { "Jewel of Chaos" }));
        });
    }

    /// <summary>Account watch defaults off, gates on host policy, enforces owner-only access, supports 4 quick actions and 5 alerts.</summary>
    [Test]
    public void AccountWatchEnforcesDefaultsPolicyOwnerActionsAndAlerts()
    {
        var svc = new AccountWatchService();
        Assert.That(svc.GetSnapshot("alice", "alice").StatusCode, Is.EqualTo(503));

        svc.Enabled = true;
        Assert.That(svc.GetSnapshot("alice", "alice").StatusCode, Is.EqualTo(503));

        svc.HostPolicyAllowed = true;
        Assert.That(svc.GetSnapshot("bob", "alice").StatusCode, Is.EqualTo(403));

        svc.UpdateStatus("alice", "AliceHero", true, "Devias");
        foreach (var kind in Enum.GetValues<AccountWatchAlertKind>())
        {
            svc.RecordAlert("alice", kind, DateTimeOffset.UtcNow, kind.ToString(), kind.ToString());
        }

        var pause = svc.ExecuteAction("alice", "alice", AccountWatchActionKind.ToggleAutoPlay);
        var offline = svc.ExecuteAction("alice", "alice", AccountWatchActionKind.ToggleOfflineLeveling);
        var loot = svc.ExecuteAction("alice", "alice", AccountWatchActionKind.SwitchLootFilter, "rare-only");
        var town = svc.ExecuteAction("alice", "alice", AccountWatchActionKind.ReturnToTown);

        Assert.Multiple(() =>
        {
            Assert.That(pause.Snapshot!.AutoPlayPaused, Is.True);
            Assert.That(offline.Snapshot!.OfflineLevelingActive, Is.True);
            Assert.That(loot.Snapshot!.LootFilterProfile, Is.EqualTo("rare-only"));
            Assert.That(town.Snapshot!.MapName, Is.EqualTo("Lorencia"));
            Assert.That(town.Snapshot.Alerts, Has.Count.EqualTo(5));
        });
    }

    /// <summary>Offline non-Classic master-level admin edits preserve finished higher quests and complete skipped prior quests with owed points/skills.</summary>
    [Test]
    public void AdminClassChangeQuestHelperPreservesHigherAndCompletesSkipped()
    {
        var chain = new[]
        {
            new ClassQuestTierDefinition(1, TargetClassTier: 2, MinimumLevel: 150, OwedLevelUpPoints: 20, GrantedSkillNumbers: [10]),
            new ClassQuestTierDefinition(2, TargetClassTier: 3, MinimumLevel: 400, OwedLevelUpPoints: 50, GrantedSkillNumbers: [20, 21]),
        };

        var classicSkipped = AdminClassChangeQuestHelper.PlanClassEdit(RealmKind.Classic, true, true, 400, 3, [], chain);
        var onlineSkipped = AdminClassChangeQuestHelper.PlanClassEdit(RealmKind.SeasonSix, false, true, 400, 3, [], chain);
        var noMasterSkipped = AdminClassChangeQuestHelper.PlanClassEdit(RealmKind.SeasonSix, true, false, 400, 3, [], chain);

        // Promoting 1 -> 3 at level 400 completes both skipped quests and grants all owed points & skills.
        var promoted = AdminClassChangeQuestHelper.PlanClassEdit(RealmKind.SeasonSix, true, true, 400, 3, [], chain);

        // Re-saving an already-finished tier-3 character keeps higher quest #2 completed (never rolled back).
        var preserved = AdminClassChangeQuestHelper.PlanClassEdit(RealmKind.SeasonSix, true, true, 400, 1, [1, 2], chain);

        Assert.Multiple(() =>
        {
            Assert.That(classicSkipped.Applied, Is.False);
            Assert.That(onlineSkipped.Applied, Is.False);
            Assert.That(noMasterSkipped.Applied, Is.False);

            Assert.That(promoted.Applied, Is.True);
            Assert.That(promoted.NewlyCompletedQuests, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(promoted.OwedLevelUpPoints, Is.EqualTo(70));
            Assert.That(promoted.SkillsToGrant, Is.EqualTo(new short[] { 10, 20, 21 }));

            Assert.That(preserved.PreservedCompletedQuests, Is.EquivalentTo(new[] { 1, 2 }));
            Assert.That(preserved.NewlyCompletedQuests, Is.Empty);
        });
    }

    private sealed class FailingBotStateStore : IHnmoStateStore
    {
        public bool ShouldThrow { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            if (this.ShouldThrow)
            {
                throw new InvalidOperationException("Storage temporarily unavailable.");
            }

            return null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
            => updater(null);
    }
}
