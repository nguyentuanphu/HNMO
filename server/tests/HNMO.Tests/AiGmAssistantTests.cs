// <copyright file="AiGmAssistantTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.GameLogic.AiGm;
using NUnit.Framework;

/// <summary>
/// Unit tests for Wave 3 AI GM Assistant: fail-closed policy,
/// EN/VI Q&amp;A resolver, and optional advisory-only Hub Pro LLM hook.
/// </summary>
[TestFixture]
public class AiGmAssistantTests
{
    /// <summary>
    /// Verifies that the policy is fail-closed and defaults to OFF (<see langword="false"/>).
    /// </summary>
    [Test]
    public void PolicyIsFailClosedAndDefaultsToOff()
    {
        var defaultPolicy = AiGmAssistantPolicy.Default;

        Assert.That(defaultPolicy.SwitchId, Is.EqualTo("engagement:ai-gm-assistant"));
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
        var snapshot = CreateRealisticSnapshot();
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
    /// Verifies that Cash Shop disabled state is accurately reported when Cash Shop is off.
    /// </summary>
    [Test]
    public async Task ResolverReportsDisabledCashShopAccurately()
    {
        var snapshot = CreateRealisticSnapshot(cashShopEnabled: false);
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
        var snapshot = CreateRealisticSnapshot();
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
        var snapshot = CreateRealisticSnapshot();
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
        var snapshot = CreateRealisticSnapshot();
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

    private static LiveConfigFactSnapshot CreateRealisticSnapshot(bool cashShopEnabled = true) => new()
    {
        ExperienceRate = 150f,
        MasterExperienceRate = 75f,
        MaximumLevel = 400,
        MaximumMasterLevel = 200,
        Reset = new ResetFactSnapshot
        {
            IsEnabled = true,
            RequiredLevel = 380,
            LevelAfterReset = 1,
            RequiredZen = 5_000_000,
            MultiplyZenByResetCount = true,
            PointsPerReset = 1200,
            MultiplyPointsByResetCount = false,
            ClearStats = true,
        },
        DropAndJewels = new DropAndJewelFactSnapshot
        {
            BaseItemDropChance = 0.35,
            JewelDropChance = 0.05,
            RateTuningEnabled = true,
            OverrideSoulRates = true,
            SoulSuccessRatePercent = 65,
            SoulLuckBonusPercent = 20,
            OverrideLifeRate = true,
            LifeSuccessRatePercent = 60,
            MaxLifeOptionLevel = 7,
            ZenDropMultiplierPercent = 120,
        },
        CashShop = cashShopEnabled
            ? new CashShopFactSnapshot
            {
                IsEnabled = true,
                PackageCount = 2,
                CurrencyNames = ["Goblin Points", "W Coin (C)"],
            }
            : new CashShopFactSnapshot
            {
                IsEnabled = false,
                PackageCount = 0,
                CurrencyNames = [],
            },
        Merchants =
        [
            new MerchantNpcFact
            {
                NpcNameEn = "Elf Lala",
                NpcNameVi = "Elf Lala",
                MapNumber = 3,
                MapNameEn = "Noria",
                MapNameVi = "Noria",
                X = 173,
                Y = 125,
                Items =
                [
                    new MerchantItemFact
                    {
                        Group = 12,
                        Number = 17,
                        NameEn = "Orb of Ice Arrow",
                        NameVi = "Orb of Ice Arrow",
                        ItemLevel = 0,
                    },
                ],
                ElfSkillOrbs =
                [
                    new MerchantItemFact
                    {
                        Group = 12,
                        Number = 17,
                        NameEn = "Orb of Ice Arrow",
                        NameVi = "Orb of Ice Arrow",
                        ItemLevel = 0,
                    },
                ],
            },
            new MerchantNpcFact
            {
                NpcNameEn = "Potion Girl",
                NpcNameVi = "Potion Girl",
                MapNumber = 0,
                MapNameEn = "Lorencia",
                MapNameVi = "Lorencia",
                X = 118,
                Y = 113,
                Items =
                [
                    new MerchantItemFact
                    {
                        Group = 14,
                        Number = 0,
                        NameEn = "Apple",
                        NameVi = "Apple",
                        ItemLevel = 0,
                    },
                ],
                ElfSkillOrbs = [],
            },
        ],
    };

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
