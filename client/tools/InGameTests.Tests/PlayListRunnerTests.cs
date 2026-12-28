using System.Text.Json;
using MuMain.Tools.InGameTests.Running;
using NUnit.Framework;

namespace MuMain.Tools.InGameTests.Tests;

[TestFixture]
internal class PlayListRunnerTests
{
    [Test]
    public void RunnerOptions_ParsesPlayListRealmsClassesAndWebUrl()
    {
        var tempClient = Path.GetTempFileName();
        try
        {
            var args = new[]
            {
                "--play-list",
                "--client", tempClient,
                "--server", "127.0.0.1:56901",
                "--web-url", "http://127.0.0.1:5000",
                "--realms", "s6,s9,classic",
                "--classes", "Dark Knight,Dark Wizard",
                "--account", "test6",
                "--password", "secret6",
            };

            var parsed = RunnerOptions.Parse(args, out var error);
            Assert.That(parsed, Is.Not.Null, error);
            Assert.Multiple(() =>
            {
                Assert.That(parsed!.PlayList, Is.True);
                Assert.That(parsed.Realms, Is.EqualTo(new[] { "s6", "s9", "classic" }));
                Assert.That(parsed.Classes, Is.EqualTo(new[] { "Dark Knight", "Dark Wizard" }));
                Assert.That(parsed.WebUrl, Is.EqualTo("http://127.0.0.1:5000"));
                Assert.That(parsed.Account, Is.EqualTo("test6"));
                Assert.That(parsed.Password, Is.EqualTo("secret6"));
                Assert.That(parsed.GmAccount, Is.EqualTo("testgm"));
            });
        }
        finally
        {
            File.Delete(tempClient);
        }
    }

    [Test]
    public void PickFreeGroundPoint_AvoidsOpenUiElementRectangles()
    {
        using var uiDoc = JsonDocument.Parse("""
            {
              "elements": {
                "inventory.panel": { "x": 300, "y": 240, "width": 120, "height": 120 }
              }
            }
            """);

        var (x, y) = PlayListRunner.PickFreeGroundPoint(uiDoc.RootElement);
        Assert.That(x == 320 && y == 260, Is.False, "must not click inside blocked UI element");
        Assert.That((x, y), Is.EqualTo((260d, 240d)));
    }

    [Test]
    public void ResolveClasses_OmitsPostClassicClassesOnClassic()
    {
        var classic = PlayListRunner.ResolveClasses("classic", []);
        var s6 = PlayListRunner.ResolveClasses("s6", []);
        var s9 = PlayListRunner.ResolveClasses("s9", []);

        Assert.That(classic, Is.EqualTo(new[] { "Dark Knight", "Dark Wizard", "Fairy Elf", "Magic Gladiator" }));
        Assert.That(s6, Has.Count.EqualTo(7));
        Assert.That(s9, Has.Count.EqualTo(7));
    }

    [Test]
    public void ServerStateComparer_MatchesAndDetectsBagZenLevelMismatches()
    {
        using var clientDoc = JsonDocument.Parse("""
            {
              "level": 12,
              "zen": 5000,
              "inventory": [
                { "item_slot": 12, "name": "Jewel of Bless" },
                { "item_slot": 12, "name": "Jewel of Bless" },
                { "item_slot": 13, "name": "Large Healing Potion" }
              ]
            }
            """);
        using var serverMatchDoc = JsonDocument.Parse("""
            {
              "character": { "level": 12, "currentZen": 5000 },
              "bag": {
                "items": [
                  { "slot": 12, "name": "Jewel of Bless" },
                  { "slot": 13, "name": "Large Healing Potion" }
                ]
              }
            }
            """);
        using var serverMismatchDoc = JsonDocument.Parse("""
            {
              "character": { "level": 13, "currentZen": 4000 },
              "bag": {
                "items": [
                  { "slot": 12, "name": "Jewel of Bless" }
                ]
              }
            }
            """);

        var clientSnap = ServerStateComparer.ExtractClientSnapshot(clientDoc.RootElement);
        var matchSnap = ServerStateComparer.ExtractServerSnapshot(serverMatchDoc.RootElement);
        var mismatchSnap = ServerStateComparer.ExtractServerSnapshot(serverMismatchDoc.RootElement);

        var ok = ServerStateComparer.CompareSnapshots(clientSnap, matchSnap);
        Assert.That(ok.AllMatched, Is.True);

        var fail = ServerStateComparer.CompareSnapshots(clientSnap, mismatchSnap);
        Assert.Multiple(() =>
        {
            Assert.That(fail.AllMatched, Is.False);
            Assert.That(fail.LevelMatched, Is.False);
            Assert.That(fail.ZenMatched, Is.False);
            Assert.That(fail.BagMatched, Is.False);
            Assert.That(fail.MismatchDetail, Does.Contain("level"));
            Assert.That(fail.MismatchDetail, Does.Contain("zen"));
            Assert.That(fail.MismatchDetail, Does.Contain("bag"));
        });
    }

