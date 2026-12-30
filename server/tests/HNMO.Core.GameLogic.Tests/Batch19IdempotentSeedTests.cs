// <copyright file="Batch19IdempotentSeedTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Endgame;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies idempotency, zero duplicate entries, and unknown-field preservation across repeated 1.0.9 compatibility reads and save/load/re-save cycles.</summary>
[TestFixture]
internal sealed class Batch19IdempotentSeedTests
{
    /// <summary>SeasonRegistry.ResetDefaults run twice restores all four realms identically with no drift or duplicates.</summary>
    [Test]
    public void SeasonRegistryResetDefaultsIsIdempotentAcrossAllFourRealms()
    {
        try
        {
            var custom = SeasonRegistry.Get(RealmKind.SeasonSix) with { MaximumNormalLevel = 999 };
            SeasonRegistry.Register(custom);

            SeasonRegistry.ResetDefaults();
            var first = SnapshotRegistry();

            SeasonRegistry.ResetDefaults();
            var second = SnapshotRegistry();

            Assert.Multiple(() =>
            {
                Assert.That(first, Has.Count.EqualTo(4));
                Assert.That(second, Is.EqualTo(first));
                Assert.That(SeasonRegistry.Get(RealmKind.SeasonSix).MaximumNormalLevel, Is.EqualTo(400));
                Assert.That(SeasonRegistry.Get(RealmKind.SeasonNine).SupportsPentagram, Is.True);
                Assert.That(SeasonRegistry.Get(RealmKind.Arena).IsArena, Is.True);
                Assert.That(SeasonRegistry.Get(RealmKind.Classic).IsClassic, Is.True);
            });
        }
        finally
        {
            SeasonRegistry.ResetDefaults();
        }

        static List<string> SnapshotRegistry() =>
        [
            .. SeasonRegistry.All.Select(c =>
                $"{c.RealmKind}|{c.Key}|{c.MaximumNormalLevel}|{c.DefaultMasterLevelCap}|{c.MinimumMonsterLevelForMasterExperience}|{c.SupportsMasterSkills}|{c.SupportsMuun}|{c.SupportsPentagram}|{c.SupportsHarmony}|{c.SupportsSocketItems}|{c.SupportsLevel380}|{c.SupportsAncient}|{c.SupportsGens}|{c.SupportsCashShop}|{c.SupportsCastleSiege}|{c.SupportsEndgameSystems}|{c.IsArena}|{c.IsClassic}"),
        ];
    }

