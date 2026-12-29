// <copyright file="Batch11EndgameGatesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Endgame;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.Endgame;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests for Batch #11 endgame system feature gates, refusal payloads, and JSON state persistence readiness.</summary>
[TestFixture]
internal sealed class Batch11EndgameGatesTests
{
    private static readonly EndgameSystem[] AllSystems =
    [
        EndgameSystem.Runes,
        EndgameSystem.Talents,
        EndgameSystem.Crowns,
        EndgameSystem.Rebirth,
    ];

    private static readonly RealmKind[] AllRealms =
    [
        RealmKind.Classic,
        RealmKind.SeasonSix,
        RealmKind.SeasonNine,
        RealmKind.Arena,
    ];

    /// <summary>All four systems default to disabled across every realm and when configuration is null.</summary>
    [Test]
    public void AllSystemsDefaultToDisabledOnAllRealms()
    {
        var defaults = new EndgameSystemsConfiguration();
        foreach (var realm in AllRealms)
        {
            foreach (var system in AllSystems)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(EndgameFeatureGate.IsEnabledFor(system, realm, defaults), Is.False, $"{system}@{realm}");
                    Assert.That(EndgameFeatureGate.IsEnabledFor(system, realm, null), Is.False, $"{system}@{realm} (null)");
                });
            }
        }
    }

    /// <summary>Classic locks all four systems off unconditionally even when configuration enables them.</summary>
    [Test]
    public void ClassicForcesAllSystemsOffEvenWhenConfiguredEnabled()
    {
        var config = new EndgameSystemsConfiguration
        {
            Runes = new() { Enabled = true },
            Talents = new() { Enabled = true },
            Crowns = new() { Enabled = true },
            Rebirth = new() { Enabled = true },
        };

        foreach (var system in AllSystems)
        {
            Assert.That(EndgameFeatureGate.IsEnabledFor(system, RealmKind.Classic, config), Is.False, system.ToString());
        }
    }

    /// <summary>Non-Classic realms allow opting into each system independently.</summary>
    /// <param name="realm">Non-Classic realm kind.</param>
    [TestCase(RealmKind.SeasonSix)]
    [TestCase(RealmKind.SeasonNine)]
    [TestCase(RealmKind.Arena)]
    public void NonClassicRealmsAllowIndependentOptIn(RealmKind realm)
    {
        var config = new EndgameSystemsConfiguration
        {
            Runes = new() { Enabled = true },
            Crowns = new() { Enabled = true },
        };

        Assert.Multiple(() =>
        {
            Assert.That(EndgameFeatureGate.IsEnabledFor(EndgameSystem.Runes, realm, config), Is.True);
            Assert.That(EndgameFeatureGate.IsEnabledFor(EndgameSystem.Talents, realm, config), Is.False);
            Assert.That(EndgameFeatureGate.IsEnabledFor(EndgameSystem.Crowns, realm, config), Is.True);
            Assert.That(EndgameFeatureGate.IsEnabledFor(EndgameSystem.Rebirth, realm, config), Is.False);
        });
    }

    /// <summary>Refusal responses and JSON payloads expose non-null empty arrays, accurate codes, and EN/VI localized messages.</summary>
    /// <param name="system">The endgame system.</param>
    /// <param name="realm">The active realm.</param>
    /// <param name="expectedCode">Expected refusal code.</param>
    [TestCase(EndgameSystem.Runes, RealmKind.Classic, EndgameFeatureGate.ClassicUnsupportedCode)]
    [TestCase(EndgameSystem.Talents, RealmKind.Classic, EndgameFeatureGate.ClassicUnsupportedCode)]
    [TestCase(EndgameSystem.Crowns, RealmKind.Classic, EndgameFeatureGate.ClassicUnsupportedCode)]
    [TestCase(EndgameSystem.Rebirth, RealmKind.Classic, EndgameFeatureGate.ClassicUnsupportedCode)]
    [TestCase(EndgameSystem.Runes, RealmKind.SeasonSix, EndgameFeatureGate.DisabledCode)]
    [TestCase(EndgameSystem.Talents, RealmKind.SeasonNine, EndgameFeatureGate.DisabledCode)]
    [TestCase(EndgameSystem.Crowns, RealmKind.Arena, EndgameFeatureGate.DisabledCode)]
    [TestCase(EndgameSystem.Rebirth, RealmKind.SeasonSix, EndgameFeatureGate.DisabledCode)]
    public void RefusalPayloadsContainEmptyArraysAndLocalizedMessages(EndgameSystem system, RealmKind realm, string expectedCode)
    {
        var en = EndgameFeatureGate.CreateRefusal(system, realm, "en");
        var vi = EndgameFeatureGate.CreateRefusal(system, realm, "vi");
        using var jsonDoc = JsonDocument.Parse(EndgameFeatureGate.CreateRefusalJson(system, realm, "vi"));
        var root = jsonDoc.RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(en.Enabled, Is.False);
            Assert.That(en.Ok, Is.False);
            Assert.That(en.Code, Is.EqualTo(expectedCode));
            Assert.That(en.System, Is.EqualTo(EndgameFeatureGate.GetSystemKey(system)));
            Assert.That(en.Items, Is.Not.Null.And.Empty);
            Assert.That(en.Entries, Is.Not.Null.And.Empty);
            Assert.That(en.Unlocked, Is.Not.Null.And.Empty);
            Assert.That(en.Equipped, Is.Not.Null.And.Empty);
            Assert.That(en.Message, Is.Not.EqualTo(vi.Message));

            Assert.That(root.GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("code").GetString(), Is.EqualTo(expectedCode));
            Assert.That(root.GetProperty("items").GetArrayLength(), Is.Zero);
            Assert.That(root.GetProperty("entries").GetArrayLength(), Is.Zero);
            Assert.That(root.GetProperty("unlocked").GetArrayLength(), Is.Zero);
            Assert.That(root.GetProperty("equipped").GetArrayLength(), Is.Zero);
        });
    }

    /// <summary>Endgame state documents round-trip through IHnmoStateStore under distinct section keys and preserve unknown JSON fields.</summary>
    [Test]
    public void StateStoreRoundTripsAllSystemsAndPreservesUnknownJsonFields()
    {
        var tempDir = Directory.CreateTempSubdirectory();
        try
        {
            var filePath = Path.Combine(tempDir.FullName, "endgame-state.json");
            var backing = new HnmoStateStore();
            var store = new HnmoEndgameStateStore(backing, filePath);
            var charKey = Guid.NewGuid().ToString("N");
            var now = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

            // Round-trip all 4 systems cleanly.
            store.Update<RuneStateDocument>(EndgameSystem.Runes, doc =>
            {
                doc.UpdatedAtUtc = now;
                doc.Characters[charKey] = new() { UnlockedRuneIds = ["rune_alpha"], EquippedBySlot = { ["main"] = "rune_alpha" } };
                return doc;
            });
            store.Update<TalentStateDocument>(EndgameSystem.Talents, doc =>
            {
                doc.UpdatedAtUtc = now;
                doc.Characters[charKey] = new() { AvailablePoints = 5, AllocatedRanks = { ["swiftness"] = 2 } };
                return doc;
            });
            store.Update<CrownStateDocument>(EndgameSystem.Crowns, doc =>
            {
                doc.UpdatedAtUtc = now;
                doc.Characters[charKey] = new() { UnlockedCrownIds = ["crown_gold"], EquippedCrownId = "crown_gold" };
                return doc;
            });
            store.Update<RebirthStateDocument>(EndgameSystem.Rebirth, doc =>
            {
                doc.UpdatedAtUtc = now;
                doc.Characters[charKey] = new() { RebirthCount = 3, LastRebirthAtUtc = now };
                return doc;
            });

            // Re-read using a fresh store instance to simulate restart.
            var reloaded = new HnmoEndgameStateStore(new HnmoStateStore(), filePath);
            Assert.Multiple(() =>
            {
                Assert.That(reloaded.Load<RuneStateDocument>(EndgameSystem.Runes).Characters[charKey].EquippedBySlot["main"], Is.EqualTo("rune_alpha"));
                Assert.That(reloaded.Load<TalentStateDocument>(EndgameSystem.Talents).Characters[charKey].AllocatedRanks["swiftness"], Is.EqualTo(2));
                Assert.That(reloaded.Load<CrownStateDocument>(EndgameSystem.Crowns).Characters[charKey].EquippedCrownId, Is.EqualTo("crown_gold"));
                Assert.That(reloaded.Load<RebirthStateDocument>(EndgameSystem.Rebirth).Characters[charKey].RebirthCount, Is.EqualTo(3));
            });

            // Unknown fields survive JSON round-trip on configuration and state documents.
            const string ConfigJson = """{"runes":{"enabled":false,"schemaVersion":1,"futureFlag":"keep-me"},"topLevelFuture":42}""";
            var parsedCfg = JsonSerializer.Deserialize<EndgameSystemsConfiguration>(ConfigJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            var reserializedCfg = JsonSerializer.Serialize(parsedCfg);
            Assert.Multiple(() =>
            {
                Assert.That(reserializedCfg, Does.Contain("futureFlag"));
                Assert.That(reserializedCfg, Does.Contain("keep-me"));
                Assert.That(reserializedCfg, Does.Contain("topLevelFuture"));
            });

            const string DocJson = """{"schemaVersion":2,"characters":{"abc":{"rebirthCount":4,"futureTier":"omega"}},"docExtra":true}""";
            var parsedDoc = JsonSerializer.Deserialize<RebirthStateDocument>(DocJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            var reserializedDoc = JsonSerializer.Serialize(parsedDoc);
            Assert.Multiple(() =>
            {
                Assert.That(parsedDoc.SchemaVersion, Is.EqualTo(2));
                Assert.That(parsedDoc.Characters["abc"].RebirthCount, Is.EqualTo(4));
                Assert.That(reserializedDoc, Does.Contain("futureTier"));
                Assert.That(reserializedDoc, Does.Contain("omega"));
                Assert.That(reserializedDoc, Does.Contain("docExtra"));
            });
        }
        finally
        {
            tempDir.Delete(true);
        }
    }
}
