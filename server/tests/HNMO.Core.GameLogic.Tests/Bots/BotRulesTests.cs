// <copyright file="BotRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the rules of the bots which need no running game.</summary>
[TestFixture]
internal sealed class BotRulesTests
{
    private static readonly Dictionary<string, AttributeDefinition> StatsByName = new()
    {
        ["STR"] = Stats.BaseStrength,
        ["AGI"] = Stats.BaseAgility,
        ["VIT"] = Stats.BaseVitality,
        ["ENE"] = Stats.BaseEnergy,
        ["CMD"] = Stats.BaseLeadership,
    };

    /// <summary>What is set without a choice of the host.</summary>
    [Test]
    public void Defaults()
    {
        var settings = new BotConfiguration();
        Assert.That(
            (settings.Enabled, settings.ResetBots, settings.PurgeBots, settings.StartAsFreshCharacters, settings.BotsPayResetCosts, settings.AllowAncientGear),
            Is.EqualTo((false, false, false, false, false, false)));
        Assert.That(
            (settings.PresenceRotation, settings.ForbidBossAndGoldenTargets, settings.AllowExcellentGear, settings.AutoEquipMilestoneWings, settings.IncludeBotsInLoadIndicators),
            Is.EqualTo((false, true, true, true, true)));
        Assert.That((settings.MinOnlineSharePercent, settings.NumberOfAccounts, settings.MaxCharactersPerAccount, settings.BotCapacityPercent), Is.EqualTo((60, 10, 5, 60)));
        Assert.That((settings.JewelStockPerKind, settings.PotionStockCharges, settings.MaxWearItemLevel), Is.EqualTo((10, 60, 9)));
        Assert.That((settings.MapsForbiddenForBots.Count, settings.ProofOfConceptAccounts), Is.EqualTo((0, string.Empty)));
        Assert.That(BotConfiguration.MaxCharactersPerAccountLimit, Is.EqualTo(5));
    }

    /// <summary>Which values count. The first case is BOT-CFG-001 of the vectors.</summary>
    [TestCase(9, 3, 0, 250, 2, 99, "3 1 100 10 15")]
    [TestCase(9, 0, 101, -1, 256, -1, "5 100 0 255 0")]
    [TestCase(9, null, 60, 10, 60, 9, "5 60 10 60 9")]
    [TestCase(0, 9, 1, 0, 10, 0, "1 1 0 10 0")]
    [TestCase(4, 9, 100, 100, 255, 15, "4 100 100 255 15")]
    [TestCase(4, -1, 100, 100, 255, 15, "4 100 100 255 15")]
    public void EffectiveValues(int characters, int? limit, int capacity, int jewels, int potions, int level, string expected)
    {
        var settings = new BotConfiguration { MaxCharactersPerAccount = characters, BotCapacityPercent = capacity, JewelStockPerKind = jewels, PotionStockCharges = potions, MaxWearItemLevel = level };
        Assert.That(
            $"{settings.GetEffectiveCharactersPerAccount(limit)} {settings.GetEffectiveBotCapacityPercent()} {settings.GetEffectiveJewelStockPerKind()} {settings.GetEffectivePotionStockCharges()} {settings.GetEffectiveMaxWearItemLevel()}",
            Is.EqualTo(expected));
    }

    /// <summary>The further accounts. The first case is BOT-CFG-001 of the vectors.</summary>
    [TestCase(" demo1 , DEMO1, tester2 , , ", "demo1|tester2")]
    [TestCase("", "")]
    public void FurtherAccounts(string text, string expected)
        => Assert.That(string.Join('|', new BotConfiguration { ProofOfConceptAccounts = text }.ParseProofOfConceptAccounts()), Is.EqualTo(expected));

    /// <summary>Maps are compared by their numbers.</summary>
    [Test]
    public void ForbiddenMaps()
    {
        var settings = new BotConfiguration { MapsForbiddenForBots = [new Model.GameMapDefinition { Number = 7 }] };
        Assert.That((settings.IsMapForbidden(new Model.GameMapDefinition { Number = 7 }), settings.IsMapForbidden(new Model.GameMapDefinition { Number = 8 }), settings.IsMapForbidden(null)), Is.EqualTo((true, false, false)));
    }