    /// <summary>Legacy 1.0.9 AccountSafety Locks/AccountLocks/player_feature_state import and unlock run twice without duplicates, resurrection, or dropped unknown fields.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountSafetyLegacy109ImportAndUnlockAreIdempotentAsync()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-b19-safety-");
        try
        {
            var statePath = Path.Combine(tempDir.FullName, "hnmo-state.json");
            var legacyPath = Path.Combine(tempDir.FullName, "account-safety.json");
            var itemId1 = Guid.NewGuid();
            var serial1 = Guid.NewGuid();

            var world = new PlayerWorld();
            var (player, _) = await world.EnterAsync().ConfigureAwait(false);
            try
            {
                player.Account!.LoginName = "hero109";
                var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Blade", Width = 1, Height = 2, Durability = 20, IsActive = true };
                world.Configuration.Items.Add(swordDef);
                var lockedItem = player.PersistenceContext.CreateNew<Item>();
                lockedItem.Definition = swordDef;
                lockedItem.ItemSlot = 12;
                lockedItem.Serial = serial1;
                await player.Inventory!.AddItemAsync(lockedItem).ConfigureAwait(false);
                itemId1 = lockedItem.GetId();

                var legacyJson = $$$"""
                {
                  "topLevelExtra": "keep-top",
                  "Accounts": {
                    "hero109": {
                      "WrongTries": 0,
                      "accountExtra": "keep-acc",
                      "Locks": [
                        { "ItemId": "{{{itemId1}}}", "Serial": "{{{serial1}}}", "Storage": "inventory", "Slot": 12, "Description": "Blade", "entryExtra": "keep-entry" }
                      ],
                      "AccountLocks": [
                        { "Storage": "vault", "Slot": 3, "Description": "Shield", "legacyTag": 99 },
                        { "ItemId": "{{{itemId1}}}", "Serial": "{{{serial1}}}", "Storage": "inventory", "Slot": 12, "Description": "Blade Dup" }
                      ]
                    }
                  }
                }
                """;
                await File.WriteAllTextAsync(legacyPath, legacyJson).ConfigureAwait(false);

                string featurePayload = $$$"""
                {
                  "payload": {
                    "Locks": [
                      { "ItemId": "{{{itemId1}}}", "Serial": "{{{serial1}}}", "Storage": "inventory", "Slot": 12, "Description": "Blade Feature Dup" },
                      { "Storage": "vault", "Slot": 3, "Description": "Shield Feature" }
                    ]
                  }
                }
                """;

                var cfg = new AccountSafetyConfiguration { FileName = statePath, ItemLockEnabled = true, UnlockWaitHours = 0 };
                var plugIn = new AccountSafetyPlugIn
                {
                    Configuration = cfg,
                    StateStore = new HnmoStateStore(),
                    FeatureStatePayloadLoader = login => string.Equals(login, "hero109", StringComparison.OrdinalIgnoreCase) ? featurePayload : null,
                };

                // Two consecutive reads must never duplicate entries.
                Assert.Multiple(() =>
                {
                    Assert.That(plugIn.IsItemLocked(player, lockedItem), Is.True);
                    Assert.That(plugIn.IsItemLocked(player, "vault", 3), Is.True);
                    Assert.That(plugIn.IsItemLocked(player, lockedItem), Is.True);
                    Assert.That(plugIn.IsItemLocked(player, "vault", 3), Is.True);
                });

                // Unlock the AccountLocks vault entry (slot 3).
                var unlockedFirst = plugIn.TryUnlockItem(player, "vault", 3, string.Empty, out _);
                var unlockedSecond = plugIn.TryUnlockItem(player, "vault", 3, string.Empty, out _);

                // Reload plugin from disk twice to verify no resurrection and no duplicate tombstones.
                var reloaded = new AccountSafetyPlugIn
                {
                    Configuration = cfg,
                    StateStore = new HnmoStateStore(),
                    FeatureStatePayloadLoader = login => string.Equals(login, "hero109", StringComparison.OrdinalIgnoreCase) ? featurePayload : null,
                };

                Assert.Multiple(() =>
                {
                    Assert.That(unlockedFirst, Is.True);
                    Assert.That(unlockedSecond, Is.False);
                    Assert.That(reloaded.IsItemLocked(player, "vault", 3), Is.False);
                    Assert.That(reloaded.IsItemLocked(player, "vault", 3), Is.False);
                    Assert.That(reloaded.IsItemLocked(player, lockedItem), Is.True);
                });

                var stateAfter = new HnmoStateStore().Read<AccountSafetyState>(statePath, AccountSafetyPlugIn.SectionKey)!;
                Assert.That(stateAfter.Accounts["hero109"].ClearedLegacyLocks.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(stateAfter.Accounts["hero109"].ClearedLegacyLocks.Count));

                var legacyAfter = JsonNode.Parse(await File.ReadAllTextAsync(legacyPath).ConfigureAwait(false))!.AsObject();
                var accountObj = legacyAfter["Accounts"]!["hero109"]!.AsObject();
                var accountLocksAfter = accountObj["AccountLocks"]!.AsArray();
                Assert.Multiple(() =>
                {
                    Assert.That(legacyAfter["topLevelExtra"]?.GetValue<string>(), Is.EqualTo("keep-top"));
                    Assert.That(accountObj["accountExtra"]?.GetValue<string>(), Is.EqualTo("keep-acc"));
                    Assert.That(accountLocksAfter.Count, Is.EqualTo(1));
                    Assert.That(accountLocksAfter[0]!["ItemId"]?.GetValue<string>(), Is.EqualTo(itemId1.ToString()));
                    Assert.That(accountObj["Locks"]![0]!["entryExtra"]?.GetValue<string>(), Is.EqualTo("keep-entry"));
                });
            }
            finally
            {
                await player.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    /// <summary>Repeated reads of CashShopBoughtProduct DB snapshots and legacy GiftMessage JSON payloads return identical results and never leak raw JSON.</summary>
    [Test]
    public void CashShopSnapshotAndLegacyGiftMessageRepeatedReadsAreIdentical()
    {
        var dbDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 31, Name = "DbItem" };
        var legacyDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 21, Name = "LegacyItem" };
        var config = new Model.GameConfiguration();
        config.Items.Add(dbDef);
        config.Items.Add(legacyDef);

        var dbRow = new Model.CashShopStorageItem
        {
            ProductSequence = 10,
            PriceSequence = 1,
            ItemGroup = 14,
            ItemNumber = 31,
            ItemLevel = 9,
            Quantity = 3,
            Duration = TimeSpan.FromHours(4),
            GiftMessage = """{"itemGroup":14,"itemNumber":21,"itemLevel":1,"quantity":1,"message":"Hi!"}""",
        };

        var legacyId = Guid.NewGuid();
        var legacyRow = new Model.CashShopStorageItem
        {
            Id = legacyId,
            ProductSequence = 11,
            PriceSequence = 2,
            GiftMessage = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{legacyId}}}","itemGroup":14,"itemNumber":21,"itemLevel":6,"quantity":2,"duration":"02:00:00","message":"Enjoy!"}""",
        };

        var dbOk1 = CashShopBoughtProduct.TryReadFrom(dbRow, config, out var dbSnap1);
        CashShopBoughtProduct.ClearCacheForTests();
        var dbOk2 = CashShopBoughtProduct.TryReadFrom(dbRow, config, out var dbSnap2);

        var legOk1 = CashShopBoughtProduct.TryReadLegacyGiftMessage(legacyRow, config, out var legSnap1, out var hasLegacy1);
        var legOk2 = CashShopBoughtProduct.TryReadLegacyGiftMessage(legacyRow, config, out var legSnap2, out var hasLegacy2);

        var sanitized1 = CashShopBoughtProduct.SanitizeGiftMessage(legacyRow.GiftMessage, legacyRow.Id);
        var sanitized2 = CashShopBoughtProduct.SanitizeGiftMessage(legacyRow.GiftMessage, legacyRow.Id);

        Assert.Multiple(() =>
        {
            Assert.That(dbOk1, Is.True);
            Assert.That(dbOk2, Is.True);
            Assert.That(dbSnap2, Is.EqualTo(dbSnap1));
            Assert.That(dbSnap1!.ItemDefinition, Is.SameAs(dbDef));

            Assert.That(legOk1, Is.True);
            Assert.That(legOk2, Is.True);
            Assert.That(hasLegacy1, Is.True);
            Assert.That(hasLegacy2, Is.True);
            Assert.That(legSnap2, Is.EqualTo(legSnap1));
            Assert.That(legSnap1!.ItemDefinition, Is.SameAs(legacyDef));

            Assert.That(sanitized1, Is.EqualTo("Enjoy!"));
            Assert.That(sanitized2, Is.EqualTo(sanitized1));
            Assert.That(sanitized2, Does.Not.Contain("itemGroup"));
            Assert.That(sanitized2, Does.Not.Contain("{"));
        });
    }

    /// <summary>MultiVaultPlugIn save/load/re-save cycles produce zero duplicates and preserve unknown JSON fields at state, account, item, and option levels.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultiVaultSaveLoadResavePreservesUnknownFieldsWithZeroDuplicatesAsync()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-b19-mv-");
        try
        {
            var statePath = Path.Combine(tempDir.FullName, "multi-vault.json");
            var world = new PlayerWorld();
            var luckType = ModelBuilder.Option(ItemOptionTypes.Luck);
            var swordDef = new Model.ItemDefinition
            {
                Id = Guid.NewGuid(),
                Group = 0,
                Number = 5,
                Name = "Blade",
                Width = 1,
                Height = 3,
                Durability = 39,
                IsActive = true,
            };
            var optDef = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
            optDef.PossibleOptions.Add(luckType);
            swordDef.PossibleItemOptions.Add(optDef);
            world.Configuration.Items.Add(swordDef);

            var seedJson = $$$"""
            {
              "{{{MultiVaultPlugIn.SectionKey}}}": {
                "stateExtra": "keep-state",
                "accounts": {
                  "mvuser": {
                    "activePage": 0,
                    "purchasedExtraVaults": 1,
                    "accountExtra": "keep-account",
                    "pages": {
                      "1": [
                        {
                          "itemSlot": 4,
                          "group": 0,
                          "number": 5,
                          "level": 9,
                          "durability": 27,
                          "hasSkill": true,
                          "socketCount": 0,
                          "isBound": false,
                          "options": [
                            {
                              "optionTypeId": "{{{ItemOptionTypes.Luck.Id}}}",
                              "number": 0,
                              "level": 1,
                              "index": 0
                            }
                          ]
                        }
                      ],
                      "2": [
                        {
                          "itemSlot": 0,
                          "group": 0,
                          "number": 5,
                          "level": 3,
                          "durability": 20,
                          "hasSkill": false,
                          "socketCount": 0,
                          "isBound": false,
                          "itemExtra": "keep-item",
                          "options": [
                            {
                              "optionTypeId": "{{{ItemOptionTypes.Luck.Id}}}",
                              "number": 0,
                              "level": 1,
                              "index": 0,
                              "optionExtra": "keep-option"
                            }
                          ]
                        }
                      ]
                    }
                  }
                }
              }
            }
            """;
            await File.WriteAllTextAsync(statePath, seedJson).ConfigureAwait(false);

            var cfg = new MultiVaultConfiguration { Enabled = true, FileName = statePath, DefaultVaultCount = 2, MaxVaultsPerAccount = 5, PurchaseExtraVaultCost = 0 };
            var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = new HnmoStateStore() };
            world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

            var (player, _) = await world.EnterAsync().ConfigureAwait(false);
            try
            {
                player.Account!.LoginName = "mvuser";
                player.OpenVault();

                // Switch 0 -> 1 -> 0 using initial instance, then reload and switch 0 -> 1 -> 0 again.
                await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);
                await plugIn.HandleCommandAsync(player, "1").ConfigureAwait(false);

                var reloaded = new MultiVaultPlugIn { Configuration = cfg, StateStore = new HnmoStateStore() };
                await reloaded.HandleCommandAsync(player, "2").ConfigureAwait(false);
                var restored = player.Account.Vault!.Items.Single();
                Assert.Multiple(() =>
                {
                    Assert.That(restored.ItemSlot, Is.EqualTo((byte)4));
                    Assert.That(restored.Level, Is.EqualTo((byte)9));
                    Assert.That(restored.ItemOptions, Has.Count.EqualTo(1));
                });

                await reloaded.HandleCommandAsync(player, "1").ConfigureAwait(false);
                var finalJson = JsonNode.Parse(await File.ReadAllTextAsync(statePath).ConfigureAwait(false))!.AsObject();
                var section = finalJson[MultiVaultPlugIn.SectionKey]!.AsObject();
                var account = section["accounts"]!["mvuser"]!.AsObject();
                var storedItems = account["pages"]!["1"]!.AsArray();
                var storedPage2Item = account["pages"]!["2"]![0]!.AsObject();
                var storedPage2Option = storedPage2Item["options"]![0]!.AsObject();

                Assert.Multiple(() =>
                {
                    Assert.That(storedItems.Count, Is.EqualTo(1));
                    Assert.That(section["stateExtra"]?.GetValue<string>(), Is.EqualTo("keep-state"));
                    Assert.That(account["accountExtra"]?.GetValue<string>(), Is.EqualTo("keep-account"));
                    Assert.That(storedPage2Item["itemExtra"]?.GetValue<string>(), Is.EqualTo("keep-item"));
                    Assert.That(storedPage2Option["optionExtra"]?.GetValue<string>(), Is.EqualTo("keep-option"));
                });
            }
            finally
            {
                await player.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    /// <summary>Endgame state store save/load/re-save cycles across all four systems preserve unknown JSON fields with zero duplicate entries.</summary>
    [Test]
    public void EndgameStateStoreSaveLoadResavePreservesUnknownFieldsWithZeroDuplicates()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-b19-endgame-");
        try
        {
            var filePath = Path.Combine(tempDir.FullName, "endgame-state.json");
            const string Seed = """
            {
              "endgame.runes": { "schemaVersion": 1, "docExtra": "r-doc", "characters": { "c1": { "unlockedRuneIds": ["r1"], "equippedBySlot": { "main": "r1" }, "charExtra": "r-char" } } },
              "endgame.talents": { "schemaVersion": 1, "docExtra": "t-doc", "characters": { "c1": { "availablePoints": 3, "allocatedRanks": { "t1": 2 }, "charExtra": "t-char" } } },
              "endgame.crowns": { "schemaVersion": 1, "docExtra": "c-doc", "characters": { "c1": { "unlockedCrownIds": ["cr1"], "equippedCrownId": "cr1", "charExtra": "c-char" } } },
              "endgame.rebirth": { "schemaVersion": 1, "docExtra": "b-doc", "characters": { "c1": { "rebirthCount": 2, "charExtra": "b-char" } } }
            }
            """;
            File.WriteAllText(filePath, Seed);

            // Re-save twice across fresh store instances.
            for (var i = 0; i < 2; i++)
            {
                var store = new HnmoEndgameStateStore(new HnmoStateStore(), filePath);
                store.Update<RuneStateDocument>(EndgameSystem.Runes, doc => doc);
                store.Update<TalentStateDocument>(EndgameSystem.Talents, doc => doc);
                store.Update<CrownStateDocument>(EndgameSystem.Crowns, doc => doc);
                store.Update<RebirthStateDocument>(EndgameSystem.Rebirth, doc => doc);
            }

            var verify = new HnmoEndgameStateStore(new HnmoStateStore(), filePath);
            var runes = verify.Load<RuneStateDocument>(EndgameSystem.Runes);
            var talents = verify.Load<TalentStateDocument>(EndgameSystem.Talents);
            var crowns = verify.Load<CrownStateDocument>(EndgameSystem.Crowns);
            var rebirth = verify.Load<RebirthStateDocument>(EndgameSystem.Rebirth);

            Assert.Multiple(() =>
            {
                Assert.That(runes.ExtensionData?["docExtra"].GetString(), Is.EqualTo("r-doc"));
                Assert.That(runes.Characters["c1"].UnlockedRuneIds, Is.EqualTo(new[] { "r1" }));
                Assert.That(runes.Characters["c1"].ExtensionData?["charExtra"].GetString(), Is.EqualTo("r-char"));

                Assert.That(talents.ExtensionData?["docExtra"].GetString(), Is.EqualTo("t-doc"));
                Assert.That(talents.Characters["c1"].AllocatedRanks["t1"], Is.EqualTo(2));
                Assert.That(talents.Characters["c1"].ExtensionData?["charExtra"].GetString(), Is.EqualTo("t-char"));

                Assert.That(crowns.ExtensionData?["docExtra"].GetString(), Is.EqualTo("c-doc"));
                Assert.That(crowns.Characters["c1"].UnlockedCrownIds, Is.EqualTo(new[] { "cr1" }));
                Assert.That(crowns.Characters["c1"].ExtensionData?["charExtra"].GetString(), Is.EqualTo("c-char"));

                Assert.That(rebirth.ExtensionData?["docExtra"].GetString(), Is.EqualTo("b-doc"));
                Assert.That(rebirth.Characters["c1"].RebirthCount, Is.EqualTo(2));
                Assert.That(rebirth.Characters["c1"].ExtensionData?["charExtra"].GetString(), Is.EqualTo("b-char"));
            });
        }
        finally
        {
            tempDir.Delete(true);
        }
    }
}
