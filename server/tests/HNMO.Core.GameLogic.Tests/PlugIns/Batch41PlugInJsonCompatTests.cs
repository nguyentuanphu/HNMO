// <copyright file="Batch41PlugInJsonCompatTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;

/// <summary>Tests 1.0.9 plug-in settings JSON deserialization compatibility across LocalizedString, Escrow, S6Events, and WorldBosses.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch41PlugInJsonCompatTests
{
    /// <summary>Verifies plain-string and null LocalizedString values deserialize cleanly across representative plug-in configs once LocalizedStringJsonConverter is registered.</summary>
    [Test]
    public void LocalizedStringPlugInConfigsDeserializePlainStringsAndNulls()
    {
        var previous = JsonConverterRegistry.Converters.ToArray();
        try
        {
            JsonConverterRegistry.ClearConverters();
            JsonConverterRegistry.RegisterConverterIfMissing(() => new LocalizedStringJsonConverter());
            JsonConverterRegistry.RegisterConverterIfMissing(() => new LocalizedStringJsonConverter());
            Assert.That(JsonConverterRegistry.Converters.Count(c => c is LocalizedStringJsonConverter), Is.EqualTo(1));

            var bc = Deserialize<BloodCastleStartConfiguration>("""{"StartMessage":"Blood Castle starts in {0}m","EndMessage":null,"EntranceOpenedMessage":"BC open","EntranceClosedMessage":"BC closed"}""");
            var ds = Deserialize<DevilSquareStartConfiguration>("""{"StartMessage":"Devil Square starts in {0}m","EntranceOpenedMessage":"DS open"}""");
            var cc = Deserialize<ChaosCastleStartConfiguration>("""{"StartMessage":"Chaos Castle starts in {0}m","EntranceClosedMessage":"CC closed"}""");
            var it = Deserialize<IllusionTempleStartConfiguration>("""{"StartMessage":"Illusion Temple starts in {0}m"}""");
            var kt = Deserialize<KanturuStartConfiguration>("""{"StartMessage":"Kanturu opens"}""");
            var inv = Deserialize<PeriodicInvasionConfiguration>("""{"StartMessage":"Invasion begins","EndMessage":"Invasion ended"}""");
            var hh = Deserialize<HappyHourConfiguration>("""{"StartMessage":"Happy Hour started","EndMessage":"Happy Hour ended"}""");
            var ann = Deserialize<ServerAnnouncementsConfiguration>("""{"Messages":[{"Text":"Welcome to HNMO","Type":0}]}""");
            var life = Deserialize<ItemUpgradeConfiguration>("""{"OptionType":{"Id":"11111111-1111-1111-1111-111111111111","Name":"Option","Description":"Life option","IsVisible":true},"SuccessChance":0.5}""");
            var harmony = Deserialize<ItemUpgradeConfiguration>("""{"OptionType":{"Id":"22222222-2222-2222-2222-222222222222","Name":"Harmony","Description":null,"IsVisible":true},"SuccessChance":0.6}""");

            Assert.Multiple(() =>
            {
                Assert.That(bc!.StartMessage.Value, Is.EqualTo("Blood Castle starts in {0}m"));
                Assert.That(bc.EndMessage.Value, Is.Null);
                Assert.That(bc.EntranceOpenedMessage.Value, Is.EqualTo("BC open"));
                Assert.That(bc.EntranceClosedMessage.Value, Is.EqualTo("BC closed"));
                Assert.That(ds!.StartMessage.Value, Is.EqualTo("Devil Square starts in {0}m"));
                Assert.That(cc!.StartMessage.Value, Is.EqualTo("Chaos Castle starts in {0}m"));
                Assert.That(it!.StartMessage.Value, Is.EqualTo("Illusion Temple starts in {0}m"));
                Assert.That(kt!.StartMessage.Value, Is.EqualTo("Kanturu opens"));
                Assert.That(inv!.StartMessage.Value, Is.EqualTo("Invasion begins"));
                Assert.That(inv.EndMessage.Value, Is.EqualTo("Invasion ended"));
                Assert.That(hh!.StartMessage.Value, Is.EqualTo("Happy Hour started"));
                Assert.That(hh.EndMessage.Value, Is.EqualTo("Happy Hour ended"));
                Assert.That(ann!.Messages.Single().Text.Value, Is.EqualTo("Welcome to HNMO"));
                Assert.That(life!.OptionType!.Name.Value, Is.EqualTo("Option"));
                Assert.That(life.OptionType.Description.Value, Is.EqualTo("Life option"));
                Assert.That(harmony!.OptionType!.Name.Value, Is.EqualTo("Harmony"));
                Assert.That(harmony.OptionType.Description.Value, Is.Null);
            });
        }
        finally
        {
            RestoreConverters(previous);
        }
    }

    /// <summary>Verifies EscrowConfiguration.AllowedCurrencies accepts numeric, string, mixed, unknown numeric, and null JSON values.</summary>
    [Test]
    public void EscrowConfigurationAcceptsNumericAndStringCurrencies()
    {
        var numeric = JsonSerializer.Deserialize<EscrowConfiguration>("""{"AllowedCurrencies":[0,1,2,3,4,5,6,7,8]}""")!;
        var mixed = JsonSerializer.Deserialize<EscrowConfiguration>("""{"AllowedCurrencies":[0,"WCoinC",4,99]}""")!;
        var nullList = JsonSerializer.Deserialize<EscrowConfiguration>("""{"AllowedCurrencies":null}""")!;
        var serialized = JsonSerializer.Serialize(numeric);

        Assert.Multiple(() =>
        {
            Assert.That(numeric.AllowedCurrencies, Is.EqualTo(new[] { "Zen", "WCoinC", "WCoinP", "GoblinPoints", "JewelBless", "JewelSoul", "JewelChaos", "JewelCreation", "JewelLife" }));
            Assert.That(mixed.AllowedCurrencies, Is.EqualTo(new[] { "Zen", "WCoinC", "JewelBless", "99" }));
            Assert.That(nullList.AllowedCurrencies, Is.Empty);
            Assert.That(serialized, Does.Contain("\"AllowedCurrencies\":[\"Zen\",\"WCoinC\""));
        });
    }

    /// <summary>Verifies S6EventsConfiguration.LmsExtraPrize and LorenDeepExtraPrize accept legacy object, array, string, and null JSON values.</summary>
    [Test]
    public void S6EventsConfigurationAcceptsLegacyExtraPrizeObjects()
    {
        var obj = JsonSerializer.Deserialize<S6EventsConfiguration>("""{"LmsExtraPrize":{"Coins":50,"Zen":1000000},"LorenDeepExtraPrize":[{"Item":"14:13"}]}""")!;
        var str = JsonSerializer.Deserialize<S6EventsConfiguration>("""{"LmsExtraPrize":"bonus","LorenDeepExtraPrize":null}""")!;
        var roundTrip = JsonSerializer.Deserialize<S6EventsConfiguration>(JsonSerializer.Serialize(obj))!;

        Assert.Multiple(() =>
        {
            Assert.That(obj.LmsExtraPrize, Is.EqualTo("""{"Coins":50,"Zen":1000000}"""));
            Assert.That(obj.LorenDeepExtraPrize, Is.EqualTo("""[{"Item":"14:13"}]"""));
            Assert.That(str.LmsExtraPrize, Is.EqualTo("bonus"));
            Assert.That(str.LorenDeepExtraPrize, Is.Empty);
            Assert.That(roundTrip.LmsExtraPrize, Is.EqualTo(obj.LmsExtraPrize));
        });
    }

    /// <summary>Verifies WorldBossDefinition.RankBy accepts case-insensitive string names and numeric enum values.</summary>
    [Test]
    public void WorldBossDefinitionAcceptsStringAndNumericRankBy()
    {
        var cfg = JsonSerializer.Deserialize<WorldBossesConfiguration>(
            """{"Bosses":[{"Id":"b1","RankBy":"Party"},{"Id":"b2","RankBy":"character"},{"Id":"b3","RankBy":1},{"Id":"b4","RankBy":0}]}""")!;

        Assert.Multiple(() =>
        {
            Assert.That(cfg.Bosses.Select(b => b.RankBy), Is.EqualTo(new[]
            {
                WorldBossRankBy.Party,
                WorldBossRankBy.Character,
                WorldBossRankBy.Party,
                WorldBossRankBy.Character,
            }));
        });

        var serialized = JsonSerializer.Serialize(cfg.Bosses[0]);
        Assert.That(serialized, Does.Contain("\"RankBy\":\"Party\""));
    }

    private static T? Deserialize<T>(string json)
        where T : class
        => new PlugInConfiguration { CustomConfiguration = json }.GetConfiguration<T>();

    private static void RestoreConverters(System.Text.Json.Serialization.JsonConverter[] previous)
    {
        JsonConverterRegistry.ClearConverters();
        foreach (var converter in previous)
        {
            JsonConverterRegistry.RegisterConverter(converter);
        }
    }
}
