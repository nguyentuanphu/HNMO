// <copyright file="CharacterBinarySettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Persistence;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>Tests readable editors and codecs for Character.KeyConfiguration and Character.MuHelperConfiguration.</summary>
[TestFixture]
public sealed class CharacterBinarySettingsTests
{
    /// <summary>KeyConfigurationData round-trips skill and potion hotkeys.</summary>
    [Test]
    public void KeyConfigurationRoundTrips()
    {
        var data = new KeyConfigurationData { PotionQ = 3, PotionW = 6, LevelQ = 2 };
        data.SkillHotkeys[0] = 41;
        var bytes = data.ToBytes();
        var parsed = KeyConfigurationData.Parse(bytes);

        Assert.That(parsed.PotionQ, Is.EqualTo(3));
        Assert.That(parsed.PotionW, Is.EqualTo(6));
        Assert.That(parsed.LevelQ, Is.EqualTo(2));
        Assert.That(parsed.SkillHotkeys[0], Is.EqualTo(41));
        Assert.That(parsed.SkillHotkeys[1], Is.EqualTo(0xFFFF));
    }

    /// <summary>MuHelperBlobData round-trips fields matching MuHelperBlobCodec.</summary>
    [Test]
    public void MuHelperBlobDataRoundTripsWithMuHelperBlobCodec()
    {
        var muCfg = new MuHelperConfiguration
        {
            AutoRepairMode = UltimateFeatureMode.Free,
            DefaultHuntingRange = 6,
            DefaultObtainRange = 7,
            DefaultMaxSecondsAway = 12,
            DefaultSkill1IntervalSeconds = 15,
            DefaultSkill2IntervalSeconds = 20,
            DefaultBuffCastIntervalSeconds = 30,
            DefaultPotionThresholdPercent = 60,
            DefaultHealThresholdPercent = 40,
            DefaultHealPartyThresholdPercent = 50,
            DefaultUseHealPotion = true,
            DefaultAutoHeal = true,
            DefaultUseDrainLife = true,
            DefaultLongRangeCounterAttack = true,
            DefaultReturnToOriginalPosition = true,
            DefaultUseCombo = true,
            DefaultSupportParty = true,
            DefaultAutoHealParty = true,
            DefaultBuffDurationForParty = true,
            DefaultUseDarkRaven = true,
            DefaultBuffOnDuration = true,
            DefaultDarkRavenBehavior = 2,
            DefaultRepairItem = true,
            DefaultPickAllItems = false,
            DefaultPickSelectItems = true,
            DefaultPickJewel = true,
            DefaultPickAncient = true,
            DefaultPickExcellent = true,
            DefaultPickZen = true,
            DefaultPickExtraItems = true,
            DefaultUseSelfDefense = true,
            DefaultAutoAcceptFriend = true,
            DefaultAutoAcceptGuild = true,
            DefaultFallbackBasicAttack = true,
            DefaultExtraItemNames = ["Jewel of Bless", "Jewel of Soul"],
        };
        var blob = MuHelperBlobCodec.BuildDefaultBlob(muCfg, vipLevel: 2);

        var parsed = MuHelperBlobData.Parse(blob);
        Assert.That(parsed.HuntingRange, Is.EqualTo(6));
        Assert.That(parsed.ObtainRange, Is.EqualTo(7));
        Assert.That(parsed.DistanceMin, Is.EqualTo(12));
        Assert.That(parsed.DelayMinSkill1, Is.EqualTo(15));
        Assert.That(parsed.DelayMinSkill2, Is.EqualTo(20));
        Assert.That(parsed.CastingBuffMin, Is.EqualTo(30));
        Assert.That(parsed.AutoPotionThreshold, Is.EqualTo(6));
        Assert.That(parsed.AutoHealThreshold, Is.EqualTo(4));
        Assert.That(parsed.PartyHealThreshold, Is.EqualTo(5));
        Assert.That(parsed.AutoPotion, Is.True);
        Assert.That(parsed.AutoHeal, Is.True);
        Assert.That(parsed.DrainLife, Is.True);
        Assert.That(parsed.LongRangeCounterAttack, Is.True);
        Assert.That(parsed.ReturnToOriginalPosition, Is.True);
        Assert.That(parsed.Combo, Is.True);
        Assert.That(parsed.Party, Is.True);
        Assert.That(parsed.PreferPartyHeal, Is.True);
        Assert.That(parsed.BuffDurationParty, Is.True);
        Assert.That(parsed.UseDarkSpirits, Is.True);
        Assert.That(parsed.BuffDuration, Is.True);
        Assert.That(parsed.DarkRavenBehavior, Is.EqualTo(2));
        Assert.That(parsed.RepairItem, Is.True);
        Assert.That(parsed.PickSelectItems, Is.True);
        Assert.That(parsed.PickJewel, Is.True);
        Assert.That(parsed.PickAncient, Is.True);
        Assert.That(parsed.PickExcellent, Is.True);
        Assert.That(parsed.PickZen, Is.True);
        Assert.That(parsed.PickExtraItems, Is.True);
        Assert.That(parsed.UseSelfDefense, Is.True);
        Assert.That(parsed.AutoAcceptFriend, Is.True);
        Assert.That(parsed.AutoAcceptGuild, Is.True);
        Assert.That(parsed.FallbackBasicAttack, Is.True);
        Assert.That(parsed.ExtraItems[0], Is.EqualTo("Jewel of Bless"));
        Assert.That(parsed.ExtraItems[1], Is.EqualTo("Jewel of Soul"));

        // Reverse direction: modify skill IDs, buff IDs, drain life threshold, ranges, toggles -> ToBytes -> SanitizeBlob -> Parse.
        parsed.HuntingRange = 4;
        parsed.BasicSkillId = 41;
        parsed.ActivationSkill1Id = 42;
        parsed.ActivationSkill2Id = 43;
        parsed.BuffSkill0Id = 26;
        parsed.BuffSkill1Id = 27;
        parsed.BuffSkill2Id = 28;
        parsed.DrainLifeThreshold = 3;
        parsed.AutoHeal = false;
        parsed.PickAllItems = true;
        parsed.PickSelectItems = false;
        var roundTripped = MuHelperBlobData.Parse(MuHelperBlobCodec.SanitizeBlob(parsed.ToBytes(blob), muCfg, vipLevel: 2, vipFeatureAllowed: true));
        Assert.That(roundTripped.HuntingRange, Is.EqualTo(4));
        Assert.That(roundTripped.BasicSkillId, Is.EqualTo(41));
        Assert.That(roundTripped.ActivationSkill1Id, Is.EqualTo(42));
        Assert.That(roundTripped.ActivationSkill2Id, Is.EqualTo(43));
        Assert.That(roundTripped.BuffSkill0Id, Is.EqualTo(26));
        Assert.That(roundTripped.BuffSkill1Id, Is.EqualTo(27));
        Assert.That(roundTripped.BuffSkill2Id, Is.EqualTo(28));
        Assert.That(roundTripped.DrainLifeThreshold, Is.EqualTo(3));
        Assert.That(roundTripped.AutoHeal, Is.False);
        Assert.That(roundTripped.PickAllItems, Is.True);
        Assert.That(roundTripped.AutoPotion, Is.True);
        Assert.That(roundTripped.ExtraItems[0], Is.EqualTo("Jewel of Bless"));
    }

