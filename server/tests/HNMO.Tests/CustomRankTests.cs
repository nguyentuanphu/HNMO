// <copyright file="CustomRankTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.PlugIns;

/// <summary>
/// Unit tests for <see cref="CustomRankEngine"/> and <see cref="CustomRankStore"/>.
/// </summary>
[TestFixture]
public class CustomRankTests
{
    /// <summary>Verifies tier qualification across level, master level, resets, VIP, missions, and special keys.</summary>
    [Test]
    public void EvaluatesTiersByLevelResetsVipAndAchievements()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"custom-ranks-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = CustomRankStore.Open(tempFile);
            var config = new CustomRankConfiguration
            {
                Enabled = true,
                FileName = tempFile,
                Tiers =
                [
                    new() { Id = "novice", Priority = 10, TitleEn = "[Explorer]", TitleVi = "[Tân Thủ]", MinLevel = 150 },
                    new() { Id = "vip", Priority = 40, TitleEn = "[VIP]", TitleVi = "[VIP]", MinVipLevel = 1 },
                    new() { Id = "legend", Priority = 50, TitleEn = "[Legend]", TitleVi = "[Huyền Thoại]", MinResets = 10, MinMissionsClaimed = 5 },
                    new() { Id = "siege", Priority = 90, TitleEn = "[Siege Lord]", TitleVi = "[Chủ Thành]", RequiredAchievementKey = "castle_winner" },
                ],
            };

            var engine = new CustomRankEngine(config, store);
            var hero = new CustomRankSubject("HeroOne", Level: 400, MasterLevel: 50, Resets: 12, VipLevel: 1, MissionsClaimed: 8);

            var unlocked = engine.GetUnlockedTiers(hero);
            Assert.That(unlocked.Select(t => t.Id).ToArray(), Is.EqualTo(new[] { "legend", "vip", "novice" }));
            Assert.That(engine.ResolveActiveTier(hero)?.Id, Is.EqualTo("legend"));

