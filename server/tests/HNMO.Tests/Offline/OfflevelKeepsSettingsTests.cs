// <copyright file="OfflevelKeepsSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using NUnit.Framework;

/// <summary>
/// Unit tests for the 6 /offlevel settings carried over via C2 F5 84 / F5 85
/// (<see cref="CharacterHumanLoopPreferences"/> and <see cref="OfflinePlayerMuHelper"/> helpers).
/// </summary>
[TestFixture]
public sealed class OfflevelKeepsSettingsTests
{
    [Test]
    public void Preferences_DefaultSafeAndPreserveUnsetFields()
    {
        var charId = Guid.NewGuid();
        var defaults = HumanLoopAutoPlayService.GetCharacterPreferences(charId);
        Assert.Multiple(() =>
        {
            Assert.That(defaults.RetreatBelowHpPercent, Is.EqualTo(0));
            Assert.That(defaults.ReturnAfterDeath, Is.False);
            Assert.That(defaults.TownTripForPotionsAndRepair, Is.Null, "Unset must stay null so existing AutoRestockAndSellEnabled hosts keep town trips.");
            Assert.That(defaults.AutoStopMinutes, Is.EqualTo(0));
            Assert.That(defaults.JewelsToVault, Is.False);
            Assert.That(defaults.UseSdPotion, Is.False);
        });

        var updated = defaults with
        {
            RetreatBelowHpPercent = 35,
            ReturnAfterDeath = true,
            TownTripForPotionsAndRepair = true,
            AutoStopMinutes = 120,
            JewelsToVault = true,
            UseSdPotion = true,
        };
        Assert.That(HumanLoopAutoPlayService.SetCharacterPreferences(charId, updated), Is.True);

        var loaded = HumanLoopAutoPlayService.GetCharacterPreferences(charId);
        Assert.Multiple(() =>
        {
            Assert.That(loaded.RetreatBelowHpPercent, Is.EqualTo(35));
            Assert.That(loaded.ReturnAfterDeath, Is.True);
            Assert.That(loaded.TownTripForPotionsAndRepair, Is.True);
            Assert.That(loaded.AutoStopMinutes, Is.EqualTo(120));
            Assert.That(loaded.JewelsToVault, Is.True);
            Assert.That(loaded.UseSdPotion, Is.True);
        });
    }

