// <copyright file="AiGmAssistantTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.AiGm;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Resets;
using HNMO.Interfaces;
using HNMO.Persistence.BasicModel;
using NUnit.Framework;
using BasicCashShopConfiguration = HNMO.Persistence.BasicModel.CashShopConfiguration;
using BasicCashShopPackage = HNMO.Persistence.BasicModel.CashShopPackage;
using BasicDropItemGroup = HNMO.Persistence.BasicModel.DropItemGroup;
using BasicGameConfiguration = HNMO.Persistence.BasicModel.GameConfiguration;
using BasicGameMapDefinition = HNMO.Persistence.BasicModel.GameMapDefinition;
using BasicItem = HNMO.Persistence.BasicModel.Item;
using BasicItemDefinition = HNMO.Persistence.BasicModel.ItemDefinition;
using BasicItemStorage = HNMO.Persistence.BasicModel.ItemStorage;
using BasicMonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using BasicMonsterSpawnArea = HNMO.Persistence.BasicModel.MonsterSpawnArea;
using BasicPlugInConfiguration = HNMO.Persistence.BasicModel.PlugInConfiguration;

/// <summary>
/// Unit tests for Wave 3 AI GM Assistant: fail-closed policy, live-config fact extractor,
/// EN/VI Q&amp;A resolver, and optional advisory-only Hub Pro LLM hook.
/// </summary>
[TestFixture]
public class AiGmAssistantTests
{
    /// <summary>Resets <see cref="HNMO.GameLogic.HostFeatureSource"/> before each test.</summary>
    [SetUp]
    public void SetUp() => HNMO.GameLogic.HostFeatureSource.Use(null);

    /// <summary>Resets <see cref="HNMO.GameLogic.HostFeatureSource"/> after each test.</summary>
    [TearDown]
    public void TearDown() => HNMO.GameLogic.HostFeatureSource.Use(null);

    /// <summary>
    /// Verifies that the policy is fail-closed and defaults to OFF (<see langword="false"/>).
    /// </summary>
    [Test]
    public void PolicyIsFailClosedAndDefaultsToOff()
    {
        var defaultPolicy = AiGmAssistantPolicy.Default;

        Assert.That(defaultPolicy.SwitchId, Is.EqualTo(HNMO.Integrity.HostFeatureKeys.Assistant));
        Assert.That(defaultPolicy.DefaultSwitchState, Is.EqualTo("off"));
        Assert.That(defaultPolicy.HubEnabled, Is.False);
        Assert.That(defaultPolicy.ClassicDefaultEnabled, Is.False);
        Assert.That(defaultPolicy.HostEnabled, Is.False);
        Assert.That(defaultPolicy.EffectiveEnabled, Is.False);

        Assert.That(AiGmAssistantPolicy.Create(hubEnabled: true, hostEnabled: false).EffectiveEnabled, Is.False);
        Assert.That(AiGmAssistantPolicy.Create(hubEnabled: false, hostEnabled: true).EffectiveEnabled, Is.False);
        Assert.That(AiGmAssistantPolicy.Create(hubEnabled: true, hostEnabled: true).EffectiveEnabled, Is.True);
    }

