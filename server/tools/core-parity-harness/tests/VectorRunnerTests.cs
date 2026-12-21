// <copyright file="VectorRunnerTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Tests;

using System.Text.Json;
using HNMO.CoreParityHarness.Vectors;
using NUnit.Framework;

[TestFixture]
public sealed class VectorRunnerTests
{
    private static readonly RealmId[] AllRealms = [RealmId.S6, RealmId.S9, RealmId.Arena, RealmId.Classic];

    [Test]
    public void Run_AllFourRealms_MatchingVectorsPass()
    {
        var runner = new VectorRunner().Register("damage.calc", CalculateExpected, CalculateExpected);
        var suite = VectorRunner.LoadFromJson(
            """
            {
              "handler": "damage.calc",
              "vectors": [
                { "id": "dmg-s6", "realm": "s6", "input": { "base": 100, "bonus": 25 }, "expected": { "damage": 125, "realm": "s6" } },
                { "id": "dmg-s9", "realm": "s9", "input": { "base": 100, "bonus": 25 }, "expected": { "realm": "s9", "damage": 135 } },
                { "id": "dmg-arena", "realm": "arena", "input": { "base": 100, "bonus": 25 }, "expected": { "damage": 145, "realm": "arena" } },
                { "id": "dmg-classic", "realm": "classic", "input": { "base": 100, "bonus": 25 }, "expected": { "damage": 115, "realm": "classic" } }
              ]
            }
            """);

        var report = runner.Run([suite], AllRealms);
        Assert.That(report.Success, Is.True);
        Assert.That(report.TotalExecuted, Is.EqualTo(4));
        Assert.That(report.PassedCount, Is.EqualTo(4));
        Assert.That(report.Mismatches, Is.Empty);
    }

    [TestCase(RealmId.S6, "s6", 125)]
    [TestCase(RealmId.S9, "s9", 135)]
    [TestCase(RealmId.Arena, "arena", 145)]
    [TestCase(RealmId.Classic, "classic", 115)]
    public void Run_SingleFieldMismatch_ReportsExactIdRealmInputExpectedActual(RealmId realm, string realmKey, int expectedDamage)
    {
        var runner = new VectorRunner().Register(
            "damage.calc",
            CalculateExpected,
            (r, input) =>
            {
                var ok = CalculateExpected(r, input);
                var dmg = ok.GetProperty("damage").GetInt32() - 1;
                return JsonSerializer.SerializeToElement(new { damage = dmg, realm = RealmCatalog.Get(r).Key });
            });

        var json = $$"""
            [
              {
                "id": "dmg-{{realmKey}}",
                "realm": "{{realmKey}}",
                "handler": "damage.calc",
                "input": { "base": 100, "bonus": 25 },
                "expected": { "damage": {{expectedDamage}}, "realm": "{{realmKey}}" }
              }
            ]
            """;

        var suite = VectorRunner.LoadFromJson(json);
        var report = runner.Run([suite], [realm]);

        Assert.That(report.Success, Is.False);
        Assert.That(report.Mismatches, Has.Count.EqualTo(1));
        var line = report.Mismatches[0].ToString();
        Assert.That(
            line,
            Is.EqualTo(
                $"dmg-{realmKey} / {realmKey} / {{\"base\":100,\"bonus\":25}} -> expected {{\"damage\":{expectedDamage},\"realm\":\"{realmKey}\"}} vs actual {{\"damage\":{expectedDamage - 1},\"realm\":\"{realmKey}\"}} [NewVsExpected] (field $.damage)"));
    }

    [Test]
    public void Run_OldHandlerMismatch_ReportsOldVsExpected()
    {
        var runner = new VectorRunner().Register(
            "damage.calc",
            (r, input) => JsonSerializer.SerializeToElement(new { damage = 999, realm = RealmCatalog.Get(r).Key }),
            CalculateExpected);

        var suite = VectorRunner.LoadFromJson(
            """
            [
              { "id": "old-diff", "realm": "s6", "handler": "damage.calc", "input": { "base": 100, "bonus": 25 }, "expected": { "damage": 125, "realm": "s6" } }
            ]
            """);

        var report = runner.Run([suite], [RealmId.S6]);
        Assert.That(report.Success, Is.False);
        Assert.That(
            report.Mismatches.Select(m => m.Kind).ToArray(),
            Is.EqualTo(new[] { VectorMismatchKind.OldVsExpected, VectorMismatchKind.NewVsOld }));
    }

    [Test]
    public void Run_MissingHandlerAndHandlerException_FailWithoutDumpingCode()
    {
        var runner = new VectorRunner().Register(
            "boom",
            (_, _) => throw new InvalidOperationException("synthetic failure"),
            (_, _) => JsonSerializer.SerializeToElement(1));

        var suite = VectorRunner.LoadFromJson(
            """
            [
              { "id": "v-missing", "realm": "arena", "handler": "missing.fn", "input": 1, "expected": 1 },
              { "id": "v-boom", "realm": "classic", "handler": "boom", "input": 2, "expected": 2 }
            ]
            """);

        var report = runner.Run([suite], AllRealms);
        Assert.That(report.Mismatches, Has.Count.EqualTo(2));
        Assert.That(report.Mismatches[0].Kind, Is.EqualTo(VectorMismatchKind.MissingHandler));
        Assert.That(report.Mismatches[1].Kind, Is.EqualTo(VectorMismatchKind.HandlerError));
        Assert.That(report.Mismatches[1].ToString(), Does.Contain("InvalidOperationException: synthetic failure"));
        Assert.That(report.Mismatches[1].ToString(), Does.Not.Contain("=>"));
    }

    [Test]
    public void LoadFromPath_DirectoryLoadsSortedJsonFiles()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-vectors-");
        try
        {
            File.WriteAllText(
                Path.Combine(dir.FullName, "a.json"),
                """[{ "id": "vec-a", "realm": "all", "handler": "harness.identity", "input": 1, "expected": { "realm": "s6", "database": "hnmo", "portOffset": 0, "echo": 1 } }]""");
            var runner = BuiltInVectorHandlers.RegisterAll(new VectorRunner());
            var suites = VectorRunner.LoadFromPath(dir.FullName);

            var s6Report = runner.Run(suites, [RealmId.S6]);
            Assert.That(s6Report.Success, Is.True);
            Assert.That(s6Report.TotalExecuted, Is.EqualTo(1));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static JsonElement CalculateExpected(RealmId realm, JsonElement input)
    {
        var baseVal = input.GetProperty("base").GetInt32();
        var bonus = input.GetProperty("bonus").GetInt32();
        var offset = realm switch
        {
            RealmId.S6 => 0,
            RealmId.S9 => 10,
            RealmId.Arena => 20,
            RealmId.Classic => -10,
            _ => throw new ArgumentOutOfRangeException(nameof(realm)),
        };

        return JsonSerializer.SerializeToElement(new
        {
            damage = baseVal + bonus + offset,
            realm = RealmCatalog.Get(realm).Key,
        });
    }
}
