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
            var arenaWithS6Only = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = true };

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
                Assert.That(rArena1.ReasonEn, Is.EqualTo("Arena needs one other season on: Season 6.3, Season 9 or Classic."));
                Assert.That(rArena1.ReasonVi, Is.EqualTo("Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));

                var rArenaS9Unlinked = service.EvaluateSave(arenaWithS9Only, null);
                Assert.That(rArenaS9Unlinked.Allowed, Is.False);
                Assert.That(rArenaS9Unlinked.ReasonKey, Is.EqualTo("hubLinkRequiredForMultiSeason"));

                var rArenaS6Unlinked = service.EvaluateSave(arenaWithS6Only, null);
                Assert.That(rArenaS6Unlinked.Allowed, Is.False);
                Assert.That(rArenaS6Unlinked.ReasonKey, Is.EqualTo("hubLinkRequiredForMultiSeason"));

                var arenaWithClassic = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = true };
                var rArenaClassicUnlinked = service.EvaluateSave(arenaWithClassic, null);
                Assert.That(rArenaClassicUnlinked.Allowed, Is.False);
                Assert.That(rArenaClassicUnlinked.ReasonKey, Is.EqualTo("hubLinkRequiredForMultiSeason"));
            });
        }
        finally
        {
            Cleanup(dir);
        }
    }

    /// <summary>The state file is held at the start for a moment: a linked host still gets all its seasons.</summary>
    [Test]
    public void AHeldStateFileAtTheStartDoesNotTakeSeasonsAway()
    {
        var dir = CreateTempSaveDir();
        var wait = SeasonAdmissionService.StartReadWait;
        SeasonAdmissionService.StartReadWait = TimeSpan.Zero;
        try
        {
            var reads = 0;
            var service = SeasonAdmissionService.CreateForTests(dir, null, () => ++reads % 4 == 0
                ? new HostHubLinkStatus(true, "a***@example.com", "acc", ["google"], DateTimeOffset.UtcNow, "Valid")
                : new HostHubLinkStatus(false, null, null, [], null, HostAccountLinkStore.UnreadableReason));
            var settings = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true, ClassicEnabled = true };

            Assert.That(service.EvaluateStart(settings, HnmoSeasonInstance.SeasonNine).Allowed, Is.True);
            Assert.That(service.EvaluateBoot(settings).PermittedSeasons, Has.Count.EqualTo(3));
        }
        finally
        {
            SeasonAdmissionService.StartReadWait = wait;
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

                var arenaAlone = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = false };
                var arenaAloneDecision = linked.EvaluateSave(arenaAlone, null);
                Assert.That(arenaAloneDecision.Allowed, Is.False);
                Assert.That(arenaAloneDecision.ReasonKey, Is.EqualTo("arenaRequiresBoth"));
                Assert.That(arenaAloneDecision.ReasonEn, Is.EqualTo("Arena needs one other season on: Season 6.3, Season 9 or Classic."));
                Assert.That(arenaAloneDecision.ReasonVi, Is.EqualTo("Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));

                var arenaWithS9Only = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = false };
                var arenaS9Decision = linked.EvaluateSave(arenaWithS9Only, null);
                Assert.That(arenaS9Decision.Allowed, Is.True);
                Assert.That(arenaS9Decision.EnabledCount, Is.EqualTo(2));
                Assert.That(linked.EvaluateStart(arenaWithS9Only, HnmoSeasonInstance.Arena).Allowed, Is.True);

                var arenaWithS6Only = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = false };
                var arenaS6Decision = linked.EvaluateSave(arenaWithS6Only, null);
                Assert.That(arenaS6Decision.Allowed, Is.True);
                Assert.That(arenaS6Decision.EnabledCount, Is.EqualTo(2));
                Assert.That(linked.EvaluateStart(arenaWithS6Only, HnmoSeasonInstance.Arena).Allowed, Is.True);

                var arenaWithClassic = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = true };
                var arenaClassicDecision = linked.EvaluateSave(arenaWithClassic, null);
                Assert.That(arenaClassicDecision.Allowed, Is.True);
                Assert.That(arenaClassicDecision.EnabledCount, Is.EqualTo(2));
                Assert.That(linked.EvaluateStart(arenaWithClassic, HnmoSeasonInstance.Arena).Allowed, Is.True);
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
        var sealDir = CreateTempSaveDir();
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine];
        try
        {
            var settingsPath = Path.Combine(dir, HostSettingsStore.FileName);
            File.WriteAllText(settingsPath, """{"seasonNineEnabled":true,"arenaEnabled":false}""");
            var currentGrandfathered = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(currentGrandfathered.VerifiedGrandfatheredSeasons, Is.EquivalentTo(new[] { "s6", "s9" }));

            var service = CreateUnlinkedService(dir);
            var addingClassic = currentGrandfathered.CloneAdmissionSnapshot();
            addingClassic.ClassicEnabled = true;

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
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
            GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
            Cleanup(sealDir);
            Cleanup(dir);
        }
    }

    [Test]
    public void GrandfatherFlagTamperingOrDeletedSeasonSixAfterSealIsRejected()
    {
        var dir = CreateTempSaveDir();
        var sealDir = CreateTempSaveDir();
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ => [];
        try
        {
            var service = CreateUnlinkedService(dir);
            var settingsPath = Path.Combine(dir, HostSettingsStore.FileName);

            // 1. Fresh 1.0.8 host hand-edits grandfatheredMultiSeason=true + seasons in JSON -> must NEVER unlock multi-season.
            File.WriteAllText(
                settingsPath,
                """{"seasonSixEnabled":true,"seasonNineEnabled":true,"grandfatheredMultiSeason":true,"grandfatheredVersion":1,"grandfatheredSeasons":["s6","s9"],"grandfatheredSignature":"deadbeef"}""");
            var handEdited = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(handEdited.GrandfatheredMultiSeason, Is.False);
            Assert.That(handEdited.VerifiedGrandfatheredSeasons, Is.Null);
            var handEditedStart = service.EvaluateStart(handEdited, HnmoSeasonInstance.SeasonNine, new HashSet<string> { "s6" });
            Assert.That(handEditedStart.Allowed, Is.False);
            Assert.That(handEditedStart.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));

            // 2. After 1.0.8 seal is written, hand-deleting seasonSixEnabled and adding classicEnabled/s9 must NOT migrate into grandfathering.
            File.WriteAllText(settingsPath, """{"seasonNineEnabled":true,"arenaEnabled":false}""");
            var tamperedPostSeal = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(tamperedPostSeal.GrandfatheredMultiSeason, Is.False);
            Assert.That(service.EvaluateStart(tamperedPostSeal, HnmoSeasonInstance.SeasonNine, new HashSet<string> { "s6" }).Allowed, Is.False);

            // 3. Even tampering a genuine sealed grandfather file by expanding seasons clears grandfathering.
            var sealedDir = CreateTempSaveDir();
            var sealedStoreDir = CreateTempSaveDir();
            GrandfatherSealStore.StoreDirectoryOverrideForTests = sealedStoreDir;
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine];
            try
            {
                var sealedPath = Path.Combine(sealedDir, HostSettingsStore.FileName);
                File.WriteAllText(sealedPath, """{"seasonNineEnabled":true}""");
                var genuine = HostSettingsStore.TryLoad(sealedPath)!;
                Assert.That(genuine.GrandfatheredMultiSeason, Is.True);
                HostSettingsStore.Save(sealedPath, genuine);

                var jsonNode = JsonNode.Parse(File.ReadAllText(sealedPath))!.AsObject();
                jsonNode["grandfatheredSeasons"] = new JsonArray("s6", "s9", "arena");
                jsonNode["arenaEnabled"] = true;
                File.WriteAllText(sealedPath, jsonNode.ToJsonString());

                var expandedTamper = HostSettingsStore.TryLoad(sealedPath)!;
                Assert.That(expandedTamper.VerifiedGrandfatheredSeasons, Is.EquivalentTo(new[] { "s6", "s9" }));
                Assert.That(service.EvaluateStart(expandedTamper, HnmoSeasonInstance.Arena, new HashSet<string> { "s6", "s9" }).Allowed, Is.False);
            }
            finally
            {
                Cleanup(sealedStoreDir);
                Cleanup(sealedDir);
            }
        }
        finally
        {
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
            GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
            Cleanup(sealDir);
            Cleanup(dir);
        }
    }

    [Test]
    public void GrandfatheredHostCanReEnableTemporarilyDisabledGrandfatheredSeason()
    {
        var dir = CreateTempSaveDir();
        var sealDir = CreateTempSaveDir();
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine];
        try
        {
            var settingsPath = Path.Combine(dir, HostSettingsStore.FileName);
            File.WriteAllText(settingsPath, """{"seasonNineEnabled":true,"arenaEnabled":false}""");
            var sealedCurrent = HostSettingsStore.TryLoad(settingsPath)!;
            HostSettingsStore.Save(settingsPath, sealedCurrent);

            // Temporarily disable S9 and save, then re-enable S9 later -> allowed within sealed set, while Classic remains denied.
            sealedCurrent.SeasonNineEnabled = false;
            HostSettingsStore.Save(settingsPath, sealedCurrent);
            var reloadedDisabled = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(reloadedDisabled.VerifiedGrandfatheredSeasons, Is.EquivalentTo(new[] { "s6", "s9" }));

            var reEnableS9 = reloadedDisabled.CloneAdmissionSnapshot();
            reEnableS9.SeasonNineEnabled = true;

            var enableClassicInstead = reloadedDisabled.CloneAdmissionSnapshot();
            enableClassicInstead.SeasonNineEnabled = false;
            enableClassicInstead.ClassicEnabled = true;

            var service = CreateUnlinkedService(dir);
            var s9Decision = service.EvaluateSave(reEnableS9, reloadedDisabled);
            var classicDecision = service.EvaluateSave(enableClassicInstead, reloadedDisabled);

            Assert.Multiple(() =>
            {
                Assert.That(s9Decision.Allowed, Is.True);
                Assert.That(classicDecision.Allowed, Is.False);
                Assert.That(classicDecision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            });
        }
        finally
        {
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
            GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
            Cleanup(sealDir);
            Cleanup(dir);
        }
    }

    [Test]
    public void SecondarySelfCheckIsPlayableSeasonAndInvalidEnvironmentSeasonAreEnforced()
    {
        var unlinkedMulti = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(unlinkedMulti, HnmoSeasonInstance.SeasonSix, isHubLinked: false), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(unlinkedMulti, HnmoSeasonInstance.SeasonNine, isHubLinked: false), Is.False);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(unlinkedMulti, HnmoSeasonInstance.Arena, isHubLinked: false), Is.False);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(unlinkedMulti, HnmoSeasonInstance.Classic, isHubLinked: false), Is.False);

            Assert.That(HnmoSeasonInstance.IsPlayableSeason(unlinkedMulti, HnmoSeasonInstance.SeasonNine, isHubLinked: true), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(unlinkedMulti, HnmoSeasonInstance.Arena, isHubLinked: true), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(unlinkedMulti, HnmoSeasonInstance.Classic, isHubLinked: true), Is.True);

            var arenaAlone = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = false };
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaAlone, HnmoSeasonInstance.Arena, isHubLinked: true), Is.False);

            var arenaWithS6 = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = true };
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithS6, HnmoSeasonInstance.Arena, isHubLinked: true), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithS6, HnmoSeasonInstance.SeasonSix, isHubLinked: true), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithS6, HnmoSeasonInstance.Arena, isHubLinked: false), Is.False);

            var arenaWithS9 = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, ArenaEnabled = true };
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithS9, HnmoSeasonInstance.Arena, isHubLinked: true), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithS9, HnmoSeasonInstance.SeasonNine, isHubLinked: true), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithS9, HnmoSeasonInstance.Arena, isHubLinked: false), Is.False);

            var arenaWithClassic = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = true };
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithClassic, HnmoSeasonInstance.Arena, isHubLinked: true), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithClassic, HnmoSeasonInstance.Classic, isHubLinked: true), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(arenaWithClassic, HnmoSeasonInstance.Arena, isHubLinked: false), Is.False);

            var classicOnly = new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true };
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(classicOnly, HnmoSeasonInstance.Classic, isHubLinked: false), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(classicOnly, HnmoSeasonInstance.SeasonSix, isHubLinked: false), Is.False);

            Assert.That(HNMO.Startup.Program.TryValidateRequestedSeason("s99", out var err), Is.False);
            Assert.That(err, Does.Contain("s99").And.Contain("s6").And.Contain("classic"));
            Assert.That(HNMO.Startup.Program.TryValidateRequestedSeason(HnmoSeasonInstance.Classic, out _), Is.True);
        });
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

    [Test]
    public void EvaluateStart_EnforcesUnlinkedCapAndGrandfatherSetAgainstUnionWithRunningRealms()
    {
        var dir = CreateTempSaveDir();
        var sealDir = CreateTempSaveDir();
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine];
        try
        {
            var service = CreateUnlinkedService(dir);

            // Unlinked host with S6 still running while SeasonSixEnabled=false and SeasonNineEnabled=true.
            var s9Only = new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = false,
            };
            var runningS6 = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.SeasonSix };
            var unlinkedStart = service.EvaluateStart(s9Only, HnmoSeasonInstance.SeasonNine, runningS6);
            var unlinkedSameSeason = service.EvaluateStart(s9Only, HnmoSeasonInstance.SeasonNine, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.SeasonNine });

            // Grandfathered {s6, s9} host: S6 running + S9 start allowed; Classic running + S6 start denied.
            var settingsPath = Path.Combine(dir, HostSettingsStore.FileName);
            File.WriteAllText(settingsPath, """{"seasonNineEnabled":true,"arenaEnabled":false}""");
            var gf = HostSettingsStore.TryLoad(settingsPath)!;
            var gfStartS9 = gf.CloneAdmissionSnapshot();
            gfStartS9.SeasonSixEnabled = false;
            gfStartS9.SeasonNineEnabled = true;

            var gfStartS6 = gf.CloneAdmissionSnapshot();
            gfStartS6.SeasonSixEnabled = true;
            gfStartS6.SeasonNineEnabled = false;

            var gfAllowed = service.EvaluateStart(gfStartS9, HnmoSeasonInstance.SeasonNine, runningS6);
            var gfDenied = service.EvaluateStart(
                gfStartS6,
                HnmoSeasonInstance.SeasonSix,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.Classic });

            Assert.Multiple(() =>
            {
                Assert.That(unlinkedStart.Allowed, Is.False);
                Assert.That(unlinkedStart.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
                Assert.That(unlinkedSameSeason.Allowed, Is.True);

                Assert.That(gfAllowed.Allowed, Is.True);
                Assert.That(gfAllowed.IsGrandfathered, Is.True);
                Assert.That(gfDenied.Allowed, Is.False);
                Assert.That(gfDenied.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            });
        }
        finally
        {
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
            GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
            Cleanup(sealDir);
            Cleanup(dir);
        }
    }

    /// <summary>
    /// Linux T7: <see cref="HostSetupReport.Build(IReadOnlyList{GameLogic.IGameServerContext}, HostSettings?, string)"/>
    /// queries free disk space using the save folder or nearest existing ancestor rather than <c>Path.GetPathRoot</c> (<c>/</c>).
    /// </summary>
    [Test]
    public void HostSetupReportQueriesTargetDirectoryOrNearestAncestorInsteadOfRoot()
    {
        var dir = CreateTempSaveDir();
        var missingNestedSave = Path.Combine(dir, "missing-parent", "save");
        try
        {
            var probed = new List<string>();
            var settings = new HostSettings();
            var existingReport = HostSetupReport.Build(
                [],
                settings,
                dir,
                queryDir =>
                {
                    probed.Add(queryDir);
                    return 42L * 1073741824L;
                });
            var nestedReport = HostSetupReport.Build(
                [],
                settings,
                missingNestedSave,
                queryDir =>
                {
                    probed.Add(queryDir);
                    return 17L * 1073741824L;
                });
            var liveNestedReport = HostSetupReport.Build([], settings, missingNestedSave);

            Assert.Multiple(() =>
            {
                Assert.That(probed, Has.Count.EqualTo(2));
                Assert.That(probed[0], Is.Not.EqualTo(Path.GetPathRoot(dir)));
                Assert.That(Path.GetFileName(probed[0]), Is.EqualTo(Path.GetFileName(dir)));
                Assert.That(probed[1], Is.Not.EqualTo(Path.GetPathRoot(missingNestedSave)));
                Assert.That(Path.GetFileName(probed[1]), Is.EqualTo(Path.GetFileName(dir)));
                Assert.That(existingReport["system"]?["freeDiskGb"]?.GetValue<double>(), Is.EqualTo(42.0));
                Assert.That(nestedReport["system"]?["freeDiskGb"]?.GetValue<double>(), Is.EqualTo(17.0));
                Assert.That(liveNestedReport["system"]?["freeDiskGb"]?.GetValue<double>(), Is.GreaterThan(0.0));
            });

            Assert.Multiple(() =>
            {
                Assert.That(DiskSpaceHelper.ResolveDriveQueryDirectory(null), Is.Null);
                Assert.That(DiskSpaceHelper.ResolveDriveQueryDirectory("   "), Is.Null);

                var fileTarget = Path.Combine(dir, "sample.txt");
                File.WriteAllText(fileTarget, "ok");
                Assert.That(Path.GetFileName(DiskSpaceHelper.ResolveDriveQueryDirectory(fileTarget)), Is.EqualTo(Path.GetFileName(dir)));

                var symlinkDir = Path.Combine(dir, "save-link");
                var realTarget = Path.Combine(dir, "real-storage");
                Directory.CreateDirectory(realTarget);
                try
                {
                    Directory.CreateSymbolicLink(symlinkDir, realTarget);
                    var resolved = DiskSpaceHelper.ResolveDriveQueryDirectory(Path.Combine(symlinkDir, "nested-new"));
                    Assert.That(Path.GetFileName(resolved), Is.EqualTo("real-storage"));
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    // Unprivileged Windows hosts without Developer Mode cannot create directory symlinks.
                }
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

    [Test]
    public void TurningOffLastVisibleEnabledSeasonWhileOthersAreHiddenIsRefused()
    {
        var dir = CreateTempSaveDir();
        try
        {
            var service = new SeasonAdmissionService(
                dir,
                linkStatusReader: () => new HostHubLinkStatus(true, "ho***@example.test", "acc", ["google"], DateTimeOffset.UtcNow, "Linked"));
            var current = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                HiddenSeasons = [HnmoSeasonInstance.SeasonNine],
            };
            var proposed = current.CloneAdmissionSnapshot();
            proposed.SeasonSixEnabled = false;

            var decision = service.EvaluateSave(proposed, current);
            Assert.Multiple(() =>
            {
                Assert.That(decision.Allowed, Is.False);
                Assert.That(decision.ReasonKey, Is.EqualTo(HostSettings.LastVisibleSeasonErrorKey));
                Assert.That(decision.ReasonEn, Is.EqualTo(HostSettings.LastVisibleSeasonMessageEn));
                Assert.That(decision.ReasonVi, Is.EqualTo(HostSettings.LastVisibleSeasonMessageVi));
            });
        }
        finally
        {
            Cleanup(dir);
        }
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