    /// <summary>BOT-PRT-001 to 004 of the vectors, and more: the parts of the servers as first account, number of accounts, and g for the generator.</summary>
    [TestCase("1:12 2:24 3:12", 20, "1:1+5g 2:6+10 3:16+5")]
    [TestCase("1:10 2:10 3:10", 10, "1:1+3g 2:4+3 3:7+4")]
    [TestCase("1:0 2:8 3:4", 25, "1:1+0 2:1+8g 3:9+4")]
    [TestCase("1:10 2:10", 0, "1:1+0g 2:1+0")]
    [TestCase("1:10 2:10", -5, "1:1+0g 2:1+0")]
    [TestCase("4:0 3:0", 5, "3:1+0g 4:1+0")]
    [TestCase("4:5 3:5", 10, "3:1+5g 4:6+5")]
    [TestCase("1:-5 2:5", 3, "1:1+0 2:1+3g")]
    [TestCase("", 3, "")]
    public void Partition(string capacities, int accounts, string expected)
    {
        var servers = capacities.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':')).Select(x => (byte.Parse(x[0]), int.Parse(x[1])));
        Assert.That(string.Join(' ', BotServerPartition.Split(servers, accounts).Select(x => $"{x.ServerId}:{x.FirstAccount}+{x.AccountCount}{(x.IsGenerator ? "g" : null)}")), Is.EqualTo(expected));
    }

    /// <summary>How many accounts have space. The first two cases are BOT-PRT-001 of the vectors.</summary>
    [TestCase(100, 60, 5, 12)]
    [TestCase(200, 60, 5, 24)]
    [TestCase(99, 50, 5, 9)]
    [TestCase(5, 60, 5, 0)]
    [TestCase(100_000_000, 100, 1, 100_000_000)]
    public void Capacity(int players, int percent, int characters, int expected) => Assert.That(BotServerPartition.GetCapacity(players, percent, characters), Is.EqualTo(expected));

    /// <summary>BOT-PRS-001 of the vectors, and the borders of the setting.</summary>
    [TestCase(50, 60, "36 33 31 30 30 31 32 34 36 37 38 39 40 40 41 42 44 46 48 50 50 49 46 40")]
    [TestCase(100, 0, "30 15 5 0 0 5 10 20 30 35 40 45 50 50 55 60 70 80 90 100 100 95 80 50")]
    [TestCase(5, -10, "2 1 0 0 0 0 0 1 2 2 2 2 2 2 3 3 4 4 4 5 5 5 4 2")]
    [TestCase(7, 200, "7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7 7")]
    public void Presence(int population, int minimum, string expected)
        => Assert.That(string.Join(' ', Enumerable.Range(0, 24).Select(x => BotPresence.GetTarget(population, minimum, x))), Is.EqualTo(expected));

    /// <summary>BOT-PTY-001 of the vectors.</summary>
    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(10, 3)]
    [TestCase(25, 7)]
    [TestCase(50, 14)]
    public void Parties(int bots, int expected)
    {
        Assert.That(BotPartyPolicy.EstimatePartyCount(bots), Is.EqualTo(expected));
        Assert.That((BotPartyPolicy.MinPartySize, BotPartyPolicy.MaxPartySize, BotPartyPolicy.MaxLevelGap), Is.EqualTo((2, 5, 12)));
    }

    /// <summary>BOT-BLD-001 of the vectors.</summary>
    [TestCase("Alden", 8, 8, 0, false, 138)]
    [TestCase("Seraph", 10, 8, 1, true, 143)]
    [TestCase("Seraph", 11, 8, 1, true, 143)]
    [TestCase("Seraph", 7, 4, 1, false, 143)]
    [TestCase("DeadFang", 4, 4, 0, false, 142)]
    public void Build(string name, int classNumber, int line, int variant, bool isSupport, int vitality)
    {
        var build = BotBuild.Get(name, (byte)classNumber);
        Assert.That((build.Line, build.Variant, build.IsSupportElf, BotBuild.GetVitalityTarget(name)), Is.EqualTo(((byte)line, variant, isSupport, vitality)));
    }

    /// <summary>The parts of the points of each class.</summary>
    [TestCase("4 6 7", 0, "STR 62 AGI 26 VIT 8 ENE 4")]
    [TestCase("4 6 7", 1, "STR 50 VIT 28 AGI 18 ENE 4")]
    [TestCase("0 2 3", 0, "ENE 66 VIT 22 AGI 8 STR 4")]
    [TestCase("0 2 3", 1, "ENE 66 VIT 22 AGI 8 STR 4")]
    [TestCase("8 10 11", 0, "AGI 62 VIT 23 ENE 10 STR 5")]
    [TestCase("8 10 11", 1, "ENE 65 VIT 22 AGI 8 STR 5")]
    [TestCase("12 13", 0, "STR 57 AGI 22 VIT 15 ENE 6")]
    [TestCase("12 13", 1, "ENE 58 VIT 26 AGI 11 STR 5")]
    [TestCase("16 17", 0, "STR 38 CMD 30 VIT 22 AGI 8 ENE 2")]
    [TestCase("16 17", 1, "STR 38 CMD 30 VIT 22 AGI 8 ENE 2")]
    [TestCase("20 22 23", 0, "ENE 64 VIT 24 AGI 8 STR 4")]
    [TestCase("20 22 23", 1, "ENE 64 VIT 24 AGI 8 STR 4")]
    [TestCase("24 25", 0, "STR 45 VIT 35 ENE 20")]
    [TestCase("24 25", 1, "STR 45 VIT 35 ENE 20")]
    [TestCase("28", 0, "")]
    public void Weights(string classes, int variant, string expected)
    {
        foreach (var number in classes.Split(' ').Select(byte.Parse))
        {
            var build = BotBuild.Get(variant == 0 ? "b" : "a", number);
            Assert.That(string.Join(' ', build.Weights.Select(x => $"{StatsByName.Single(y => y.Value == x.Stat).Key} {x.Weight}")), Is.EqualTo(expected), $"class {number}");
        }
    }

    /// <summary>BOT-PRG-001 to 003 of the vectors, and more.</summary>
    [TestCase(100, "ENE 66 VIT 22 AGI 8 STR 4", "", "", "", "ENE 66 VIT 22 AGI 8 STR 4")]
    [TestCase(200, "STR 45 VIT 35 ENE 20", "VIT 80", "VIT 20", "AGI 30", "STR 113 AGI 30 VIT 7 ENE 50")]
    [TestCase(5, "ENE 66 VIT 22 AGI 8 STR 4", "ENE 70 VIT 20 AGI 5 STR 0", "", "", "STR 3 AGI 2")]
    [TestCase(0, "ENE 66 VIT 34", "", "", "STR 10", "")]
    [TestCase(-3, "ENE 66 VIT 34", "", "", "", "")]
    [TestCase(10, "", "", "", "", "")]
    [TestCase(10, "ENE 50 VIT 50", "", "ENE 2 VIT 3", "", "VIT 3 ENE 2")]
    [TestCase(10, "ENE 50 VIT 50", "", "ENE 2", "", "VIT 8 ENE 2")]
    [TestCase(10, "ENE 50 VIT 50", "", "ENE -2", "", "VIT 10")]
    [TestCase(10, "ENE 100", "STR 5", "", "STR 20 AGI 15", "STR 5 AGI 5")]
    [TestCase(11, "ENE 100", "", "", "STR 20 AGI 10", "STR 7 AGI 4")]
    [TestCase(10, "ENE 100", "", "", "STR 10 AGI 10 VIT 10", "STR 4 AGI 3 VIT 3")]
    [TestCase(30, "ENE 100", "STR 25", "AGI 4", "STR 20 AGI 10", "AGI 4 ENE 26")]
    [TestCase(1000, "ENE 50 VIT 50", "", "", "AGI 5", "AGI 5 ENE 498 VIT 497")]
    [TestCase(10, "ENE 1 VIT 1", "", "", "", "ENE 5 VIT 5")]
    [TestCase(2, "ENE 1 VIT 1 AGI 1", "", "", "", "ENE 1 VIT 1")]
    [TestCase(1, "ENE 50 VIT 50", "", "", "", "ENE 1")]
    [TestCase(1, "ENE 50 VIT 50", "ENE 1", "", "", "VIT 1")]
    public void SplitPoints(int points, string weights, string invested, string capacities, string minimums, string expected)
    {
        var result = BotProgression.SplitPoints(points, [.. Read(weights).Select(x => (x.Key, x.Value))], Read(invested), Read(capacities), Read(minimums));
        Assert.That(string.Join(' ', StatsByName.Where(x => result.ContainsKey(x.Value)).Select(x => $"{x.Key} {result[x.Value]}")), Is.EqualTo(Sort(expected)));

        static Dictionary<AttributeDefinition, int> Read(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Chunk(2).ToDictionary(x => StatsByName[x[0]], x => int.Parse(x[1]));
        static string Sort(string text) => string.Join(' ', StatsByName.Where(x => Read(text).ContainsKey(x.Value)).Select(x => $"{x.Key} {Read(text)[x.Value]}"));
    }

    /// <summary>How new bots begin.</summary>
    [TestCase(true, 400, 3, 9, "1-1 0 0 False")]
    [TestCase(false, 400, 3, 9, "10-250 3 6 True")]
    [TestCase(false, 200, 0, 4, "10-200 0 4 True")]
    [TestCase(false, 5, -1, 15, "10-10 0 6 True")]
    public void StartupProfile(bool isFresh, int maximumLevel, int resets, int itemLevel, string expected)
    {
        var profile = BotStartupProfile.For(new() { StartAsFreshCharacters = isFresh, MaxWearItemLevel = itemLevel }, maximumLevel, resets);
        Assert.That($"{profile.MinimumLevel}-{profile.MaximumLevel} {profile.MaximumResets} {profile.StarterItemLevel} {profile.EquipStarterArmor}", Is.EqualTo(expected));
    }

    /// <summary>Which level and how many resets a new bot has.</summary>
    [TestCase(0, 0, 10)]
    [TestCase(500, 1, 89)]
    [TestCase(999, 2, 249)]
    [TestCase(1000, 3, 250)]
    public void StartupDraws(int draw, int resets, int expected)
    {
        var random = new ScriptedRandomSource(draw, resets);
        var profile = BotStartupProfile.For(new(), 400, 3);
        Assert.That((profile.GetLevel(random), profile.GetResets(random)), Is.EqualTo((expected, resets)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1001", "int 0..4" }));
        var fresh = BotStartupProfile.For(new() { StartAsFreshCharacters = true }, 400, 3);
        Assert.That((fresh.GetLevel(random), fresh.GetResets(random)), Is.EqualTo((1, 0)));
    }

    /// <summary>BOT-FAR-003 of the vectors: what a bow needs, and in which hand.</summary>
    [TestCase("Silver Bow", "1", false, false, 15, 0)]
    [TestCase("Bluewing Crossbow", "0", true, true, 7, 1)]
    [TestCase("Saint Crossbow", "0 1", false, true, 7, 1)]
    [TestCase("Some Bow", "0", false, true, 7, 1)]
    [TestCase("Some Bow", "0 1", true, true, 7, 1)]
    [TestCase("Some Bow", "0 1", false, false, 15, 0)]
    [TestCase("Some crossbow", "1", false, true, 7, 1)]
    [TestCase("Some Bow", "", false, false, 15, 0)]
    public void Ammunition(string name, string slots, bool hasAttribute, bool isCrossbow, int number, int slot)
    {
        var weapon = ModelBuilder.Definition([.. slots.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)]);
        weapon.Name = name;
        if (hasAttribute)
        {
            weapon.BasePowerUpAttributes.Add(ModelBuilder.BaseValue(Stats.IsCrossBowEquipped, 1));
        }

        Assert.That(
            (BotFairnessRules.IsCrossbow(weapon), BotFairnessRules.GetRequiredAmmunitionNumber(weapon), BotFairnessRules.GetAmmunitionSlot(weapon)),
            Is.EqualTo((isCrossbow, (short)number, (byte)slot)));
    }

    /// <summary>BOT-NAM-001 of the vectors, and more.</summary>
    [TestCase("xDrakex", "TheDrake", true, TestName = "The same root")]
    [TestCase("Fenelis", "Fenalis", true, TestName = "The same frame")]
    [TestCase("DeadFang", "ShadowFang", true, TestName = "The same second word")]
    [TestCase("DeadFang", "DeadMoon", true, TestName = "The same first word")]
    [TestCase("xDrakex Fenelis DeadFang", "Kaelen", false, TestName = "A name of its own")]
    [TestCase("Kaelen", "KAELEN", true, TestName = "Only other capitals")]
    [TestCase("Bob", "bOB", true, TestName = "Only other capitals in a short name")]
    [TestCase("Torm", "Tarm", true, TestName = "One other letter in a short name")]
    [TestCase("Torm", "Tark", false, TestName = "Two other letters in a short name")]
    [TestCase("Torm", "Tormk", true, TestName = "One more letter")]
    [TestCase("Dormin", "Darmon", true, TestName = "Two other letters")]
    [TestCase("Dormin", "Darkon", false, TestName = "Three other letters")]
    [TestCase("Dormi", "Dalmi", false, TestName = "Two other letters of five")]
    [TestCase("Abcdefxyz", "Abcklmxyz", true, TestName = "The same beginning and end")]
    [TestCase("Abdefyz", "Abklmyz", false, TestName = "Two letters at the beginning and the end")]
    [TestCase("Abcdxyz", "Abcefgxyz", true, TestName = "The same beginning and end of seven letters")]
    [TestCase("Abcxyz", "Abcdefxyz", false, TestName = "The same beginning and end of six letters")]
    [TestCase("TheMoon", "TheRock", false, TestName = "Only the same decoration")]
    public void SimilarNames(string existing, string name, bool expected)
    {
        var generator = new BotNameGenerator(new ScriptedRandomSource());
        existing.Split(' ').ToList().ForEach(generator.Add);
        Assert.That(generator.IsTooSimilar(name), Is.EqualTo(expected));
    }

    /// <summary>What is left of a name. The first two cases are BOT-NAM-001 of the vectors.</summary>
    [TestCase("xdrakex", "drak")]
    [TestCase("thedrake", "drak")]
    [TestCase("idrakez", "drak")]
    [TestCase("ixab", "xab")]
    [TestCase("xab", "xab")]
    [TestCase("theab", "theab")]
    [TestCase("aeiou", "aei")]
    [TestCase("ab", "ab")]
    public void Roots(string name, string expected) => Assert.That(BotNameGenerator.GetRoot(name), Is.EqualTo(expected));

    /// <summary>Many names are all allowed and different, also when most of the simple ones are taken.</summary>
    [Test]
    public void ManyNames()
    {
        var reserved = new HashSet<string>();
        var generator = new BotNameGenerator(new SystemRandomSource(new Random(89)), reserved.Contains);
        var check = new BotNameGenerator(new ScriptedRandomSource());
        for (var i = 0; i < 250; i++)
        {
            var name = generator.Next();
            Assert.That(name, Does.Match("^[A-Za-z]{4,10}$"), $"name {i}");
            Assert.That(check.IsTooSimilar(name!), Is.False, name);
            check.Add(name!);
        }
    }

    /// <summary>The kinds of names, by the draws. A name which is taken isn't used again.</summary>
    [TestCase("49 0 0 0", "Aladan")]
    [TestCase("50 0 1", "DarkWolf")]
    [TestCase("84 1 0", "IronBlade")]
    [TestCase("85 0 0", "xRavenx")]
    [TestCase("85 0 1", "TheRaven")]
    [TestCase("85 0 2", "Ravenz")]
    [TestCase("99 1 3", "Viper")]
    [TestCase("50 2 20", "StormSmith", TestName = "Ten letters")]
    [TestCase("50 21 21 85 10 3", "Joker", TestName = "Eleven letters are too many")]
    [TestCase("85 9 3 85 10 3", "Joker")]
    [TestCase("85 11 1 85 10 3", "Joker", TestName = "The first one is too similar")]
    [TestCase("85 23 1 85 10 3", "TheEcho")]
    [TestCase("85 22 1 85 10 3", "TheKarma")]
    [TestCase("85 14 1 85 10 3", "TheMystic")]
    public void NamesByDraws(string draws, string expected)
    {
        var generator = new BotNameGenerator(new ScriptedRandomSource([.. draws.Split(' ').Select(double.Parse)]), x => x == "Nomad");
        generator.Add("Pirate");
        Assert.That(generator.Next(), Is.EqualTo(expected));
        Assert.That(generator.IsTooSimilar(expected), Is.True);
    }

    /// <summary>After 50 tries, longer names are used; at some time it gives up.</summary>
    [Test]
    public void CrowdedNames()
    {
        var draws = Enumerable.Repeat(new double[] { 85, 0, 3 }, 50).SelectMany(x => x).Concat([0, 0, 0, 0]);
        var generator = new BotNameGenerator(new ScriptedRandomSource([.. draws]), x => x == "Raven");
        Assert.That(generator.Next(), Is.EqualTo("Alabdanb"));
        var tries = 0;
        draws = Enumerable.Repeat(new double[] { 85, 0, 3 }, 50).Concat(Enumerable.Repeat(new double[] { 0, 0, 0, 0 }, 5000)).SelectMany(x => x);
        generator = new(new ScriptedRandomSource([.. draws]), _ => ++tries > 0);
        Assert.That((generator.Next(), tries), Is.EqualTo(((string?)null, 5050)));
    }
}
