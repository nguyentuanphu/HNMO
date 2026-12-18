// <copyright file="SeasonAdmissionServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Failing-first TDD tests for <see cref="SeasonAdmissionService"/>, S6.3 background exclusion from counts &amp; Hub reports,
/// Ed25519 Hub-link verification, grandfathered host preservation, and Arena dependency enforcement.
/// </summary>
[TestFixture]
public sealed class SeasonAdmissionServiceTests
{
    private const string MachineId = "machine-admission-test";
    private const string LegacyMachineId = "legacy-admission-test";
    private const string FolderCode = "folder-admission-test";

    [Test]
    public void UnlinkedHostAllowsAnySinglePlayableSeasonIncludingS9OrClassicWithoutCountingAdminPanel()
    {
        var dir = CreateTempSaveDir();
        try
        {
            var service = CreateUnlinkedService(dir);

            var s6Only = new HostSettings { SeasonSixEnabled = true };
            var s9Only = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true };
            var classicOnly = new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true };

            var d6 = service.EvaluateSave(s6Only, null);
            var d9 = service.EvaluateSave(s9Only, null);
            var dClassic = service.EvaluateSave(classicOnly, null);
            var dStartS9 = service.EvaluateStart(s9Only, HnmoSeasonInstance.SeasonNine);
            var dStartClassic = service.EvaluateStart(classicOnly, HnmoSeasonInstance.Classic);