    [Test]
    public void IsJewelForVault_IdentifiesStandardJewelsOnly()
    {
        static HNMO.Persistence.BasicModel.Item MakeItem(byte group, short number, double durability = 1) => new()
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = group, Number = number, Durability = 1 },
            Durability = durability,
        };

        Assert.Multiple(() =>
        {
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(12, 15)), Is.True); // Chaos
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 13)), Is.True); // Bless
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 14)), Is.True); // Soul
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 16)), Is.True); // Life
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 22)), Is.True); // Creation
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 3)), Is.False); // Healing potion
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(0, 1)), Is.False);  // Sword
        });
    }

    [Test]
    public async Task HasHealingPotion_ReturnsTrueOnlyWhenActivePotionExistsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        Assert.That(OfflinePlayerMuHelper.HasHealingPotion(player), Is.False);

        var potion = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 3, Width = 1, Height = 1, Durability = 10 },
            Durability = 3,
        };
        await player.Inventory!.AddItemAsync(12, potion).ConfigureAwait(false);
        Assert.That(OfflinePlayerMuHelper.HasHealingPotion(player), Is.True);

        potion.Durability = 0;
        Assert.That(OfflinePlayerMuHelper.HasHealingPotion(player), Is.False);

        // Apple (14/0) is in HealingHandler.HealthPotionPriority and must also count.
        var apple = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 3 },
            Durability = 1,
        };
        await player.Inventory.AddItemAsync(13, apple).ConfigureAwait(false);
        Assert.That(OfflinePlayerMuHelper.HasHealingPotion(player), Is.True);
    }

    private static HNMO.GameLogic.NPC.NonPlayerCharacter CreateVaultKeeper(HNMO.GameLogic.Player player)
    {
        var def = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 240,
            Designation = "Safety Guardian",
            NpcWindow = HNMO.DataModel.Configuration.NpcWindow.VaultStorage,
        };
        var spawn = new HNMO.Persistence.BasicModel.MonsterSpawnArea
        {
            MonsterDefinition = def,
            X1 = player.Position.X,
            X2 = player.Position.X,
            Y1 = player.Position.Y,
            Y2 = player.Position.Y,
        };
        return new HNMO.GameLogic.NPC.NonPlayerCharacter(spawn, def, player.CurrentMap!);
    }

    private static HNMO.Persistence.BasicModel.Item CreateJewel(byte group, short number) => new()
    {
        Definition = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = group,
            Number = number,
            Width = 1,
            Height = 1,
            Durability = 1,
            IsStorable = true,
        },
        Durability = 1,
    };

    private static async ValueTask<HNMO.GameLogic.Player> CreatePlayerWithVaultAsync(bool locked = false, string? vaultPassword = null, params HNMO.DataModel.Entities.Item[] vaultItems)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var vaultStorage = new HNMO.Persistence.BasicModel.ItemStorage();
        foreach (var item in vaultItems)
        {
            vaultStorage.Items.Add(item);
        }

        var accountMock = new Moq.Mock<HNMO.DataModel.Entities.Account>();
        accountMock.SetupAllProperties();
        accountMock.Setup(a => a.Attributes).Returns(new List<HNMO.AttributeSystem.StatAttribute>());
        accountMock.Setup(a => a.UnlockedCharacterClasses).Returns(new List<HNMO.DataModel.Configuration.CharacterClass>());
        accountMock.Object.Vault = vaultStorage;
        accountMock.Object.VaultPassword = vaultPassword ?? string.Empty;
        player.Account = accountMock.Object;
        player.IsVaultLocked = locked;
        await player.PlayerState.TryAdvanceToAsync(HNMO.GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
        return player;
    }

    [Test]
    public async Task TryDepositJewelsViaVaultSession_MovesJewelAndRestoresStateAsync()
    {
        var player = await CreatePlayerWithVaultAsync().ConfigureAwait(false);
        var jewel = CreateJewel(14, 13); // Bless
        await player.Inventory!.AddItemAsync(12, jewel).ConfigureAwait(false);
        var keeper = CreateVaultKeeper(player);

        var result = await OfflinePlayerMuHelper.TryDepositJewelsViaVaultSessionAsync(
            player,
            player.Inventory,
            keeper,
            saveAsync: () => Task.FromResult(true)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(OfflinePlayerMuHelper.JewelDepositOutcome.Moved));
            Assert.That(result.MovedCount, Is.EqualTo(1));
            Assert.That(result.RemainingCount, Is.EqualTo(0));
            Assert.That(player.Inventory.GetItem(12), Is.Null);
            Assert.That(player.Account!.Vault!.Items, Has.Count.EqualTo(1));
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.Vault, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(HNMO.GameLogic.PlayerState.EnteredWorld));
        });
    }

    [Test]
    public async Task TryDepositJewelsViaVaultSession_LockedVault_LeavesJewelAndDoesNotBypassAsync()
    {
        var player = await CreatePlayerWithVaultAsync(locked: true, vaultPassword: "1234").ConfigureAwait(false);
        var jewel = CreateJewel(14, 14); // Soul
        await player.Inventory!.AddItemAsync(12, jewel).ConfigureAwait(false);
        var keeper = CreateVaultKeeper(player);

        var result = await OfflinePlayerMuHelper.TryDepositJewelsViaVaultSessionAsync(
            player,
            player.Inventory,
            keeper,
            saveAsync: () => Task.FromResult(true)).ConfigureAwait(false);

        var tracker = new AfkSessionTracker(DateTimeOffset.UtcNow, 100, 0, 0);
        tracker.RecordNote("vault_locked_jewels_kept");
        var summary = tracker.BuildSummary(DateTimeOffset.UtcNow.AddMinutes(1), 100, 0, 0);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(OfflinePlayerMuHelper.JewelDepositOutcome.VaultLocked));
            Assert.That(result.MovedCount, Is.EqualTo(0));
            Assert.That(result.RemainingCount, Is.EqualTo(1));
            Assert.That(player.Inventory.GetItem(12), Is.Not.Null);
            Assert.That(player.IsVaultLocked, Is.True);
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.Vault, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(HNMO.GameLogic.PlayerState.EnteredWorld));
            Assert.That(summary.Notes, Does.Contain("vault_locked_jewels_kept"));
        });
    }

    [Test]
    public async Task TryDepositJewelsViaVaultSession_FullVault_LeavesJewelAndRestoresStateAsync()
    {
        var filler = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Width = 8, Height = 15, Durability = 1, IsStorable = true },
            Durability = 1,
            ItemSlot = 0,
        };
        var player = await CreatePlayerWithVaultAsync(vaultItems: filler).ConfigureAwait(false);

        var jewel = CreateJewel(14, 16); // Life
        await player.Inventory!.AddItemAsync(12, jewel).ConfigureAwait(false);
        var keeper = CreateVaultKeeper(player);

        var result = await OfflinePlayerMuHelper.TryDepositJewelsViaVaultSessionAsync(
            player,
            player.Inventory,
            keeper,
            saveAsync: () => Task.FromResult(true)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(OfflinePlayerMuHelper.JewelDepositOutcome.VaultFull));
            Assert.That(result.MovedCount, Is.EqualTo(0));
            Assert.That(result.RemainingCount, Is.EqualTo(1));
            Assert.That(player.Inventory.GetItem(12), Is.Not.Null);
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.Vault, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(HNMO.GameLogic.PlayerState.EnteredWorld));
        });
    }

    [Test]
    public async Task TryDepositJewelsViaVaultSession_SaveThrows_ReturnsSaveFailedAndRestoresStateAsync()
    {
        var player = await CreatePlayerWithVaultAsync().ConfigureAwait(false);
        var jewel = CreateJewel(12, 15); // Chaos
        await player.Inventory!.AddItemAsync(12, jewel).ConfigureAwait(false);
        var keeper = CreateVaultKeeper(player);

        var result = await OfflinePlayerMuHelper.TryDepositJewelsViaVaultSessionAsync(
            player,
            player.Inventory,
            keeper,
            saveAsync: () => throw new InvalidOperationException("simulated save error")).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(OfflinePlayerMuHelper.JewelDepositOutcome.SaveFailed));
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.Vault, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(HNMO.GameLogic.PlayerState.EnteredWorld));
        });
    }

    [Test]
    public async Task TryDepositJewelsViaVaultSession_SaveReturnsFalse_ReportsSaveFailedAsync()
    {
        var player = await CreatePlayerWithVaultAsync().ConfigureAwait(false);
        var jewel = CreateJewel(12, 15); // Chaos
        await player.Inventory!.AddItemAsync(12, jewel).ConfigureAwait(false);
        var keeper = CreateVaultKeeper(player);

        var result = await OfflinePlayerMuHelper.TryDepositJewelsViaVaultSessionAsync(
            player,
            player.Inventory,
            keeper,
            saveAsync: () => Task.FromResult(false)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(OfflinePlayerMuHelper.JewelDepositOutcome.SaveFailed));
            Assert.That(result.MovedCount, Is.EqualTo(1));
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.Vault, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(HNMO.GameLogic.PlayerState.EnteredWorld));
        });
    }
}
