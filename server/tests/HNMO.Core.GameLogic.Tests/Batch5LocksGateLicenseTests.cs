// <copyright file="Batch5LocksGateLicenseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Tests.CastleSiege;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #5 Track 2: 1.0.9 Locks migration, legacy unlock non-resurrection, BackupInventory consumption, and late login license release ordering.</summary>
[TestFixture]
internal sealed class Batch5LocksGateLicenseTests : CashShopTestBase
{
    /// <summary>Verifies reading 1.0.9 <c>Locks</c> JSON from both legacy <c>account-safety.json</c> and <c>accountSafety.account</c> feature-state payloads, preserving unknown fields and preventing resurrection after unlock.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LegacyLocksAndFeatureStateLoadUnlockAndDoNotResurrectAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-b5-locks-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var stateFile = Path.Combine(tempDir, "hnmo-state.json");
            var legacyFile = Path.Combine(tempDir, "account-safety.json");
            var store = new InMemoryStateStore();

            var itemLegacy = await this.AddAsync(12, this.Kind()).ConfigureAwait(false);
            var itemFeature = await this.AddAsync(13, this.Kind()).ConfigureAwait(false);
            itemLegacy.EnsureSerial();
            itemFeature.EnsureSerial();
            this.Player.Account!.LoginName = "miguser";
            this.Player.Account.VaultPassword = VaultPinSecurity.HashPin("1234");

            // 1. Seed legacy 1.0.9 account-safety.json with "Locks" format + unknown fields.
            var legacyJson = JsonSerializer.Serialize(new
            {
                extraTopLevel = "keep-me",
                Accounts = new Dictionary<string, object>
                {
                    ["miguser"] = new
                    {
                        extraAccount = 42,
                        Locks = new[]
                        {
                            new
                            {
                                ItemId = itemLegacy.GetId(),
                                Description = "Legacy Sword",
                                extraLock = "preserve-lock",
                            },
                        },
                    },
                },
            });
            File.WriteAllText(legacyFile, legacyJson);

            // 2. Seed simulated hnmo.player_feature_state payload (feature = 'accountSafety.account').
            var featurePayload = JsonSerializer.Serialize(new
            {
                Locks = new[]
                {
                    new
                    {
                        ItemId = itemFeature.GetId(),
                        Description = "Feature Shield",
                        customTag = "v109",
                    },
                },
            });

            var parsed = AccountSafetyPlugIn.ParseFeatureStateLocks(featurePayload);
            Assert.Multiple(() =>
            {
                Assert.That(AccountSafetyPlugIn.FeatureStateAccountKey, Is.EqualTo("accountSafety.account"));
                Assert.That(AccountSafetyPlugIn.SelectAccountLocksSql, Does.Contain("hnmo.player_feature_state").And.Contain("@feature").And.Contain("@scopeId"));
                Assert.That(parsed, Has.Count.EqualTo(1));
                Assert.That(parsed[0].ItemId, Is.EqualTo(itemFeature.GetId()));
                Assert.That(parsed[0].Name, Is.EqualTo("Feature Shield"));
                Assert.That(parsed[0].ExtensionData, Does.ContainKey("customTag"));
            });

            var safety1 = new AccountSafetyPlugIn
            {
                Configuration = new() { FileName = stateFile, UnlockWaitHours = 0 },
                StateStore = store,
                FeatureStatePayloadLoader = login => string.Equals(login, "miguser", StringComparison.OrdinalIgnoreCase) ? featurePayload : null,
            };

            Assert.Multiple(() =>
            {
                Assert.That(safety1.IsItemLocked(this.Player, itemLegacy), Is.True);
                Assert.That(safety1.IsItemLocked(this.Player, itemFeature), Is.True);
            });

            // 3. Unlock both migrated locks immediately.
            Assert.Multiple(() =>
            {
                Assert.That(safety1.TryUnlockItem(this.Player, "inventory", 12, "1234", out _), Is.True);
                Assert.That(safety1.TryUnlockItem(this.Player, "inventory", 13, "1234", out _), Is.True);
            });

            // 4. Reload with a fresh plugin instance still pointing at the same DB payload and legacy file: neither lock resurrects!
            var safety2 = new AccountSafetyPlugIn
            {
                Configuration = new() { FileName = stateFile, UnlockWaitHours = 0 },
                StateStore = store,
                FeatureStatePayloadLoader = login => string.Equals(login, "miguser", StringComparison.OrdinalIgnoreCase) ? featurePayload : null,
            };

            Assert.Multiple(() =>
            {
                Assert.That(safety2.IsItemLocked(this.Player, itemLegacy), Is.False, "Unlocked legacy JSON lock must not resurrect.");
                Assert.That(safety2.IsItemLocked(this.Player, itemFeature), Is.False, "Unlocked feature-state lock must not resurrect.");
            });