            Assert.Multiple(() =>
            {
                Assert.That(d6.Allowed, Is.True);
                Assert.That(d6.EnabledCount, Is.EqualTo(1));

                Assert.That(d9.Allowed, Is.True, "S9-only with S6 AdminPanel background counts as 1 season");
                Assert.That(d9.EnabledCount, Is.EqualTo(1));
                Assert.That(dStartS9.Allowed, Is.True);

                Assert.That(dClassic.Allowed, Is.True, "Classic-only with S6 AdminPanel background counts as 1 season");
                Assert.That(dClassic.EnabledCount, Is.EqualTo(1));
                Assert.That(dStartClassic.Allowed, Is.True);
            });
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Test]
    public void UnlinkedHostBlocksMultiSeasonAndRejectsZeroSeasonsOrSoloArena()
    {
        var dir = CreateTempSaveDir();
        try
        {
            var service = CreateUnlinkedService(dir);

            var none = new HostSettings { SeasonSixEnabled = false };
            var s6AndS9 = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true };
            var s9AndClassic = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, ClassicEnabled = true };
            var arenaOnly = new HostSettings { SeasonSixEnabled = false, ArenaEnabled = true };
            var arenaWithS9Only = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, ArenaEnabled = true };

            Assert.Multiple(() =>
            {
                var rNone = service.EvaluateSave(none, null);
                Assert.That(rNone.Allowed, Is.False);
                Assert.That(rNone.ReasonKey, Is.EqualTo("atLeastOneSeason"));

                var rMulti = service.EvaluateSave(s6AndS9, null);
                Assert.That(rMulti.Allowed, Is.False);
                Assert.That(rMulti.ReasonKey, Is.EqualTo("hubLinkRequiredForMultiSeason"));
                Assert.That(rMulti.MaxAllowed, Is.EqualTo(1));
                Assert.That(rMulti.ReasonEn, Does.Contain("Hub"));
                Assert.That(rMulti.ReasonVi, Does.Contain("Hub"));

                Assert.That(service.EvaluateStart(s6AndS9, HnmoSeasonInstance.SeasonNine).Allowed, Is.False);
                Assert.That(service.EvaluateStart(s9AndClassic, HnmoSeasonInstance.Classic).Allowed, Is.False);

                var rArena1 = service.EvaluateSave(arenaOnly, null);
                Assert.That(rArena1.Allowed, Is.False);
                Assert.That(rArena1.ReasonKey, Is.EqualTo("arenaRequiresBoth"));

                Assert.That(service.EvaluateSave(arenaWithS9Only, null).ReasonKey, Is.EqualTo("arenaRequiresBoth"));
            });
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Test]
    public void PaidPlanAndLocalAdminGoogleDoNotUnlockMultiSeasonWithoutVerifiedEd25519HubLink()
    {
        var dir = CreateTempSaveDir();
        try
        {
            var settings = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                AdminGoogleSignInMode = "required",
                AdminGoogleClientId = "test-client-id",
            };

            var service = CreateUnlinkedService(dir);
            Assert.That(service.EvaluateStart(settings, HnmoSeasonInstance.SeasonNine).Allowed, Is.False);

            WriteSignedReceipt(dir, tamperSignature: true);
            var tampered = SeasonAdmissionService.CreateForTests(dir, EphemeralPublicKeyPem(), machineIdProvider: () => MachineId, legacyMachineIdProvider: () => LegacyMachineId, folderCodeProvider: () => FolderCode);
            Assert.That(tampered.EvaluateStart(settings, HnmoSeasonInstance.SeasonNine).Allowed, Is.False);

            var pubPem = WriteSignedReceipt(dir, tamperSignature: false);
            var linked = SeasonAdmissionService.CreateForTests(dir, pubPem, machineIdProvider: () => MachineId, legacyMachineIdProvider: () => LegacyMachineId, folderCodeProvider: () => FolderCode);

            var allFour = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true };
            var decision = linked.EvaluateSave(allFour, null);
            Assert.Multiple(() =>
            {
                Assert.That(decision.Allowed, Is.True);
                Assert.That(decision.EnabledCount, Is.EqualTo(4));
                Assert.That(decision.MaxAllowed, Is.EqualTo(4));
                Assert.That(linked.EvaluateStart(allFour, HnmoSeasonInstance.Classic).Allowed, Is.True);

                var brokenArena = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, ArenaEnabled = true };
                Assert.That(linked.EvaluateSave(brokenArena, null).Allowed, Is.False);
                Assert.That(linked.EvaluateSave(brokenArena, null).ReasonKey, Is.EqualTo("arenaRequiresBoth"));
            });
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Test]
    public void GrandfatheredMultiSeasonHostKeepsRunningAndCanReSaveWithoutBeingBlocked()
    {
        var dir = CreateTempSaveDir();
        try
        {
            var service = CreateUnlinkedService(dir);
            var currentGrandfathered = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                GrandfatheredMultiSeason = true,
            };

            var addingClassic = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ClassicEnabled = true,
                GrandfatheredMultiSeason = true,
            };

            var startDecision = service.EvaluateStart(currentGrandfathered, HnmoSeasonInstance.SeasonNine, new HashSet<string> { "s6" });
            var saveDecision = service.EvaluateSave(currentGrandfathered, currentGrandfathered);
            var expandDecision = service.EvaluateSave(addingClassic, currentGrandfathered);

            Assert.Multiple(() =>
            {
                Assert.That(startDecision.Allowed, Is.True);
                Assert.That(startDecision.IsGrandfathered, Is.True);
                Assert.That(saveDecision.Allowed, Is.True);
                Assert.That(saveDecision.IsGrandfathered, Is.True);
                Assert.That(expandDecision.Allowed, Is.False, "Grandfathered unlinked hosts cannot add newly enabled expansion realms without linking Hub");
                Assert.That(expandDecision.ReasonKey, Is.EqualTo("hubLinkRequiredForMultiSeason"));
            });
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Test]
    public void NonGrandfatheredUnlinkDowngradeRefusesMultiSeasonRestartAndReSaveAndBootFallsBackToPrimary()
    {
        var dir = CreateTempSaveDir();
        try
        {
            var service = CreateUnlinkedService(dir);
            var downgradedMulti = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                GrandfatheredMultiSeason = false,
            };
            var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                HnmoSeasonInstance.SeasonSix,
                HnmoSeasonInstance.SeasonNine,
            };

            var restartS6 = service.EvaluateStart(downgradedMulti, HnmoSeasonInstance.SeasonSix, running);
            var saveUnchanged = service.EvaluateSave(downgradedMulti, downgradedMulti, running);
            var lowerToSingle = service.EvaluateSave(
                new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true },
                downgradedMulti,
                running);
            var bootS6Primary = service.EvaluateBoot(downgradedMulti);
            var bootS9Primary = service.EvaluateBoot(new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ClassicEnabled = true,
            });
            var linkedBoot = service.EvaluateBoot(
                downgradedMulti,
                new HostHubLinkStatus(true, "h@example.test", "acc", ["google"], DateTimeOffset.UtcNow, "ok"));

            Assert.Multiple(() =>
            {
                Assert.That(restartS6.Allowed, Is.False);
                Assert.That(restartS6.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
                Assert.That(saveUnchanged.Allowed, Is.False);
                Assert.That(saveUnchanged.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
                Assert.That(lowerToSingle.Allowed, Is.True);

                Assert.That(bootS6Primary.Decision.Allowed, Is.False);
                Assert.That(bootS6Primary.Decision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
                Assert.That(bootS6Primary.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));

                Assert.That(bootS9Primary.Decision.Allowed, Is.False);
                Assert.That(bootS9Primary.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonNine }));

                Assert.That(linkedBoot.Decision.Allowed, Is.True);
                Assert.That(linkedBoot.PermittedSeasons, Has.Count.EqualTo(3));
            });
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Test]
    public void HostSetupReportHidesSeasonSixWhenSeasonSixDisabled()
    {
        var dir = CreateTempSaveDir();
        try
        {
            var persistence = new InMemoryPersistenceContextProvider();
            var s9Only = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true };
            var classicOnly = new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true };
            var allFour = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true };

            var reportS9 = HostSetupReport.Build([], s9Only, dir);
            var reportClassic = HostSetupReport.Build([], classicOnly, dir);
            var reportAll = HostSetupReport.Build([], allFour, dir);

            static string[] ReadSeasons(JsonObject? obj) =>
                obj?["game"]?["seasons"]?.AsArray().Select(n => n?.GetValue<string>() ?? string.Empty).ToArray() ?? [];

            Assert.Multiple(() =>
            {
                Assert.That(ReadSeasons(reportS9), Is.EqualTo(new[] { "s9" }));
                Assert.That(ReadSeasons(reportClassic), Is.EqualTo(new[] { "classic" }));
                Assert.That(ReadSeasons(reportAll), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
            });
        }
        finally
        {
            Cleanup(dir);
        }
    }

    private static byte[] EphemeralPublicKeyPem()
    {
        using var kp = new TestEd25519KeyPair();
        return kp.PublicPem;
    }

    private static SeasonAdmissionService CreateUnlinkedService(string saveDir) =>
        new(
            saveDir,
            linkStatusReader: () => new HostHubLinkStatus(false, null, null, [], null, "not_linked"),
            machineIdProvider: () => MachineId,
            legacyMachineIdProvider: () => LegacyMachineId,
            folderCodeProvider: () => FolderCode);

    private static byte[] WriteSignedReceipt(string saveDir, bool tamperSignature)
    {
        using var kp = new TestEd25519KeyPair();
        var claims = new JsonObject
        {
            ["v"] = HostLinkVerifier.SupportedVersion,
            ["iss"] = HostLinkVerifier.ExpectedIssuer,
            ["accountId"] = "hub-acc-1",
            ["maskedEmail"] = "ho***@example.test",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = MachineId,
            ["legacyMachine"] = LegacyMachineId,
            ["folder"] = FolderCode,
            ["rev"] = 1,
            ["issuedAtUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        };
        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        var signedBytes = Encoding.UTF8.GetBytes(HostLinkVerifier.DomainPrefix).Concat(payloadBytes).ToArray();
        var sig = kp.Sign(signedBytes);
        if (tamperSignature)
        {
            sig[0] ^= 0xFF;
        }

        var state = new HostAccountLinkState
        {
            Payload = Convert.ToBase64String(payloadBytes),
            Signature = Convert.ToBase64String(sig),
            KeyId = Ed25519Verifier.ComputeKeyId(kp.PublicPem),
            AccountId = "hub-acc-1",
            MaskedEmail = "ho***@example.test",
            AuthMethods = ["google"],
            Machine = MachineId,
            LegacyMachine = LegacyMachineId,
            Folder = FolderCode,
            Revision = 1,
            IssuedAtUtc = DateTimeOffset.UtcNow,
            LinkedAtUtc = DateTimeOffset.UtcNow,
        };

        var root = new JsonObject
        {
            [HostAccountLinkStore.LinkPropertyName] = JsonSerializer.SerializeToNode(state),
        };
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, HubFolderLimits.StateFileName), root.ToJsonString());
        return kp.PublicPem;
    }

    private sealed class TestEd25519KeyPair : IDisposable
    {
        private readonly Ed25519PrivateKeyParameters _private;

        public byte[] PublicPem { get; }

        public TestEd25519KeyPair()
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            AsymmetricCipherKeyPair pair = generator.GenerateKeyPair();
            this._private = (Ed25519PrivateKeyParameters)pair.Private;
            using var writer = new StringWriter();
            new PemWriter(writer).WriteObject(pair.Public);
            writer.Flush();
            this.PublicPem = Encoding.ASCII.GetBytes(writer.ToString());
        }

        public byte[] Sign(byte[] message)
        {
            var signer = new Ed25519Signer();
            signer.Init(true, this._private);
            signer.BlockUpdate(message, 0, message.Length);
            return signer.GenerateSignature();
        }

        public void Dispose()
        {
        }
    }

    private static string CreateTempSaveDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-admission-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Cleanup(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }
}