            store.GrantAchievement("HeroOne", "castle_winner");
            Assert.That(engine.ResolveActiveTier(hero)?.Id, Is.EqualTo("siege"));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>Verifies DeleteCharacterAction removes custom rank grants/selection when CustomRanksPlugIn is both active and inactive.</summary>
    [Test]
    public async Task DeleteCharacterAction_ClearsCustomRanks_WhenActiveAndInactiveAsync()
    {
        var stateFile = Path.Combine(Path.GetTempPath(), $"custom-ranks-delete-{Guid.NewGuid():N}.json");
        try
        {
            var cfgObj = new CustomRankConfiguration { Enabled = true, FileName = stateFile };
            var plugInCfg = new PlugInConfiguration
            {
                TypeId = typeof(CustomRanksPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(cfgObj),
            };

            var ctx = GameContextTestHelper.CreateGameContext([plugInCfg]);
            var plugIn = CustomRanksPlugIn.Get(ctx);
            Assert.That(plugIn, Is.Not.Null);

            CharacterClass knight;
            using (var setupCtx = ctx.PersistenceContextProvider.CreateNewConfigurationContext())
            {
                knight = setupCtx.CreateNew<CharacterClass>();
                knight.Number = 4;
                knight.Name = "Dark Knight";
                knight.IsActive = true;
                ctx.Configuration.CharacterClasses.Add(knight);
                await setupCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var owner = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
            var account = owner.PersistenceContext.CreateNew<Account>();
            account.LoginName = "cr_delete_acc";
            account.SecurityCode = "1234";

            var doomed = owner.PersistenceContext.CreateNew<Character>();
            doomed.Name = "ReusedHero";
            doomed.CharacterClass = knight;
            var sibling = owner.PersistenceContext.CreateNew<Character>();
            sibling.Name = "SiblingHero";
            sibling.CharacterClass = knight;
            account.Characters.Add(doomed);
            account.Characters.Add(sibling);
            await owner.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

            var store = CustomRankStore.Open(stateFile);
            Assert.That(store.GrantAchievement("ReusedHero", "castle_winner"), Is.True);
            store.SetSelection("ReusedHero", "castle_winner");
            Assert.That(store.GrantAchievement("SiblingHero", "vip_badge"), Is.True);

            owner.Account = account;
            await owner.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await new HNMO.GameLogic.PlayerActions.Character.DeleteCharacterAction().DeleteCharacterAsync(owner, "ReusedHero", "1234").ConfigureAwait(false);

            Assert.That(account.Characters.Any(c => c.Name == "ReusedHero"), Is.False);
            Assert.That(store.GetCharacter("ReusedHero"), Is.Null, "ICharacterDeletedPlugIn must clear deleted character's titles");
            Assert.That(store.GetCharacter("SiblingHero")?.AchievementKeys, Is.EqualTo(new[] { "vip_badge" }));

            // Also verify deletion while CustomRanksPlugIn is inactive clears stored titles.
            var inactiveCfg = new PlugInConfiguration
            {
                TypeId = typeof(CustomRanksPlugIn).GUID,
                IsActive = false,
                CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(cfgObj),
            };
            var inactiveCtx = GameContextTestHelper.CreateGameContext([inactiveCfg]);
            Assert.That(CustomRanksPlugIn.Get(inactiveCtx), Is.Null);
            var inactiveOwner = await PlayerTestHelper.CreatePlayerAsync(inactiveCtx).ConfigureAwait(false);
            var inactiveAcc = inactiveOwner.PersistenceContext.CreateNew<Account>();
            inactiveAcc.LoginName = "cr_delete_inactive_acc";
            inactiveAcc.SecurityCode = "1234";
            var siblingInInactive = inactiveOwner.PersistenceContext.CreateNew<Character>();
            siblingInInactive.Name = "SiblingHero";
            inactiveAcc.Characters.Add(siblingInInactive);
            await inactiveOwner.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
            inactiveOwner.Account = inactiveAcc;
            await inactiveOwner.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await new HNMO.GameLogic.PlayerActions.Character.DeleteCharacterAction().DeleteCharacterAsync(inactiveOwner, "SiblingHero", "1234").ConfigureAwait(false);

            Assert.That(store.GetCharacter("SiblingHero"), Is.Null, "ForgetDeletedCharacterWhenInactive must clear deleted character's titles");
        }
        finally
        {
            foreach (var f in new[] { stateFile, stateFile + ".bak" })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }
    }

    /// <summary>Verifies separate season state files (e.g. Season 6.3 vs Season 9) isolate titles even for identical character names.</summary>
    [Test]
    public void SeparateSeasonStateFiles_IsolateTitlesForSameCharacterName()
    {
        var s6File = Path.Combine(Path.GetTempPath(), $"custom-ranks-s6-{Guid.NewGuid():N}.json");
        var s9File = Path.Combine(Path.GetTempPath(), $"custom-ranks-s9-{Guid.NewGuid():N}.json");
        try
        {
            var s6Store = CustomRankStore.Open(s6File);
            var s9Store = CustomRankStore.Open(s9File);

            Assert.That(s6Store.GrantAchievement("Hero", "s6_champion"), Is.True);
            Assert.That(s6Store.GetCharacter("Hero")?.AchievementKeys, Is.EqualTo(new[] { "s6_champion" }));
            Assert.That(s9Store.GetCharacter("Hero"), Is.Null);

            Assert.That(s9Store.GrantAchievement("Hero", "s9_champion"), Is.True);
            Assert.That(s9Store.GetCharacter("Hero")?.AchievementKeys, Is.EqualTo(new[] { "s9_champion" }));
            Assert.That(s6Store.GetCharacter("Hero")?.AchievementKeys, Is.EqualTo(new[] { "s6_champion" }));
        }
        finally
        {
            foreach (var f in new[] { s6File, s9File })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }
    }

    /// <summary>Verifies the shared F5 49 JSON payload exposes grantedIds, activeTitleId, and activeBadgeId identically for web and installed clients.</summary>
    [Test]
    public void BuildSharedPayloadJsonExposesGrantedAndActiveFieldsAndClearsOnRevoke()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"custom-ranks-payload-{Guid.NewGuid():N}.json");
        try
        {
            var store = CustomRankStore.Open(tempFile);
            var config = new CustomRankConfiguration
            {
                Enabled = true,
                FileName = tempFile,
                Tiers =
                [
                    new() { Id = "siege", Priority = 90, TitleEn = "[Siege Lord]", TitleVi = "[Chủ Thành]", RequiredAchievementKey = "castle_winner" },
                ],
            };
            var engine = new CustomRankEngine(config, store);
            var hero = new CustomRankSubject("HeroThree", Level: 10, MasterLevel: 0, Resets: 0, VipLevel: 0, MissionsClaimed: 0);

            Assert.That(store.GrantAchievement("HeroThree", "castle_winner"), Is.True);
            Assert.That(engine.TrySelectRank(hero, "siege", out _, out _), Is.True);

            using (var doc = System.Text.Json.JsonDocument.Parse(CustomRanksPlugIn.BuildSharedPayloadJson(config, store, hero, [hero])))
            {
                var me = doc.RootElement.GetProperty("me");
                Assert.That(me.GetProperty("resolvedRankId").GetString(), Is.EqualTo("siege"));
                Assert.That(me.GetProperty("activeTitleId").GetString(), Is.EqualTo("siege"));
                Assert.That(me.GetProperty("activeBadgeId").GetString(), Is.EqualTo("siege"));
                var granted = me.GetProperty("grantedIds").EnumerateArray().Select(e => e.GetString()).ToArray();
                Assert.That(granted, Is.EqualTo(new[] { "castle_winner" }));
            }

            Assert.That(store.RevokeAchievement("HeroThree", "castle_winner"), Is.True);
            Assert.That(engine.TrySelectRank(hero, "siege", out _, out _), Is.False);

            using (var doc = System.Text.Json.JsonDocument.Parse(CustomRanksPlugIn.BuildSharedPayloadJson(config, store, hero, [hero])))
            {
                var me = doc.RootElement.GetProperty("me");
                Assert.That(me.GetProperty("resolvedRankId").GetString(), Is.EqualTo(string.Empty));
                Assert.That(me.GetProperty("activeTitleId").GetString(), Is.EqualTo(string.Empty));
                Assert.That(me.GetProperty("activeBadgeId").GetString(), Is.EqualTo(string.Empty));
                Assert.That(me.GetProperty("grantedIds").GetArrayLength(), Is.EqualTo(0));
            }
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>Verifies Studio pack titles: grant fills F5 49 from the pack, revoke clears it, and expiry hides it while keeping the stored grant.</summary>
    [Test]
    public void StudioPackTitles_GrantRevokeAndExpireCorrectly()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"custom-ranks-studio-{Guid.NewGuid():N}.json");
        try
        {
            var now = new DateTimeOffset(2027, 1, 3, 0, 0, 0, TimeSpan.Zero);
            var packStore = new CustomModulesPackStore();
            var field = typeof(CustomModulesPackStore).GetField("_packsByRealm", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var dict = (Dictionary<string, SignedCustomPackPayload>)field.GetValue(packStore)!;
            dict["s6"] = new SignedCustomPackPayload
            {
                RealmKey = "s6",
                ExpiresAtUtc = now.AddHours(1),
                Switches = new Dictionary<string, bool> { ["titles"] = true, ["ranks"] = true },
                TitlesConfig =
                [
                    new SignedTitleDefinition
                    {
                        Id = "studio_champ",
                        ColorHex = "#33ccff",
                        TitleText = new LocalizedLabel { En = "[Studio Champ]", Vi = "[Nhà Vô Địch Studio]" },
                    },
                ],
                RanksAndRingsConfig = new SignedRanksAndRingsSlice { Ranks = [new SignedPvmRankTier { TierIndex = 1 }] },
            };

            var store = CustomRankStore.Open(tempFile);
            var config = new CustomRankConfiguration
            {
                Enabled = true,
                FileName = tempFile,
                Tiers =
                [
                    new() { Id = "host_novice", Priority = 10, TitleEn = "[Novice]", TitleVi = "[Tân Thủ]", MinLevel = 1 },
                ],
            };
            var hero = new CustomRankSubject("StudioHero", Level: 10, MasterLevel: 0, Resets: 0, VipLevel: 0, MissionsClaimed: 0);

            // 1. Grant + choose on merged engine -> active slice fills titleEn, titleVi, colorHex, activeTitleId in F5 49
            Assert.That(store.GrantAchievement("StudioHero", "studio_champ"), Is.True);
            var activeSlice = CustomVisualsSliceBuilder.BuildSlice("s6", now, packStore);
            Assert.That(activeSlice.Enabled, Is.True);

            var mergedEngine = new CustomRankEngine(CustomRanksPlugIn.MergeWithStudioPack(config, activeSlice), store);
            Assert.That(mergedEngine.TrySelectRank(hero, "studio_champ", out _, out _), Is.True);

            using (var doc = System.Text.Json.JsonDocument.Parse(CustomRanksPlugIn.BuildSharedPayloadJson(config, store, hero, [hero], activeSlice)))
            {
                var me = doc.RootElement.GetProperty("me");
                Assert.That(me.GetProperty("activeTitleId").GetString(), Is.EqualTo("studio_champ"));
                Assert.That(me.GetProperty("titleEn").GetString(), Is.EqualTo("[Studio Champ]"));
                Assert.That(me.GetProperty("titleVi").GetString(), Is.EqualTo("[Nhà Vô Địch Studio]"));
                Assert.That(me.GetProperty("colorHex").GetString(), Is.EqualTo("#33ccff").IgnoreCase);
                Assert.That(me.GetProperty("grantedIds").EnumerateArray().Select(e => e.GetString()), Is.EquivalentTo(new[] { "studio_champ" }));
            }

            // 2. Expiry -> falls back to host's own rank while grant stays stored in AchievementKeys
            var expiredSlice = CustomVisualsSliceBuilder.BuildSlice("s6", now.AddHours(2), packStore);
            Assert.That(expiredSlice.Enabled, Is.False);

            using (var doc = System.Text.Json.JsonDocument.Parse(CustomRanksPlugIn.BuildSharedPayloadJson(config, store, hero, [hero], expiredSlice)))
            {
                var me = doc.RootElement.GetProperty("me");
                Assert.That(me.GetProperty("activeTitleId").GetString(), Is.EqualTo("host_novice"));
                Assert.That(me.GetProperty("titleEn").GetString(), Is.EqualTo("[Novice]"));
                Assert.That(me.GetProperty("titleVi").GetString(), Is.EqualTo("[Tân Thủ]"));
                Assert.That(me.GetProperty("grantedIds").EnumerateArray().Select(e => e.GetString()), Is.EquivalentTo(new[] { "studio_champ" }));
            }

            Assert.That(store.GetCharacter("StudioHero")!.AchievementKeys, Does.Contain("studio_champ"));

            // 3. Revoke -> grant removed from store and falls back to host's rank even with active pack
            Assert.That(store.RevokeAchievement("StudioHero", "studio_champ"), Is.True);
            using (var doc = System.Text.Json.JsonDocument.Parse(CustomRanksPlugIn.BuildSharedPayloadJson(config, store, hero, [hero], activeSlice)))
            {
                var me = doc.RootElement.GetProperty("me");
                Assert.That(me.GetProperty("activeTitleId").GetString(), Is.EqualTo("host_novice"));
                Assert.That(me.GetProperty("grantedIds").GetArrayLength(), Is.EqualTo(0));
            }
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>Verifies players can equip an unlocked title or reset to auto, while locked titles are rejected.</summary>
    [Test]
    public void TrySelectRankHonorsUnlockedTiersAndRejectsLockedOnes()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"custom-ranks-select-{Guid.NewGuid():N}.json");
        try
        {
            var store = CustomRankStore.Open(tempFile);
            var config = new CustomRankConfiguration
            {
                Enabled = true,
                FileName = tempFile,
            };
            var engine = new CustomRankEngine(config, store);
            var hero = new CustomRankSubject("HeroTwo", Level: 400, MasterLevel: 0, Resets: 2, VipLevel: 1, MissionsClaimed: 0);

            Assert.That(engine.ResolveActiveTier(hero)?.Id, Is.EqualTo("vip"));

            Assert.That(engine.TrySelectRank(hero, "novice", out var errEn, out var errVi), Is.True);
            Assert.That(errEn, Is.Empty);
            Assert.That(errVi, Is.Empty);
            Assert.That(engine.ResolveActiveTier(hero)?.Id, Is.EqualTo("novice"));

            Assert.That(engine.TrySelectRank(hero, "legend", out errEn, out errVi), Is.False);
            Assert.That(errEn, Does.Contain("locked"));
            Assert.That(errVi, Does.Contain("chưa được mở khóa"));

            Assert.That(engine.TrySelectRank(hero, "auto", out _, out _), Is.True);
            Assert.That(engine.ResolveActiveTier(hero)?.Id, Is.EqualTo("vip"));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
