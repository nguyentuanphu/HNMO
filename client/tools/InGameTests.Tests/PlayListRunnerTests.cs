using System.Net;
using System.Text;
using System.Text.Json;
using MuMain.Tools.InGameTests.Clients;
using MuMain.Tools.InGameTests.Running;
using MuMain.Tools.InGameTests.Scenarios;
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

    [Test]
    public void AllScenarios_RegistersDeathClosesDialogsAndTravelLatencyScenarios()
    {
        var names = Program.AllScenarios.Select(s => s.Name).ToList();
        Assert.That(names, Is.Unique);

        var death = Program.AllScenarios.OfType<DeathClosesDialogsScenario>().SingleOrDefault();
        var travel = Program.AllScenarios.OfType<TravelLatencyScenario>().SingleOrDefault();

        Assert.Multiple(() =>
        {
            Assert.That(death, Is.Not.Null);
            Assert.That(death!.Name, Is.EqualTo("death-closes-dialogs"));
            Assert.That(death.Category, Is.EqualTo(ScenarioCategory.GameBehaviour));
            Assert.That(death.Roles, Is.EqualTo(new[] { "player", "partner" }));
            Assert.That(death.StepCount, Is.EqualTo(7));

            Assert.That(travel, Is.Not.Null);
            Assert.That(travel!.Name, Is.EqualTo("travel-latency"));
            Assert.That(travel.Category, Is.EqualTo(ScenarioCategory.GameBehaviour));
            Assert.That(travel.Roles, Is.EqualTo(new[] { "wizard", "summoner", "companion" }));
            Assert.That(travel.StepCount, Is.EqualTo(7));
            Assert.That(TravelLatencyScenario.LagDelay, Is.EqualTo(TimeSpan.FromMilliseconds(150)));
        });
    }

    [Test]
    public void RunnerOptions_ParsesStepDelay150AndNewScenarios()
    {
        var tempClient = Path.GetTempFileName();
        try
        {
            var args = new[]
            {
                "--client", tempClient,
                "-t", "150",
                "--scenario", "death-closes-dialogs",
                "--scenario", "travel-latency",
            };

            var parsed = RunnerOptions.Parse(args, out var error);
            Assert.That(parsed, Is.Not.Null, error);
            Assert.Multiple(() =>
            {
                Assert.That(parsed!.StepDelay, Is.EqualTo(TimeSpan.FromMilliseconds(150)));
                Assert.That(parsed.ScenarioNames, Is.EqualTo(new[] { "death-closes-dialogs", "travel-latency" }));
            });
        }
        finally
        {
            File.Delete(tempClient);
        }
    }

    [Test]
    public void ScenarioResult_SkipPreservesReasonAndKeepsRunPassed()
    {
        var scenario = new TravelLatencyScenario();
        var skipped = ScenarioResult.Skip(scenario, "Dark Lord is unavailable on Classic");
        var passed = new ScenarioResult(
            "death-closes-dialogs",
            "dying closes open dialogs",
            ScenarioCategory.GameBehaviour,
            ScenarioStatus.Passed,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(150),
            null,
            []);

        var options = new TestRunOptions("Main.exe", "127.0.0.1", 56901, false, "out", [], Program.AllScenarios);
        var run = new TestRunResult(DateTime.UtcNow, options, [passed, skipped], "report.html");

        Assert.Multiple(() =>
        {
            Assert.That(skipped.Status, Is.EqualTo(ScenarioStatus.Skipped));
            Assert.That(skipped.SkipReason, Is.EqualTo("Dark Lord is unavailable on Classic"));
            Assert.That(run.AllPassed, Is.True);
            Assert.That(run.Count(ScenarioStatus.Passed), Is.EqualTo(1));
            Assert.That(run.Count(ScenarioStatus.Skipped), Is.EqualTo(1));
            Assert.That(run.Count(ScenarioStatus.Failed), Is.EqualTo(0));
        });
    }

    [Test]
    public void TryResolveServerGroupNameFromWebsiteJson_ResolvesLiveGroupNamesAcrossRealms()
    {
        const string json = """
            {
              "worlds": [
                { "worldId": "main", "nameEn": "World 1", "season": "s6", "isOpen": true },
                { "worldId": "s9", "nameEn": "World Alpha", "season": "s9", "isOpen": true }
              ],
              "servers": [
                { "id": 40, "season": "classic", "worldNameEn": "Classic Hub" }
              ]
            }
            """;
        using var doc = JsonDocument.Parse(json);

        Assert.Multiple(() =>
        {
            Assert.That(PlayListRunner.TryResolveServerGroupNameFromWebsiteJson(doc.RootElement, "s6"), Is.EqualTo("World 1"));
            Assert.That(PlayListRunner.TryResolveServerGroupNameFromWebsiteJson(doc.RootElement, "s9"), Is.EqualTo("World Alpha"));
            Assert.That(PlayListRunner.TryResolveServerGroupNameFromWebsiteJson(doc.RootElement, "classic"), Is.EqualTo("Classic Hub"));
            Assert.That(PlayListRunner.TryResolveServerGroupNameFromWebsiteJson(doc.RootElement, "arena"), Is.Null);
        });
    }

    [Test]
    public async Task ResolveServerLabelAsync_QueriesWebsiteApiWithFallbackAndOmitsWhenUnavailable()
    {
        var requestedPaths = new List<string>();
        using var handler = new StubHttpMessageHandler(req =>
        {
            requestedPaths.Add(req.RequestUri!.AbsolutePath);
            if (req.RequestUri.AbsolutePath == "/api/website")
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (req.RequestUri.AbsolutePath == "/website/data")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"worlds":[{"season":"s6","nameEn":"World 1","isOpen":true}]}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);

        var resolved = await PlayListRunner.ResolveServerLabelAsync(http, "http://127.0.0.1:5000/", "s6", CancellationToken.None);
        var unconfigured = await PlayListRunner.ResolveServerLabelAsync(http, null, "s6", CancellationToken.None);
        var missingRealm = await PlayListRunner.ResolveServerLabelAsync(http, "http://127.0.0.1:5000/", "arena", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.EqualTo("World 1"));
            Assert.That(requestedPaths, Does.Contain("/api/website"));
            Assert.That(requestedPaths, Does.Contain("/website/data"));
            Assert.That(unconfigured, Is.Null);
            Assert.That(missingRealm, Is.Null);
        });
    }

    [Test]
    public void BuildLoginPayload_OmitsServerWhenUnresolved()
    {
        var withoutServer = JsonSerializer.SerializeToElement(PlayListRunner.BuildLoginPayload("test6", "secret", null));
        var withServer = JsonSerializer.SerializeToElement(PlayListRunner.BuildLoginPayload("test6", "secret", "World 1"));

        Assert.Multiple(() =>
        {
            Assert.That(withoutServer.TryGetProperty("server", out _), Is.False);
            Assert.That(withoutServer.GetProperty("account").GetString(), Is.EqualTo("test6"));
            Assert.That(withServer.GetProperty("server").GetString(), Is.EqualTo("World 1"));
        });
    }

    [Test]
    public void CharacterMatchesClass_AndCreateCharacterClassIndex_HandleBaseAndEvolvedClasses()
    {
        using var listDoc = JsonDocument.Parse("""
            [
              { "slot": 1, "name": "ElfOne", "class": "Fairy Elf", "base_class": "Fairy Elf" },
              { "slot": 2, "name": "KnightTwo", "class": "Blade Knight", "base_class": "Dark Knight" }
            ]
            """);
        var entries = listDoc.RootElement.EnumerateArray().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(PlayListRunner.CharacterMatchesClass(entries[0], "Fairy Elf"), Is.True);
            Assert.That(PlayListRunner.CharacterMatchesClass(entries[1], "Dark Knight"), Is.True);
            Assert.That(PlayListRunner.CharacterMatchesClass(entries[1], "Dark Wizard"), Is.False);
            Assert.That(PlayListRunner.CreateCharacterClassIndex("Dark Wizard"), Is.EqualTo(0));
            Assert.That(PlayListRunner.CreateCharacterClassIndex("Dark Knight"), Is.EqualTo(1));
            Assert.That(PlayListRunner.CreateCharacterClassIndex("Fairy Elf"), Is.EqualTo(2));
            Assert.That(PlayListRunner.CreateCharacterClassIndex("Magic Gladiator"), Is.EqualTo(3));
            Assert.That(PlayListRunner.CreateCharacterClassIndex("Dark Lord"), Is.EqualTo(4));
            Assert.That(PlayListRunner.CreateCharacterClassIndex("Summoner"), Is.EqualTo(5));
            Assert.That(PlayListRunner.CreateCharacterClassIndex("Rage Fighter"), Is.EqualTo(6));
        });
    }

    [Test]
    public void GameClient_PrepareIsolatedConfig_ForcesEnglishUntranslatedItems()
    {
        var defaultPaths = GameClient.PrepareIsolatedConfig("playlist-s6", null);
        var overrideBase = Path.GetTempFileName();
        string? overrideTemp = null;
        try
        {
            File.WriteAllText(overrideBase, "[Window]\r\nWidth=1920\r\n[Render]\r\nLook=Enhanced\r\n");
            overrideTemp = GameClient.PrepareIsolatedConfig("viewer", overrideBase).TempConfigPath;

            var defaultText = File.ReadAllText(defaultPaths.EffectiveConfigPath);
            var overrideText = File.ReadAllText(overrideTemp);
            var partialUi = GameClient.BuildClientIniText("[UI]\nFont=Tahoma\n[Render]\nLook=Classic\n");
            var explicitUi = GameClient.BuildClientIniText("[UI]\nLocale=vi\nTranslateItemNames=1\n");

            Assert.Multiple(() =>
            {
                Assert.That(defaultText, Does.Contain("[UI]"));
                Assert.That(defaultText, Does.Contain("Locale=en"));
                Assert.That(defaultText, Does.Contain("TranslateItemNames=0"));

                Assert.That(overrideText, Does.Contain("Look=Enhanced"));
                Assert.That(overrideText, Does.Contain("Locale=en"));
                Assert.That(overrideText, Does.Contain("TranslateItemNames=0"));

                Assert.That(partialUi, Does.Contain("Font=Tahoma"));
                Assert.That(partialUi, Does.Contain("Locale=en"));
                Assert.That(partialUi, Does.Contain("TranslateItemNames=0"));

                Assert.That(explicitUi, Does.Contain("Locale=vi"));
                Assert.That(explicitUi, Does.Contain("TranslateItemNames=1"));
            });
        }
        finally
        {
            File.Delete(defaultPaths.TempConfigPath);
            File.Delete(overrideBase);
            if (overrideTemp is not null && File.Exists(overrideTemp))
            {
                File.Delete(overrideTemp);
            }
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