    [Test]
    public void PlayListJsonReport_WritesSharedShapeAndHubSafeSubset()
    {
        var outDir = Path.Combine(Path.GetTempPath(), $"hnmo-playlist-report-{Guid.NewGuid():N}");
        try
        {
            var started = new DateTimeOffset(2026, 12, 28, 3, 0, 0, TimeSpan.Zero);
            var finished = started.AddSeconds(45);
            var classes = new[]
            {
                new PlayListClassReport(
                    "classic",
                    "Dark Knight",
                    [
                        new PlayListStepReport(1, "shop", PlayListStepStatus.Passed, null, 200, new ServerCheckResult(true, true, true, true, null), null),
                        new PlayListStepReport(2, "mix", PlayListStepStatus.Skipped, "Chaos Goblin mix is not available on Classic 0.97d", 1, null, null),
                        new PlayListStepReport(3, "vault", PlayListStepStatus.Failed, "zen mismatch", 150, new ServerCheckResult(true, true, false, true, "zen client=100 server=200"), "fault.jpg"),
                    ]),
            };
            var findings = new[]
            {
                new PlayListFinding(PlayListJsonReport.SanitizeMessage("step:vault: http://10.0.0.1:5000 mismatch"), 1, started, finished, "fault.jpg", ["err1"]),
            };

            var doc = PlayListRunner.BuildReportDocument(
                "desktop-classic-test",
                "classic",
                new ClientVersion("abc1234", false, "1.0.9"),
                null,
                "Dark Knight",
                12,
                started,
                finished,
                classes,
                findings);

            var jsonPath = PlayListJsonReport.Write(outDir, doc);
            var txtPath = Path.Combine(outDir, "desktop-play-list-summary.txt");
            Assert.That(File.Exists(jsonPath), Is.True);
            Assert.That(File.Exists(txtPath), Is.True);

            var json = File.ReadAllText(jsonPath);
            using var parsed = JsonDocument.Parse(json);
            var root = parsed.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("runId").GetString(), Is.EqualTo("desktop-classic-test"));
                Assert.That(root.GetProperty("mode").GetString(), Is.EqualTo("desktop-player"));
                Assert.That(root.GetProperty("version").GetString(), Is.EqualTo("1.0.9"));
                Assert.That(root.GetProperty("commit").GetString(), Is.EqualTo("abc1234"));
                Assert.That(root.GetProperty("summary").GetProperty("en").GetString(), Does.Contain("1 skipped"));
                Assert.That(root.GetProperty("summary").GetProperty("vi").GetString(), Does.Contain("1 bỏ qua"));
                Assert.That(root.GetProperty("findings")[0].GetProperty("message").GetString(), Does.Not.Contain("10.0.0.1"));
                Assert.That(root.GetProperty("classes")[0].GetProperty("steps")[1].GetProperty("status").GetString(), Is.EqualTo("skipped"));
            });

            var hubJson = JsonSerializer.Serialize(PlayListJsonReport.BuildHubReport(doc));
            Assert.That(hubJson, Does.Not.Contain("screenshot"));
            Assert.That(hubJson, Does.Not.Contain("consoleErrors"));
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }
        }
    }
}