    /// <summary>AutoForm renders readable editors with potion/skill names, percent HP, and fallback for unknown IDs.</summary>
    [Test]
    public void AutoFormRendersReadableKeyAndMuHelperEditorsForCharacter()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(Mock.Of<IChangeNotificationService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton(Mock.Of<ILookupController>());

        var inMem = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        using var setup = inMem.CreateNewContext();
        var game = setup.CreateNew<GameConfiguration>();
        var apple = setup.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
        apple.Group = 14;
        apple.Number = 0;
        apple.Name = "Apple";
        game.Items.Add(apple);
        var healing = setup.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
        healing.Group = 14;
        healing.Number = 2;
        healing.Name = "Medium Healing Potion";
        game.Items.Add(healing);
        var slash = setup.CreateNew<Skill>();
        slash.Number = 41;
        slash.Name = "Twisting Slash";
        game.Skills.Add(slash);

        var gameSource = new Mock<IDataSource<GameConfiguration>>();
        gameSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        ctx.Services.AddSingleton(gameSource.Object);

        var keyCfg = new KeyConfigurationData { PotionQ = 2 };
        keyCfg.SkillHotkeys[0] = 999; // unknown skill ID should be preserved as Other (999)
        var mhCfg = new MuHelperBlobData { HuntingRange = 6, AutoPotion = true, AutoPotionThreshold = 5, BasicSkillId = 41 };
        var character = new Character
        {
            Name = "Hero",
            KeyConfiguration = keyCfg.ToBytes(),
            MuHelperConfiguration = mhCfg.ToBytes(),
        };

        var cut = ctx.Render<AutoForm<Character>>(p => p.Add(f => f.Model, character));
        Assert.That(cut.FindAll("#char-key-config-editor"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#char-muhelper-config-editor"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#key-q").TextContent, Does.Contain("Medium Healing Potion"));
        Assert.That(cut.Find("#key-skill-0").TextContent, Does.Contain("Other (999)"));
        Assert.That(cut.Find("#mh-basic-skill").TextContent, Does.Contain("Twisting Slash"));
        Assert.That(cut.Find("#mh-potion-pct").TextContent, Does.Contain("50%"));
        Assert.That(cut.Markup, Does.Not.Contain("Mu Helper"));

        cut.Find("#key-q").Change("0");
        Assert.That(KeyConfigurationData.Parse(character.KeyConfiguration).PotionQ, Is.EqualTo(0));

        cut.Find("#mh-hunting-range").Change("3");
        Assert.That(MuHelperBlobData.Parse(character.MuHelperConfiguration).HuntingRange, Is.EqualTo(3));
    }

    /// <summary>Verifies extra-item names longer than 15 UTF-8 bytes are cut at a whole Vietnamese letter without replacement characters.</summary>
    [Test]
    public void MuHelperBlobData_CutsLongVietnameseExtraItemAtWholeLetter()
    {
        var data = new MuHelperBlobData();
        data.ExtraItems[0] = "Ngọc Ước Nguyện"; // 19 bytes in UTF-8

        var roundTripped = MuHelperBlobData.Parse(data.ToBytes());
        Assert.Multiple(() =>
        {
            Assert.That(roundTripped.ExtraItems[0], Does.Not.Contain("\uFFFD"));
            Assert.That(System.Text.Encoding.UTF8.GetByteCount(roundTripped.ExtraItems[0]), Is.LessThanOrEqualTo(15));
            Assert.That("Ngọc Ước Nguyện".StartsWith(roundTripped.ExtraItems[0], StringComparison.Ordinal), Is.True);
        });
    }
}