            // 5. Verify unknown fields in account-safety.json were preserved and the unlocked lock was removed from Locks.
            using var doc = JsonDocument.Parse(File.ReadAllText(legacyFile));
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("extraTopLevel").GetString(), Is.EqualTo("keep-me"));
                var acct = doc.RootElement.GetProperty("Accounts").GetProperty("miguser");
                Assert.That(acct.GetProperty("extraAccount").GetInt32(), Is.EqualTo(42));
                Assert.That(acct.GetProperty("Locks").GetArrayLength(), Is.Zero);
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies <see cref="Player.TryUseUpAsync"/> updates <see cref="BackupItemStorage"/> on partial consumption and removes fully consumed items so restoring the backup cannot recreate them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TryUseUpKeepsPartialAndRemovesFullFromBackupInventoryAsync()
    {
        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 10 };
        var stacked = await this.AddAsync(12, def, durability: 5).ConfigureAwait(false);
        var single = await this.AddAsync(13, def, durability: 1).ConfigureAwait(false);

        var backup = new BackupItemStorage(this.Player.Inventory!);
        this.Player.BackupInventory = backup;

        var tryUseUp = typeof(Player).GetMethod("TryUseUpAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Partial consume: 5 -> 3.
        Assert.That(await ((ValueTask<bool>)tryUseUp.Invoke(this.Player, [stacked, 2])!).ConfigureAwait(false), Is.True);
        Assert.That(stacked.Durability, Is.EqualTo(3));

        // Full consume: removed from inventory and backup.
        Assert.That(await ((ValueTask<bool>)tryUseUp.Invoke(this.Player, [single, null])!).ConfigureAwait(false), Is.True);
        Assert.That(this.Player.Inventory!.GetItem(13), Is.Null);

        // Restoring the backup must NOT bring back the consumed pieces or the deleted item.
        this.Player.BackupInventory = null;
        await backup.RestoreAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory.GetItem(12), Is.SameAs(stacked));
            Assert.That(stacked.Durability, Is.EqualTo(3));
            Assert.That(this.Player.Inventory.GetItem(13), Is.Null);
        });
    }

    /// <summary>Verifies a late login failure releases the real <see cref="LicensedPlaces"/> slot BEFORE nulling <see cref="Player.Account"/> so no seat leaks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LateLoginFailureReleasesLicensedPlaceBeforeClearingAccountAsync()
    {
        var world = new PlayerWorld();
        world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        var places = new LicensedPlaces();
        world.LicensedPlaces = places;

        using var context = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration);
        var account = context.CreateNew<Model.Account>();
        account.LoginName = "leakcheck";
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pw", 4);
        await context.SaveChangesAsync().ConfigureAwait(false);

        var views = new PlayerViews();
        var player = new Player(world, views, world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        // Force CompleteAsync (LoginScreen -> Authenticated) to fail AFTER TryAcquire succeeds.
        player.PlayerState.StateChanging += (_, e) =>
        {
            if (e.Next == PlayerState.Authenticated)
            {
                e.Cancel = true;
            }
        };

        await using (player.ConfigureAwait(false))
        {
            await new LoginAction().LoginAsync(player, "leakcheck", "pw").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.ConnectionError}" }));
                Assert.That(player.Account, Is.Null);
                Assert.That(places.TotalActiveCount, Is.Zero, "License seat must be released using the real account key before Account is nulled.");
            });
        }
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

/// <summary>Verifies castle structure upgrades refuse while the player is busy with items (trade/craft/backup).</summary>
[TestFixture]
internal sealed class CastleSiegeStructureBusyGuardTests : CastleSiegeTestBase
{
    /// <summary>Refuses <see cref="CastleSiegeContext.UpgradeStructureAsync"/> while <see cref="Player.BackupInventory"/> is active without charging Zen or consuming jewels.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpgradeStructureRefusesWhenBusyWithItemsAsync()
    {
        var owner = await this.AddGuildAsync("Owner").ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, owner.Id)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00:00").ConfigureAwait(false);
        await this.StoreAsync((data, context) =>
        {
            var state = context.CreateNew<CastleSiegeNpcState>();
            (state.MonsterNumber, state.InstanceId, state.CurrentHp, state.DefenseLevel, state.RegenLevel, state.LifeLevel) = (CastleSiegeRules.GateNumber, 1, 1_000_000, 0, 0, 0);
            data.NpcStates.Add(state);
        }).ConfigureAwait(false);
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00:00").ConfigureAwait(false);

        var (master, views) = await this.ComeAsync("Master", 1, money: 1500).ConfigureAwait(false);
        var jewel = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 31, Width = 1, Height = 1, Durability = 1 });
        Assert.That(await master.Inventory!.AddItemAsync(12, jewel).ConfigureAwait(false), Is.True);

        // Simulate open trade/craft backup inventory.
        master.BackupInventory = new BackupItemStorage(master.Inventory);
        views.TakeLog();
        await this.Siege.UpgradeStructureAsync(master, (uint)CastleSiegeRules.GateNumber, 1, CastleSiegeUpgradeType.Life, 1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(views.TakeLog().Where(x => x.StartsWith("structure", StringComparison.Ordinal)), Is.EqualTo(new[] { "structure upgraded Failed 277/1 Life 1" }));
            Assert.That(master.Money, Is.EqualTo(1500));
            Assert.That(master.Inventory.GetItem(12), Is.SameAs(jewel));
        });

        // Clearing backup allows the upgrade to succeed normally.
        master.BackupInventory = null;
        await this.Siege.UpgradeStructureAsync(master, (uint)CastleSiegeRules.GateNumber, 1, CastleSiegeUpgradeType.Life, 1).ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.StartsWith("structure", StringComparison.Ordinal)), Is.EqualTo(new[] { "structure upgraded Success 277/1 Life 1" }));
    }
}
