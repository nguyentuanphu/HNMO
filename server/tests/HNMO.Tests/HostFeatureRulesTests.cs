// <copyright file="HostFeatureRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>Tests for <see cref="HostFeatureRules"/>.</summary>
[TestFixture]
public class HostFeatureRulesTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A linked host has every function and no limit of its own.</summary>
    [Test]
    public void LinkedHostHasEverything()
    {
        var rules = new HostFeatureRules(isLinked: true, noticeEndsUtc: null, Now);

        Assert.That(HostFeatureRules.All.Where(f => !rules.IsAllowed(f.Key)), Is.Empty);
        Assert.That(rules.PlayerLimit, Is.Null);
        Assert.That(rules.BotLimit, Is.Null);
    }

    /// <summary>A new host without a linked account has the agreed set.</summary>
    [Test]
    public void NewOfflineHostHasTheAgreedSet()
    {
        var rules = new HostFeatureRules(isLinked: false, noticeEndsUtc: null, Now);

        Assert.That(
            HostFeatureRules.All.Where(f => rules.IsAllowed(f.Key)).Select(f => f.Key),
            Is.EquivalentTo(new[] { "tailscale", "phone-play", "rates", "own-events", "gifts", "bots", "admin-team", "castle-siege", "guild-war" }));
        Assert.That(rules.PlayerLimit, Is.EqualTo(3));
        Assert.That(rules.BotLimit, Is.EqualTo(10));
    }

    /// <summary>A server which already existed keeps everything until the notice time is over, and not a moment longer.</summary>
    [Test]
    public void NoticeTimeKeepsEverythingUntilItEnds()
    {
        var before = new HostFeatureRules(false, Now.AddSeconds(1), Now);
        var after = new HostFeatureRules(false, Now, Now);

        Assert.That(before.IsNoticeTime, Is.True);
        Assert.That(before.IsAllowed(HostFeatureKeys.CashShop), Is.True);
        Assert.That(before.PlayerLimit, Is.Null);
        Assert.That(after.IsNoticeTime, Is.False);
        Assert.That(after.IsAllowed(HostFeatureKeys.CashShop), Is.False);
        Assert.That(after.PlayerLimit, Is.EqualTo(3));
    }

    /// <summary>The switch of the single host goes before the one of its kind, in both directions, also in the notice time.</summary>
    /// <param name="isLinked">Whether the host is linked.</param>
    /// <param name="forKind">The switch of the kind.</param>
    /// <param name="forHost">The switch of the host.</param>
    [Test]
    public void SwitchOfTheHostGoesFirst([Values] bool isLinked, [Values] bool forKind, [Values] bool forHost)
    {
        var kind = Switch(HostFeatureKeys.Vip, forKind) with { PlayerLimit = 5, BotLimit = 20 };
        var host = Switch(HostFeatureKeys.Vip, forHost) with { PlayerLimit = 0, BotLimit = 40 };

        Assert.That(new HostFeatureRules(isLinked, null, Now, kind).IsAllowed(HostFeatureKeys.Vip), Is.EqualTo(forKind));
        Assert.That(new HostFeatureRules(isLinked, null, Now, kind).PlayerLimit, Is.EqualTo(5));

        foreach (var end in new DateTimeOffset?[] { null, Now.AddDays(1) })
        {
            var rules = new HostFeatureRules(isLinked, end, Now, kind, host);
            Assert.That(rules.IsAllowed(HostFeatureKeys.Vip), Is.EqualTo(forHost));
            Assert.That(rules.PlayerLimit, Is.Zero);
            Assert.That(rules.BotLimit, Is.EqualTo(40));
        }
    }

    /// <summary>A key which isn't in the catalogue is an error of the program and neither opens nor locks anything.</summary>
    [Test]
    public void UnknownKeyThrows()
        => Assert.Throws<ArgumentException>(() => new HostFeatureRules(true, null, Now).IsAllowed("cashshop"));

    /// <summary>Every key is in the catalogue, once.</summary>
    [Test]
    public void EveryKeyIsInTheCatalogue()
    {
        var keys = typeof(HostFeatureKeys).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!);

        Assert.That(HostFeatureRules.All.Select(f => f.Key), Is.EquivalentTo(keys));
        Assert.That(HostFeatureRules.All.Count, Is.EqualTo(36));
    }

    /// <summary>Every one of the 36 keys in <see cref="HostFeatureKeys"/> has at least one reader in server or launcher code.</summary>
    [Test]
    public void EveryKeyHasAServerOrLauncherReader()
    {
        var root = FindRepoRoot();
        var searchDirs = new[]
        {
            Path.Combine(root, "server", "src"),
            Path.Combine(root, "client", "web", "bridge"),
        };

        var files = searchDirs
            .Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(p =>
            {
                var norm = p.Replace('\\', '/');
                return !norm.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    && !norm.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    && !norm.EndsWith("/HostFeatureKeys.cs", StringComparison.OrdinalIgnoreCase)
                    && !norm.EndsWith("/HostFeatureRules.cs", StringComparison.OrdinalIgnoreCase);
            })
            .Select(File.ReadAllText)
            .ToArray();

        var fieldNames = typeof(HostFeatureKeys)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => f.Name)
            .ToArray();

        Assert.That(fieldNames.Length, Is.EqualTo(36));
        var missing = fieldNames
            .Where(name => !files.Any(text => text.Contains($"HostFeatureKeys.{name}", StringComparison.Ordinal)))
            .ToArray();
        Assert.That(missing, Is.Empty, $"HostFeatureKeys with no server/launcher reader: {string.Join(", ", missing)}");
    }

    /// <summary><c>several-seasons</c> admission: linked = on, not linked = off, host switch wins, and running seasons stay while new start is refused with EN + VI.</summary>
    [Test]
    public void SeveralSeasons_AdmissionRespectsHostSwitch_AndOnlyRefusesNewStartWithEnViReason()
    {
        var proposed = new HNMO.Interfaces.HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
        };
        var linked = new HNMO.Interfaces.HostHubLinkStatus(true, "a@example.com", "acct-1", ["google"], Now, "linked");
        var unlinked = new HNMO.Interfaces.HostHubLinkStatus(false, null, null, [], null, "not_linked");

        // Linked = on by default; unlinked = off by default.
        Assert.That(SeasonAdmissionService.EvaluateAdmission(proposed, proposed, isStart: true, "s9", null, linked, severalSeasonsAllowed: true).Allowed, Is.True);
        var unlinkedDecision = SeasonAdmissionService.EvaluateAdmission(proposed, proposed, isStart: true, "s9", null, unlinked, severalSeasonsAllowed: false);
        Assert.That(unlinkedDecision.Allowed, Is.False);

        // Host switch wins: unlinked + host ON => allowed; linked + host OFF => new start refused with EN + VI reason.
        Assert.That(SeasonAdmissionService.EvaluateAdmission(proposed, proposed, isStart: true, "s9", null, unlinked, severalSeasonsAllowed: true).Allowed, Is.True);

        var proposedWithClassic = new HNMO.Interfaces.HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true, ClassicEnabled = true };
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "s6", "s9" };
        var hostOffStart = SeasonAdmissionService.EvaluateAdmission(proposedWithClassic, proposedWithClassic, isStart: true, "classic", running, linked, severalSeasonsAllowed: false);
        Assert.That(hostOffStart.Allowed, Is.False);
        Assert.That(hostOffStart.ReasonKey, Is.EqualTo(SeasonAdmissionService.SeveralSeasonsDisabledErrorKey));
        Assert.That(hostOffStart.ReasonEn, Does.Contain("several seasons").IgnoreCase);
        Assert.That(hostOffStart.ReasonVi, Does.Contain("nhiều season").IgnoreCase);

        // Single-season start remains allowed even when several-seasons is off.
        var single = new HNMO.Interfaces.HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false };
        Assert.That(SeasonAdmissionService.EvaluateAdmission(single, single, isStart: true, "s6", null, linked, severalSeasonsAllowed: false).Allowed, Is.True);
    }

    /// <summary>
    /// Linked host (including grandfathered) with several-seasons switched off by the Hub:
    /// unattended boot starts only 1 primary season and surfaces EN/VI reason; unlinked + ON allows multi-season.
    /// </summary>
    [Test]
    public void SeveralSeasons_BootAndSharedRules_EnforceHostSwitchAndGrandfatheredLimit()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-several-seasons-").FullName;
        try
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            var privateKey = (Ed25519PrivateKeyParameters)generator.GenerateKeyPair().Private;
            var der = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(privateKey.GeneratePublicKey()).GetDerEncoded();
            var pubPem = Encoding.ASCII.GetBytes($"-----BEGIN PUBLIC KEY-----\n{Convert.ToBase64String(der)}\n-----END PUBLIC KEY-----\n");

            const string machineId = "0123456789ABCDEF";
            JsonObject SignPolicy(bool severalSeasonsOn)
            {
                var hostRules = new JsonObject
                {
                    ["host"] = new JsonObject
                    {
                        ["features"] = new JsonObject { [HostFeatureKeys.SeveralSeasons] = severalSeasonsOn },
                    },
                };
                var claims = new JsonObject
                {
                    ["version"] = 1,
                    ["machine"] = machineId,
                    ["enforceFeatureGates"] = false,
                    ["globalDisable"] = new JsonArray(),
                    ["enabledFeatures"] = new JsonArray(),
                    ["disabledFeatures"] = new JsonArray(),
                    ["revision"] = 1,
                    ["issuedAt"] = Now.ToString("O"),
                    ["expiresAt"] = Now.AddDays(14).ToString("O"),
                    ["hostRules"] = hostRules,
                };
                var payload = Encoding.UTF8.GetBytes(claims.ToJsonString());
                byte[] input = [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payload];
                var signer = new Ed25519Signer();
                signer.Init(true, privateKey);
                signer.BlockUpdate(input, 0, input.Length);
                claims["payload"] = Convert.ToBase64String(payload);
                claims["signature"] = Convert.ToBase64String(signer.GenerateSignature());
                return claims;
            }

            void WritePolicy(bool severalSeasonsOn)
            {
                var doc = new JsonObject { ["FeaturePolicy"] = SignPolicy(severalSeasonsOn) };
                File.WriteAllText(Path.Combine(tempDir, "developer-hub.json"), doc.ToJsonString());
            }

            var linked = new HostHubLinkStatus(true, "h***@example.com", "acct-1", ["google"], Now, "linked");
            var unlinked = new HostHubLinkStatus(false, null, null, [], null, "not_linked");
            var multiSettings = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ClassicEnabled = true,
                GrandfatheredMultiSeason = true,
                VerifiedGrandfatheredSeasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "s6", "s9", "classic" },
            };

            // 1. Linked host, Hub switches several-seasons OFF -> reboot (EvaluateBoot) allows ONLY 1 primary season even if grandfathered.
            WritePolicy(severalSeasonsOn: false);
            var admission = SeasonAdmissionService.CreateForTests(
                tempDir,
                pubPem,
                linkStatusReader: () => linked,
                machineIdProvider: () => machineId,
                legacyMachineIdProvider: () => string.Empty);

            var bootPlan = admission.EvaluateBoot(multiSettings, linked);
            Assert.That(bootPlan.Decision.Allowed, Is.False);
            Assert.That(bootPlan.Decision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey));
            Assert.That(bootPlan.Decision.ReasonEn, Is.EqualTo(SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn));
            Assert.That(bootPlan.Decision.ReasonVi, Is.EqualTo(SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi));
            Assert.That(bootPlan.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));

            // Shared rule respects injected machineId + publicKey and denies secondary seasons when linked + OFF (even grandfathered).
            Assert.That(SavedHostRules.IsSeveralSeasonsAllowed(tempDir, isLinked: true, Now, machineId, string.Empty, pubPem), Is.False);
            Assert.That(HostSettingsValidator.ValidateRealmCombination(multiSettings, isHubLinked: true, severalSeasonsAllowed: false)
                .Select(e => e.Key), Does.Contain(SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey));
            Assert.That(SeasonAdmissionRules.IsSeasonSwitchDisabled(
                new HostSettings { SeasonSixEnabled = true }, HnmoSeasonInstance.SeasonNine, isHubLinked: true, severalSeasonsAllowed: false), Is.True);

            // 2. Unlinked host, Hub switches several-seasons ON -> boot allows all configured seasons, validator & switch allow it.
            WritePolicy(severalSeasonsOn: true);
            var unlinkedBoot = admission.EvaluateBoot(multiSettings, unlinked);
            Assert.That(unlinkedBoot.Decision.Allowed, Is.True);
            Assert.That(unlinkedBoot.PermittedSeasons, Is.EquivalentTo(new[] { "s6", "s9", "classic" }));
            Assert.That(SavedHostRules.IsSeveralSeasonsAllowed(tempDir, isLinked: false, Now, machineId, string.Empty, pubPem), Is.True);
            Assert.That(HostSettingsValidator.ValidateRealmCombination(multiSettings, isHubLinked: false, severalSeasonsAllowed: true), Is.Empty);
            Assert.That(SeasonAdmissionRules.IsSeasonSwitchDisabled(
                new HostSettings { SeasonSixEnabled = true }, HnmoSeasonInstance.SeasonNine, isHubLinked: false, severalSeasonsAllowed: true), Is.False);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    /// <summary>
    /// A signed Hub policy with <c>developerMachine: true</c> and all host features enabled (including
    /// <see cref="HostFeatureKeys.SeveralSeasons"/>) opens all four realms including Arena with no Google/Hub link.
    /// </summary>
    [Test]
    public void DeveloperMachineSignedPolicy_AllowsAllFourRealmsAndArenaWithoutHubLink()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-dev-point1-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            var privateKey = (Ed25519PrivateKeyParameters)generator.GenerateKeyPair().Private;
            var der = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(privateKey.GeneratePublicKey()).GetDerEncoded();
            var pubPem = Encoding.ASCII.GetBytes($"-----BEGIN PUBLIC KEY-----\n{Convert.ToBase64String(der)}\n-----END PUBLIC KEY-----\n");

            const string machineId = "0123456789ABCDEF";
            var allFeatures = new JsonObject();
            foreach (var feature in HostFeatureRules.All)
            {
                allFeatures[feature.Key] = true;
            }

            var claims = new JsonObject
            {
                ["version"] = 1,
                ["machine"] = machineId,
                ["enforceFeatureGates"] = false,
                ["globalDisable"] = new JsonArray(),
                ["enabledFeatures"] = new JsonArray(),
                ["disabledFeatures"] = new JsonArray(),
                ["revision"] = 1,
                ["issuedAt"] = Now.ToString("O"),
                ["expiresAt"] = Now.AddDays(14).ToString("O"),
                ["folderLimitEnforced"] = false,
                ["developerMachine"] = true,
                ["hostRules"] = new JsonObject
                {
                    ["host"] = new JsonObject { ["features"] = allFeatures },
                },
            };
            var payload = Encoding.UTF8.GetBytes(claims.ToJsonString());
            byte[] input = [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payload];
            var signer = new Ed25519Signer();
            signer.Init(true, privateKey);
            signer.BlockUpdate(input, 0, input.Length);
            claims["payload"] = Convert.ToBase64String(payload);
            claims["signature"] = Convert.ToBase64String(signer.GenerateSignature());

            var doc = new JsonObject { ["FeaturePolicy"] = claims };
            File.WriteAllText(Path.Combine(tempDir, "developer-hub.json"), doc.ToJsonString());

            var unlinked = new HostHubLinkStatus(false, null, null, [], null, "not_linked");
            var allFourWithArena = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            };

            Assert.That(SavedHostRules.IsSeveralSeasonsAllowed(tempDir, isLinked: false, Now, machineId, string.Empty, pubPem), Is.True);
            var rules = SavedHostRules.ReadForAdmission(tempDir, isLinked: false, Now, machineId, string.Empty, pubPem);
            Assert.That(HostFeatureRules.All.All(f => rules.IsAllowed(f.Key)), Is.True);

            var admission = SeasonAdmissionService.CreateForTests(
                tempDir,
                pubPem,
                linkStatusReader: () => unlinked,
                machineIdProvider: () => machineId,
                legacyMachineIdProvider: () => string.Empty);

            var proposed = admission.EvaluateSave(allFourWithArena, current: null, overrideLinkStatus: unlinked);
            Assert.That(proposed.Allowed, Is.True);
            Assert.That(proposed.EnabledCount, Is.EqualTo(4));
            Assert.That(proposed.MaxAllowed, Is.EqualTo(4));

            var arenaStart = admission.EvaluateStart(allFourWithArena, targetSeason: HnmoSeasonInstance.Arena, overrideLinkStatus: unlinked);
            Assert.That(arenaStart.Allowed, Is.True);

            var bootPlan = admission.EvaluateBoot(allFourWithArena, unlinked);
            Assert.That(bootPlan.Decision.Allowed, Is.True);
            Assert.That(bootPlan.PermittedSeasons, Is.EquivalentTo(new[] { "s6", "s9", "arena", "classic" }));
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server", "src"))
                && Directory.Exists(Path.Combine(dir.FullName, "client", "web", "bridge")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate HNMO repo root from test directory.");
    }

    private static HostFeatureSwitches Switch(string key, bool isOn) => new(new Dictionary<string, bool> { [key] = isOn });
}