    /// <summary>
    /// Verifies that when disabled, the Q&amp;A resolver returns a clean disabled result
    /// without leaking config numbers or calling the advisory hook.
    /// </summary>
    [Test]
    public async Task DisabledResolverDoesNotLeakFactsOrCallAdvisoryHook()
    {
        var snapshot = LiveConfigFactExtractor.Extract(CreateRealisticGameConfiguration());
        var hook = new StubAdvisoryHook((_, _) => Task.FromResult<AiGmAdvisoryResponse?>(new AiGmAdvisoryResponse("Should not be called", true)));
        var resolver = new AiGmQaResolver(AiGmAssistantPolicy.Default, hook);

        var enResult = await resolver.ResolveAsync("What is the exp rate?", snapshot, AiGmLanguage.English);
        var viResult = await resolver.ResolveAsync("Tỉ lệ exp bao nhiêu?", snapshot, AiGmLanguage.Vietnamese);

        Assert.That(enResult.IsEnabled, Is.False);
        Assert.That(enResult.Topic, Is.EqualTo(AiGmTopic.Disabled));
        Assert.That(enResult.Answer, Does.Not.Contain("150"));
        Assert.That(enResult.UsedProLlm, Is.False);

        Assert.That(viResult.IsEnabled, Is.False);
        Assert.That(viResult.Topic, Is.EqualTo(AiGmTopic.Disabled));
        Assert.That(viResult.Answer, Does.Not.Contain("150"));
        Assert.That(hook.CallCount, Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies live-config fact extraction across EXP, Reset, Drop/Jewels, Cash Shop, and Merchant/Elf Skill Orbs.
    /// </summary>
    [Test]
    public void ExtractorReadsAllFiveCategoriesFromLiveGameConfiguration()
    {
        var config = CreateRealisticGameConfiguration();

        var snapshot = LiveConfigFactExtractor.Extract(config);

        Assert.That(snapshot.ExperienceRate, Is.EqualTo(150f));
        Assert.That(snapshot.MasterExperienceRate, Is.EqualTo(75f));
        Assert.That(snapshot.MaximumLevel, Is.EqualTo(400));
        Assert.That(snapshot.MaximumMasterLevel, Is.EqualTo(200));

        Assert.That(snapshot.Reset, Is.Not.Null);
        Assert.That(snapshot.Reset!.IsEnabled, Is.True);
        Assert.That(snapshot.Reset.RequiredLevel, Is.EqualTo(380));
        Assert.That(snapshot.Reset.RequiredZen, Is.EqualTo(5_000_000));
        Assert.That(snapshot.Reset.MultiplyZenByResetCount, Is.True);
        Assert.That(snapshot.Reset.PointsPerReset, Is.EqualTo(1200));
        Assert.That(snapshot.Reset.ClearStats, Is.True);

        Assert.That(snapshot.DropAndJewels, Is.Not.Null);
        Assert.That(snapshot.DropAndJewels!.BaseItemDropChance, Is.EqualTo(0.35).Within(0.0001));
        Assert.That(snapshot.DropAndJewels.JewelDropChance, Is.EqualTo(0.05).Within(0.0001));
        Assert.That(snapshot.DropAndJewels.RateTuningEnabled, Is.True);
        Assert.That(snapshot.DropAndJewels.SoulSuccessRatePercent, Is.EqualTo(65));
        Assert.That(snapshot.DropAndJewels.SoulLuckBonusPercent, Is.EqualTo(20));
        Assert.That(snapshot.DropAndJewels.LifeSuccessRatePercent, Is.EqualTo(60));
        Assert.That(snapshot.DropAndJewels.MaxLifeOptionLevel, Is.EqualTo(7));

        Assert.That(snapshot.CashShop.IsEnabled, Is.True);
        Assert.That(snapshot.CashShop.PackageCount, Is.EqualTo(2));
        Assert.That(snapshot.CashShop.CurrencyNames, Is.EquivalentTo(new[] { "Goblin Points", "W Coin (C)" }));

        Assert.That(snapshot.Merchants, Has.Count.EqualTo(2));
        var noriaMerchant = snapshot.Merchants.Single(m => m.NpcNameEn == "Elf Lala");
        Assert.That(noriaMerchant.MapNameEn, Is.EqualTo("Noria"));
        Assert.That(noriaMerchant.X, Is.EqualTo(173));
        Assert.That(noriaMerchant.Y, Is.EqualTo(125));
        Assert.That(noriaMerchant.ElfSkillOrbs, Has.Count.EqualTo(1));
        Assert.That(noriaMerchant.ElfSkillOrbs[0].Group, Is.EqualTo(12));
        Assert.That(noriaMerchant.ElfSkillOrbs[0].NameEn, Is.EqualTo("Orb of Ice Arrow"));
    }

    /// <summary>
    /// Verifies that Cash Shop disabled state is accurately extracted when <c>CashShopConfiguration</c> is null.
    /// </summary>
    [Test]
    public async Task ResolverReportsDisabledCashShopAccurately()
    {
        var config = CreateRealisticGameConfiguration();
        config.CashShopConfiguration = null;
        var snapshot = LiveConfigFactExtractor.Extract(config);
        var resolver = new AiGmQaResolver(AiGmAssistantPolicy.Create(hubEnabled: true, hostEnabled: true));

        var en = await resolver.ResolveAsync("Is Cash Shop open?", snapshot, AiGmLanguage.English);
        var vi = await resolver.ResolveAsync("Cash Shop có mở không?", snapshot, AiGmLanguage.Vietnamese);

        Assert.That(snapshot.CashShop.IsEnabled, Is.False);
        Assert.That(en.Topic, Is.EqualTo(AiGmTopic.CashShop));
        Assert.That(en.Answer, Does.Contain("disabled"));
        Assert.That(vi.Topic, Is.EqualTo(AiGmTopic.CashShop));
        Assert.That(vi.Answer, Does.Contain("tắt"));
    }

    /// <summary>
    /// Verifies accurate EN &amp; VI Q&amp;A resolution across all 5 live-config categories.
    /// </summary>
    [Test]
    public async Task ResolverAnswersAllFiveCategoriesInEnglishAndVietnamese()
    {
        var snapshot = LiveConfigFactExtractor.Extract(CreateRealisticGameConfiguration());
        var resolver = new AiGmQaResolver(AiGmAssistantPolicy.Create(hubEnabled: true, hostEnabled: true));

        // 1. Exp Rate
        var expEn = await resolver.ResolveAsync("What is the exp rate?", snapshot);
        var expVi = await resolver.ResolveAsync("Tỉ lệ kinh nghiệm là bao nhiêu?", snapshot);
        Assert.That(expEn.Topic, Is.EqualTo(AiGmTopic.ExpRate));
        Assert.That(expEn.Answer, Does.Contain("150x").And.Contain("75x"));
        Assert.That(expVi.Topic, Is.EqualTo(AiGmTopic.ExpRate));
        Assert.That(expVi.Language, Is.EqualTo(AiGmLanguage.Vietnamese));
        Assert.That(expVi.Answer, Does.Contain("150x").And.Contain("75x"));

        // 2. Reset
        var resetEn = await resolver.ResolveAsync("What is the reset level and zen cost?", snapshot);
        var resetVi = await resolver.ResolveAsync("Cấp reset và phí zen là bao nhiêu?", snapshot);
        Assert.That(resetEn.Topic, Is.EqualTo(AiGmTopic.Reset));
        Assert.That(resetEn.Answer, Does.Contain("380").And.Contain("5,000,000").And.Contain("1,200"));
        Assert.That(resetVi.Topic, Is.EqualTo(AiGmTopic.Reset));
        Assert.That(resetVi.Answer, Does.Contain("380").And.Contain("1.200"));

        // 3. Drop & Jewels
        var dropEn = await resolver.ResolveAsync("What are the drop and soul jewel rates?", snapshot);
        var dropVi = await resolver.ResolveAsync("Tỉ lệ rơi đồ và ngọc tâm linh thế nào?", snapshot);
        Assert.That(dropEn.Topic, Is.EqualTo(AiGmTopic.DropAndJewels));
        Assert.That(dropEn.Answer, Does.Contain("35%").And.Contain("65%").And.Contain("60%"));
        Assert.That(dropVi.Topic, Is.EqualTo(AiGmTopic.DropAndJewels));
        Assert.That(dropVi.Answer, Does.Contain("35%").And.Contain("65%").And.Contain("60%"));

        // 4. Cash Shop
        var cashEn = await resolver.ResolveAsync("What currencies does Cash Shop use?", snapshot);
        var cashVi = await resolver.ResolveAsync("Cửa hàng Cash Shop dùng tiền tệ gì?", snapshot);
        Assert.That(cashEn.Topic, Is.EqualTo(AiGmTopic.CashShop));
        Assert.That(cashEn.Answer, Does.Contain("W Coin (C)").And.Contain("Goblin Points"));
        Assert.That(cashVi.Topic, Is.EqualTo(AiGmTopic.CashShop));
        Assert.That(cashVi.Answer, Does.Contain("W Coin (C)").And.Contain("Goblin Points"));

        // 5. Elf Skill Orbs (Group 12) & Merchant locations
        var orbEn = await resolver.ResolveAsync("Where can I buy Elf skill orbs?", snapshot);
        var orbVi = await resolver.ResolveAsync("Mua ngọc skill tiên nữ nhóm 12 ở đâu?", snapshot);
        Assert.That(orbEn.Topic, Is.EqualTo(AiGmTopic.ElfSkillOrbsAndMerchants));
        Assert.That(orbEn.Answer, Does.Contain("Elf Lala").And.Contain("Noria").And.Contain("173, 125").And.Contain("Orb of Ice Arrow"));
        Assert.That(orbEn.Answer, Does.Not.Contain("Potion Girl"));
        Assert.That(orbVi.Topic, Is.EqualTo(AiGmTopic.ElfSkillOrbsAndMerchants));
        Assert.That(orbVi.Answer, Does.Contain("Elf Lala").And.Contain("Noria").And.Contain("173, 125"));
    }

    /// <summary>
    /// Verifies that unknown questions return a graceful fallback and never fabricate numbers.
    /// </summary>
    [Test]
    public async Task UnknownQuestionReturnsGracefulFallbackWithoutHallucinations()
    {
        var snapshot = LiveConfigFactExtractor.Extract(CreateRealisticGameConfiguration());
        var resolver = new AiGmQaResolver(AiGmAssistantPolicy.Create(hubEnabled: true, hostEnabled: true));

        var en = await resolver.ResolveAsync("When is the next Castle Siege?", snapshot, AiGmLanguage.English);
        var vi = await resolver.ResolveAsync("Khi nào có sự kiện Công Thành Chiến?", snapshot, AiGmLanguage.Vietnamese);

        Assert.That(en.Topic, Is.EqualTo(AiGmTopic.Unknown));
        Assert.That(en.Answer, Does.Contain("contact the server host or admin"));
        Assert.That(en.UsedProLlm, Is.False);

        Assert.That(vi.Topic, Is.EqualTo(AiGmTopic.Unknown));
        Assert.That(vi.Answer, Does.Contain("liên hệ chủ phòng (host) hoặc admin"));
        Assert.That(vi.UsedProLlm, Is.False);
    }

    /// <summary>
    /// Verifies optional <see cref="IHubProLlmAdvisoryHook"/> behavior:
    /// present (advisory-only), absent, and throwing (graceful fallback).
    /// </summary>
    [Test]
    public async Task AdvisoryHookEnrichesWhenSuccessfulAndFallsBackGracefullyOnFailure()
    {
        var snapshot = LiveConfigFactExtractor.Extract(CreateRealisticGameConfiguration());
        var policy = AiGmAssistantPolicy.Create(hubEnabled: true, hostEnabled: true);

        // Present & returning advisory phrasing
        var workingHook = new StubAdvisoryHook((req, _) =>
            Task.FromResult<AiGmAdvisoryResponse?>(new AiGmAdvisoryResponse(
                $"[Advisory] {req.BuiltInAnswer}",
                UsedProLlm: true)));
        var resolverWithHook = new AiGmQaResolver(policy, workingHook);
        var advised = await resolverWithHook.ResolveAsync("What is the exp rate?", snapshot);

        Assert.That(advised.UsedProLlm, Is.True);
        Assert.That(advised.IsAdvisory, Is.True);
        Assert.That(advised.Answer, Does.StartWith("[Advisory] "));
        Assert.That(advised.GroundedFactAnswer, Does.Contain("150x"));
        Assert.That(workingHook.CallCount, Is.EqualTo(1));

        // Throwing hook -> graceful fallback to built-in FAQ resolver
        var throwingHook = new StubAdvisoryHook((_, _) => throw new InvalidOperationException("Hub Pro LLM unavailable"));
        var resolverWithThrowingHook = new AiGmQaResolver(policy, throwingHook);
        var fallback = await resolverWithThrowingHook.ResolveAsync("What is the exp rate?", snapshot);

        Assert.That(fallback.UsedProLlm, Is.False);
        Assert.That(fallback.IsAdvisory, Is.False);
        Assert.That(fallback.Answer, Is.EqualTo(fallback.GroundedFactAnswer));
        Assert.That(fallback.Answer, Does.Contain("150x"));
        Assert.That(throwingHook.CallCount, Is.EqualTo(1));
    }

    private static BasicGameConfiguration CreateRealisticGameConfiguration()
    {
        var config = new BasicGameConfiguration
        {
            ExperienceRate = 150f,
            MasterExperienceRate = 75f,
            MaximumLevel = 400,
            MaximumMasterLevel = 200,
        };

        config.DropItemGroups.Add(new BasicDropItemGroup
        {
            ItemType = SpecialItemType.RandomItem,
            Chance = 0.35,
        });
        config.DropItemGroups.Add(new BasicDropItemGroup
        {
            ItemType = SpecialItemType.Jewel,
            Chance = 0.05,
        });

        config.PlugInConfigurations.Add(new BasicPlugInConfiguration
        {
            TypeId = typeof(ResetFeaturePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new ResetConfiguration
            {
                RequiredLevel = 380,
                LevelAfterReset = 1,
                RequiredMoney = 5_000_000,
                MultiplyRequiredMoneyByResetCount = true,
                PointsPerReset = 1200,
                MultiplyPointsByResetCount = false,
                ResetStats = true,
            }),
        });

        config.PlugInConfigurations.Add(new BasicPlugInConfiguration
        {
            TypeId = typeof(RateTuningPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new RateTuningConfiguration
            {
                Enabled = true,
                OverrideSoulRates = true,
                SoulSuccessRatePercent = 65,
                SoulLuckBonusPercent = 20,
                OverrideLifeRate = true,
                LifeSuccessRatePercent = 60,
                MaxLifeOptionLevel = 7,
                ZenDropMultiplierPercent = 120,
            }),
        });

        var cashShop = new BasicCashShopConfiguration();
        cashShop.Packages.Add(new BasicCashShopPackage
        {
            PackageSequence = 1,
            CoinType = CashShopCoinType.WCoinC,
            IsForSale = true,
            Price = 500,
        });
        cashShop.Packages.Add(new BasicCashShopPackage
        {
            PackageSequence = 2,
            CoinType = CashShopCoinType.GoblinPoints,
            IsForSale = true,
            Price = 200,
        });
        config.CashShopConfiguration = cashShop;

        var orbDef = new BasicItemDefinition
        {
            Group = 12,
            Number = 17,
            Name = new LocalizedString("Orb of Ice Arrow"),
            IsActive = true,
        };
        var potionDef = new BasicItemDefinition
        {
            Group = 14,
            Number = 0,
            Name = new LocalizedString("Apple"),
            IsActive = true,
        };

        var elfLalaStore = new BasicItemStorage();
        elfLalaStore.Items.Add(new BasicItem { Definition = orbDef, Level = 0, ItemSlot = 0 });

        var potionGirlStore = new BasicItemStorage();
        potionGirlStore.Items.Add(new BasicItem { Definition = potionDef, Level = 0, ItemSlot = 0 });

        var elfLala = new BasicMonsterDefinition
        {
            Number = 240,
            Designation = new LocalizedString("Elf Lala"),
            ObjectKind = NpcObjectKind.PassiveNpc,
            NpcWindow = NpcWindow.Merchant,
            IsActive = true,
            MerchantStore = elfLalaStore,
        };
        var potionGirl = new BasicMonsterDefinition
        {
            Number = 253,
            Designation = new LocalizedString("Potion Girl"),
            ObjectKind = NpcObjectKind.PassiveNpc,
            NpcWindow = NpcWindow.Merchant,
            IsActive = true,
            MerchantStore = potionGirlStore,
        };

        var noria = new BasicGameMapDefinition
        {
            Number = 3,
            Name = new LocalizedString("Noria"),
            IsActive = true,
        };
        noria.MonsterSpawns.Add(new BasicMonsterSpawnArea
        {
            MonsterDefinition = elfLala,
            GameMap = noria,
            X1 = 173,
            Y1 = 125,
            X2 = 173,
            Y2 = 125,
            Quantity = 1,
            SpawnTrigger = SpawnTrigger.Automatic,
        });

        var lorencia = new BasicGameMapDefinition
        {
            Number = 0,
            Name = new LocalizedString("Lorencia"),
            IsActive = true,
        };
        lorencia.MonsterSpawns.Add(new BasicMonsterSpawnArea
        {
            MonsterDefinition = potionGirl,
            GameMap = lorencia,
            X1 = 118,
            Y1 = 113,
            X2 = 118,
            Y2 = 113,
            Quantity = 1,
            SpawnTrigger = SpawnTrigger.Automatic,
        });

        config.Maps.Add(noria);
        config.Maps.Add(lorencia);

        return config;
    }

    private sealed class StubAdvisoryHook(Func<AiGmAdvisoryRequest, CancellationToken, Task<AiGmAdvisoryResponse?>> handler)
        : IHubProLlmAdvisoryHook
    {
        public int CallCount { get; private set; }

        public Task<AiGmAdvisoryResponse?> TryRefineAsync(AiGmAdvisoryRequest request, CancellationToken cancellationToken = default)
        {
            this.CallCount++;
            return handler(request, cancellationToken);
        }
    }
}
