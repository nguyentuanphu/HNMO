// <copyright file="Batch4GameSecurityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch 4 game integrity items (offered-only restore, siege mark guard, vault/session alignment, legacy locks, pending sales, valuable level).</summary>
[TestFixture]
internal sealed class Batch4GameSecurityTests : ActionTestBase
{
    /// <summary>Cancelling a crafting dialog restores only offered mix items and never resurrects a non-offered consumed item.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CraftingCancelDoesNotResurrectConsumedNonOfferedItemAsync()
    {
        var mixItemDef = this.Kind();
        var consumedDef = this.Kind();
        var mixItem = await this.AddAsync(12, mixItemDef, 1).ConfigureAwait(false);
        var consumedItem = await this.AddAsync(13, consumedDef, 1).ConfigureAwait(false);

        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        // Simulate consuming a non-offered item (e.g. consumed outside the crafting window) before cancel/disconnect.
        var inventory = this.Player.SelectedCharacter!.Inventory!;
        Assert.That(await this.Player.Inventory!.RemoveItemAsync(consumedItem).ConfigureAwait(false), Is.True);

        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.Items, Does.Contain(mixItem));
        Assert.That(inventory.Items, Does.Not.Contain(consumedItem));
    }

    /// <summary>Opening the vault NPC is allowed while locked; unlocking vault unlocks AccountSafety session, and /unlock unlocks vault.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultNpcOpenAndUnlockAlignWithAccountSafetySessionAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, AccountSafetyPlugIn>();
        var safety = AccountSafetyPlugIn.Find(this.World)!;
        safety.StateStore = new MemoryStateStore();
        safety.Configuration = new AccountSafetyConfiguration
        {
            RequireForVault = true,
            RequireForTrade = true,
            UnlockedMinutes = 30,
        };

        this.Player.Account!.VaultPassword = VaultPinSecurity.HashPin("1234");
        Assert.That(safety.IsSessionUnlocked(this.Player), Is.False);

        // 1. Opening Vault NPC must NOT be blocked before PIN prompt opens.
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        Assert.That(this.Player.Vault, Is.Not.Null);
        Assert.That(this.Player.IsVaultLocked, Is.True);

        // 2. Right PIN in UnlockVaultAction unlocks both Vault and AccountSafety session.
        await new UnlockVaultAction().UnlockVaultAsync(this.Player, "1234").ConfigureAwait(false);
        Assert.That(this.Player.IsVaultLocked, Is.False);
        Assert.That(safety.IsSessionUnlocked(this.Player), Is.True);

        // 3. Re-locking locks both; /unlock <pin> unlocks both again.
        safety.LockSession(this.Player);
        Assert.That(this.Player.IsVaultLocked, Is.True);
        Assert.That(safety.IsSessionUnlocked(this.Player), Is.False);

        var cmd = new UnlockChatCommandPlugIn();
        await cmd.HandleCommandAsync(this.Player, "/unlock 1234").ConfigureAwait(false);
        Assert.That(safety.IsSessionUnlocked(this.Player), Is.True);
        Assert.That(this.Player.IsVaultLocked, Is.False);
    }

    /// <summary>Legacy account-safety.json loads item locks without losing unknown fields, and RequireForValuableItems enforces minimum level.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LegacyAccountSafetyFileValuableLevelAndPendingSalesWorkAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-legacy-safety-{Guid.NewGuid():N}", "account-safety.json");
        Directory.CreateDirectory(Path.GetDirectoryName(tempFile)!);
        try
        {
            var login = this.Player.Account!.LoginName;
            var swordDef = this.Kind();
            var lowItem = await this.AddAsync(12, swordDef, 1).ConfigureAwait(false);
            lowItem.Level = 5;
            var highItem = await this.AddAsync(13, swordDef, 1).ConfigureAwait(false);
            highItem.Level = 9;

            var legacyJson = $$"""
                {
                  "{{login}}": {
                    "lockedItems": [
                      { "storage": "inventory", "slot": 12, "name": "LegacyBlade", "customTag": "keep-me" }
                    ],
                    "legacyFlag": true
                  }
                }
                """;
            await File.WriteAllTextAsync(tempFile, legacyJson).ConfigureAwait(false);

            // Round-trip extension data preservation check.
            var parsed = JsonSerializer.Deserialize<Dictionary<string, AccountSafetyState.AccountRecord>>(legacyJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            Assert.That(parsed[login].ExtensionData, Does.ContainKey("legacyFlag"));
            Assert.That(parsed[login].LockedItems[0].ExtensionData, Does.ContainKey("customTag"));

            this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, AccountSafetyPlugIn>();
            var safety = AccountSafetyPlugIn.Find(this.World)!;
            safety.StateStore = new MemoryStateStore();
            safety.Configuration = new AccountSafetyConfiguration
            {
                FileName = tempFile,
                ItemLockEnabled = true,
                RequireForValuableItems = true,
                ValuableMinimumLevel = 9,
            };
            this.Player.Account.VaultPassword = VaultPinSecurity.HashPin("4321");

            // Legacy lock detected from account-safety.json.
            Assert.That(safety.IsItemLocked(this.Player, lowItem), Is.True);

            // Valuable level gate: +5 allowed when unlocked-by-item-lock isn't triggered, +9 blocked when session is locked.
            var restrictions = new PlayerRestrictions();
            Assert.That(restrictions.IsLocked(this.Player, RestrictedAction.Drop, lowItem), Is.False);
            Assert.That(restrictions.IsLocked(this.Player, RestrictedAction.Drop, highItem), Is.True);

            // Pending sale marker blocks and SettlePendingSalesAsync clears when slot is empty.
            restrictions.MarkSalePending(this.Player.SelectedCharacter!, 204);
            Assert.That(restrictions.IsSalePending(this.Player, 204), Is.True);
            await restrictions.SettlePendingSalesAsync(this.Player).ConfigureAwait(false);
            Assert.That(restrictions.IsSalePending(this.Player, 204), Is.False);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tempFile)!, recursive: true);
        }
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _sections = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var key = $"{fileName}|{sectionKey}";
            var current = this._sections.TryGetValue(key, out var value) ? value as T : null;
            var next = mutator(current);
            this._sections[key] = next;
            return next;
        }
    }
}
