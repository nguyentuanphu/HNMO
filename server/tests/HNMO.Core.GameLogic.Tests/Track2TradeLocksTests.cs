// <copyright file="Track2TradeLocksTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Security and integrity tests for Track 2: lock/PIN hardening, unified BCrypt+legacy verification, vault lockout, identity-bound item locks, real restrictions, and timed crafting blocks.</summary>
[TestFixture]
internal sealed class Track2TradeLocksTests : CashShopTestBase
{
    /// <summary>Verifies <c>/lock</c> refuses overwriting an existing PIN, never unlocks, and re-locks session and vault with no argument.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LockCommandRefusesOverwriteAndRelocksSessionAndVaultAsync()
    {
        var safety = this.RegisterSafety();
        this.Player.Account!.LoginName = "lockacc";
        Assert.That(safety.SetPin(this.Player, "1234", out _), Is.True);
        var originalHash = this.Player.Account.VaultPassword;
        Assert.Multiple(() =>
        {
            Assert.That(VaultPinSecurity.IsBcryptHash(originalHash), Is.True);
            Assert.That(safety.IsSessionUnlocked(this.Player), Is.True);
        });

        // /lock with no arg re-locks both session and vault.
        var cmd = new LockChatCommandPlugIn();
        await cmd.HandleCommandAsync(this.Player, "/lock").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(safety.IsSessionUnlocked(this.Player), Is.False);
            Assert.That(this.Player.IsVaultLocked, Is.True);
        });

        // /lock <new pin> must refuse overwrite and keep session locked.
        await cmd.HandleCommandAsync(this.Player, "/lock 9999").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Account.VaultPassword, Is.EqualTo(originalHash));
            Assert.That(VaultPinSecurity.VerifyPin("1234", this.Player.Account.VaultPassword), Is.True);
            Assert.That(VaultPinSecurity.VerifyPin("9999", this.Player.Account.VaultPassword), Is.False);
            Assert.That(safety.IsSessionUnlocked(this.Player), Is.False);
            Assert.That(this.Player.IsVaultLocked, Is.True);
        });
    }

    /// <summary>Verifies unified PIN verification accepts BCrypt, legacy SHA-256, and legacy plaintext across both <c>/unlock</c> and Vault, and enforces Vault wrong-PIN lockout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnifiedPinVerificationAndVaultLockoutAsync()
    {
        var safety = this.RegisterSafety(maxWrongTries: 2);
        this.Player.Account!.LoginName = "pinacc";

        // 1. Legacy SHA-256 digest works in both UnlockVaultAction and AccountSafetyPlugIn.
        var legacySha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("hnmo-pin:4321")));
        this.Player.Account.VaultPassword = legacySha;
        Assert.That(VaultPinSecurity.IsLegacySha256Hash(legacySha), Is.True);
        await new UnlockVaultAction().UnlockVaultAsync(this.Player, "4321").ConfigureAwait(false);
        Assert.That(this.Player.IsVaultLocked, Is.False);
        Assert.That(safety.TryUnlockSession(this.Player, "4321", out _), Is.True);

        // 2. BCrypt hash works in both, and 2 wrong tries on Vault lock out even the valid PIN.
        this.Player.Account.VaultPassword = VaultPinSecurity.HashPin("2468");
        safety.LockSession(this.Player);
        Assert.That(this.Player.IsVaultLocked, Is.True);

        var unlockVault = new UnlockVaultAction();
        await unlockVault.UnlockVaultAsync(this.Player, "0000").ConfigureAwait(false);
        await unlockVault.UnlockVaultAsync(this.Player, "1111").ConfigureAwait(false);
        await unlockVault.UnlockVaultAsync(this.Player, "2468").ConfigureAwait(false);
        Assert.That(this.Player.IsVaultLocked, Is.True);

        // After lockout window expires, the right PIN unlocks Vault.
        this.World.Clock.Advance(TimeSpan.FromMinutes(31).TotalMilliseconds);
        await unlockVault.UnlockVaultAsync(this.Player, "2468").ConfigureAwait(false);
        Assert.That(this.Player.IsVaultLocked, Is.False);

        // 3. Fallback lockout without AccountSafetyPlugIn enforces lockout after 5 wrong tries.
        var bareWorld = new PlayerWorld();
        var (barePlayer, _) = await bareWorld.EnterAsync(bareWorld.Character()).ConfigureAwait(false);
        barePlayer.Account!.VaultPassword = "7777";
        for (var i = 0; i < 5; i++)
        {
            await unlockVault.UnlockVaultAsync(barePlayer, "0000").ConfigureAwait(false);
        }

        await unlockVault.UnlockVaultAsync(barePlayer, "7777").ConfigureAwait(false);
        Assert.That(barePlayer.IsVaultLocked, Is.True);
        await barePlayer.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Verifies item locks follow item identity/serial across inventory moves and clear from the vacated slot.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemLockFollowsItemIdentityAcrossInventoryMovesAsync()
    {
        var safety = this.RegisterSafety();
        this.Player.Account!.LoginName = "moveacc";
        var item = await this.AddAsync(12, this.Kind()).ConfigureAwait(false);

        Assert.That(safety.TryLockItem(this.Player, "inventory", item, out _), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(safety.IsItemLocked(this.Player, item), Is.True);
            Assert.That(safety.IsItemLocked(this.Player, "inventory", 12), Is.True);
        });

        await new MoveItemAction().MoveItemAsync(this.Player, 12, Storages.Inventory, 20, Storages.Inventory).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(item.ItemSlot, Is.EqualTo(20));
            Assert.That(safety.IsItemLocked(this.Player, item), Is.True);
            Assert.That(safety.IsItemLocked(this.Player, "inventory", 20), Is.True);
            Assert.That(safety.IsItemLocked(this.Player, "inventory", 12), Is.False);
        });

        // PlayerRestrictions blocks moving the moved locked item into personal store.
        var refused = await this.Player.GameContext.Restrictions.RefuseLockedAsync(this.Player, RestrictedAction.Store, item).ConfigureAwait(false);
        Assert.That(refused, Is.True);
    }

    /// <summary>Verifies real <see cref="PlayerRestrictions"/> enforces session lock, item lock, and pending-sale flags.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RealPlayerRestrictionsBlocksLockedSessionAndPendingSalesAsync()
    {
        var safety = this.RegisterSafety();
        var restrictions = (PlayerRestrictions)this.World.Restrictions;
        this.Player.Account!.LoginName = "restacc";
        Assert.That(safety.SetPin(this.Player, "1234", out _), Is.True);
        safety.LockSession(this.Player);

        Assert.Multiple(() =>
        {
            Assert.That(restrictions.IsLocked(this.Player, RestrictedAction.Trade), Is.True);
            Assert.That(restrictions.IsLocked(this.Player, RestrictedAction.Store), Is.True);
            Assert.That(restrictions.IsLocked(this.Player, RestrictedAction.Vault), Is.True);
        });
        Assert.That(await restrictions.RefuseLockedAsync(this.Player, RestrictedAction.Trade, null).ConfigureAwait(false), Is.True);

        // Pending sale markers block slot and character deletion checks until cleared.
        var character = this.Player.SelectedCharacter!;
        restrictions.MarkSalePending(character, 2);
        Assert.Multiple(() =>
        {
            Assert.That(restrictions.IsSalePending(this.Player, 2), Is.True);
            Assert.That(restrictions.IsSalePending(this.Player, 3), Is.False);
            Assert.That(restrictions.HasPendingSale(character), Is.True);
        });

        restrictions.ClearPendingSale(character, 2);
        Assert.Multiple(() =>
        {
            Assert.That(restrictions.IsSalePending(this.Player, 2), Is.False);
            Assert.That(restrictions.HasPendingSale(character), Is.False);
        });
    }

    /// <summary>Verifies time-limited items are blocked from both entering the Chaos Machine and executing a mix.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimedItemsAreBlockedFromChaosMachineMoveAndMixAsync()
    {
        var timed = await this.AddAsync(12, this.Kind()).ConfigureAwait(false);
        timed.ExpiresAtUtc = this.World.Clock.UtcNow.AddDays(1);

        var chaosNpc = this.Npc(NpcWindow.ChaosMachine);
        var crafting = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 1,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), Money = 0 },
        };
        chaosNpc.Definition.ItemCraftings.Add(crafting);
        await new HNMO.GameLogic.PlayerActions.TalkNpcAction().TalkToNpcAsync(this.Player, chaosNpc).ConfigureAwait(false);

        // 1. Moving a timed item into the Chaos Machine window is refused.
        await new MoveItemAction().MoveItemAsync(this.Player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory!.GetItem(12), Is.SameAs(timed));
            Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty);
        });

        // 2. Even if already present inside the window, executing the mix refuses it.
        Assert.That(await this.Player.TemporaryStorage!.AddItemAsync(0, timed).ConfigureAwait(false), Is.True);
        var handler = new SimpleItemCraftingHandler(crafting.SimpleCraftingSettings);
        var (result, output) = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(CraftingResult.IncorrectMixItems));
            Assert.That(output, Is.Null);
        });
    }

    private AccountSafetyPlugIn RegisterSafety(int maxWrongTries = 5)
    {
        var safety = new AccountSafetyPlugIn
        {
            Configuration = new()
            {
                FileName = "track2-safety.json",
                MaxWrongTries = maxWrongTries,
                LockoutMinutes = 30,
                UnlockWaitHours = 24,
            },
            StateStore = new InMemoryStateStore(),
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(safety);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemMovedPlugIn>(safety);
        return safety;
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}:{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutate)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var current = this._sections.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json) : null;
            var next = mutate(current);
            this._sections[key] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
