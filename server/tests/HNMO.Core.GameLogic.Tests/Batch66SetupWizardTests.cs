// <copyright file="Batch66SetupWizardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Net;
using System.Threading;
using HNMO.GameLogic.Administration;

/// <summary>Tests for Topic 1 of Batch #66: quick 3-step / full 5-step setup wizard rules and persistence.</summary>
[TestFixture]
internal sealed class Batch66SetupWizardTests
{
    /// <summary>Mode resolution picks 3-step on first run and 5-step after completion, explicit request, or step jump.</summary>
    [Test]
    public void ModeResolutionAndStepSequencesMatchSpec()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SetupWizardService.ResolveMode(false, false), Is.EqualTo(SetupWizardMode.Quick3Step));
            Assert.That(SetupWizardService.GetSteps(SetupWizardMode.Quick3Step), Is.EqualTo(new[]
            {
                SetupWizardStep.SeasonsAndHub,
                SetupWizardStep.ServerNameAndPresets,
                SetupWizardStep.SafetyAndFinish,
            }));

            Assert.That(SetupWizardService.ResolveMode(true, false), Is.EqualTo(SetupWizardMode.Full5Step));
            Assert.That(SetupWizardService.ResolveMode(false, true), Is.EqualTo(SetupWizardMode.Full5Step));
            Assert.That(SetupWizardService.ResolveMode(false, false, SetupWizardStep.AddressAndEmail), Is.EqualTo(SetupWizardMode.Full5Step));
            Assert.That(SetupWizardService.ResolveMode(false, false, SetupWizardStep.GoogleSignIn), Is.EqualTo(SetupWizardMode.Full5Step));
            Assert.That(SetupWizardService.GetSteps(SetupWizardMode.Full5Step), Has.Count.EqualTo(5));
        });
    }

    /// <summary>Shared checklist handles one-time takeover, atomic save, corrupt backup preservation, and explicit uncheck priority.</summary>
    [Test]
    public void ChecklistTakeoverCorruptionAndCreditedCompletionWorkSafely()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-wizard-test-{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "setup-checklist.json");
        try
        {
            var legacy = new Dictionary<string, IEnumerable<SetupWizardStep>>
            {
                ["s6"] = [SetupWizardStep.SeasonsAndHub],
                ["s9"] = [SetupWizardStep.AddressAndEmail],
            };

            var loaded = SetupWizardService.LoadChecklist(path, legacy, out var corrupt1);
            Assert.Multiple(() =>
            {
                Assert.That(corrupt1, Is.Null);
                Assert.That(loaded.LegacyTakeoverDone, Is.True);
                Assert.That(loaded.CompletedSteps, Does.Contain(nameof(SetupWizardStep.SeasonsAndHub)));
                Assert.That(loaded.CompletedSteps, Does.Contain(nameof(SetupWizardStep.AddressAndEmail)));
                Assert.That(loaded.OutboundEmailEnabled, Is.False);
                Assert.That(loaded.OutboundEmailExpanded, Is.False);
            });

            // Explicit uncheck must not be overridden by auto-credit or a second legacy load.
            SetupWizardService.SetStepChecked(loaded, SetupWizardStep.AddressAndEmail, false);
            SetupWizardService.ApplyCreditedCompletions(loaded, hasCustomServerName: true, hasNonLocalPublicAddress: true, outboundEmailEnabled: true);
            SetupWizardService.SaveChecklist(path, loaded);

            var reloaded = SetupWizardService.LoadChecklist(path, legacy, out _);
            Assert.Multiple(() =>
            {
                Assert.That(reloaded.CompletedSteps, Does.Contain(nameof(SetupWizardStep.ServerNameAndPresets)));
                Assert.That(reloaded.CompletedSteps, Does.Not.Contain(nameof(SetupWizardStep.AddressAndEmail)));
                Assert.That(reloaded.ExplicitlyUncheckedSteps, Does.Contain(nameof(SetupWizardStep.AddressAndEmail)));
            });

            // Corrupt file must be preserved aside without throwing.
            File.WriteAllText(path, "{ broken json !!!");
            var recovered = SetupWizardService.LoadChecklist(path, null, out var corruptPath);
            Assert.Multiple(() =>
            {
                Assert.That(corruptPath, Is.Not.Null.And.Contains(".corrupt-"));
                Assert.That(File.Exists(corruptPath!), Is.True);
                Assert.That(recovered.CompletedSteps, Is.Empty);
            });
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>Step 1 enforces host-computer-only, playable season, S9 data pack, Arena rule, unlinked limit, and Classic auto-play lock.</summary>
    [Test]
    public void SeasonValidationEnforcesAllStep1Rules()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SetupWizardService.ValidateSeasons([SetupSeasonId.Season63], isHostComputer: false, true, true, false).IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateSeasons([SetupSeasonId.Arena], true, true, true, false).IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateSeasons([SetupSeasonId.Season9], true, hasSeason9DataPack: false, true, false).IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateSeasons([SetupSeasonId.Season63, SetupSeasonId.Classic], true, true, isHubLinked: false, wasGrandfathered: false).IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateSeasons([SetupSeasonId.Season63, SetupSeasonId.Classic], true, true, isHubLinked: false, wasGrandfathered: true).IsValid, Is.True);

            var linkedAll = SetupWizardService.ValidateSeasons(
                [SetupSeasonId.Season63, SetupSeasonId.Season9, SetupSeasonId.Classic, SetupSeasonId.Arena],
                isHostComputer: true,
                hasSeason9DataPack: true,
                isHubLinked: true,
                wasGrandfathered: false);
            Assert.That((linkedAll.IsValid, linkedAll.AutoPlayLockedOff), Is.EqualTo((true, true)));
        });
    }

    /// <summary>Bounded Hub link polling stops immediately on every terminal status and respects maxPolls.</summary>
    /// <param name="terminal">Terminal status to return on attempt 2.</param>
    /// <returns>The task.</returns>
    [TestCase(HubLinkPollStatus.Linked)]
    [TestCase(HubLinkPollStatus.Refused)]
    [TestCase(HubLinkPollStatus.Expired)]
    [TestCase(HubLinkPollStatus.Invalid)]
    [TestCase(HubLinkPollStatus.Replay)]
    [TestCase(HubLinkPollStatus.NotFound)]
    [TestCase(HubLinkPollStatus.Error)]
    public async Task HubLinkPollingStopsImmediatelyOnTerminalStatusAsync(HubLinkPollStatus terminal)
    {
        var calls = 0;
        var res = await SetupWizardService.PollHubLinkAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(calls == 2 ? terminal : HubLinkPollStatus.Pending);
            },
            maxPolls: 5,
            delay: TimeSpan.Zero,
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res.Status, Is.EqualTo(terminal));
            Assert.That(res.Attempts, Is.EqualTo(2));
            Assert.That(res.StoppedOnTerminalState, Is.True);
        });
    }

    /// <summary>Step 2 enforces server-name sanitization, placeholder rejection, legacy &gt;40 preservation, and description rules.</summary>
    [Test]
    public void ServerNameAndDescriptionRulesWork()
    {
        var legacyLong = new string('A', 48);
        var doc = new SetupChecklistDocument();

        Assert.Multiple(() =>
        {
            Assert.That(SetupWizardService.ValidateServerName("  \u202EVal\u0007oria MU  ").NormalizedValue, Is.EqualTo("Valoria MU"));
            Assert.That(SetupWizardService.ValidateServerName("ab").IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateServerName("HNMO Server").IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateServerName("Bad<Name>").IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateServerName(new string('X', 41)).IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateServerName(legacyLong, existingSavedName: legacyLong).IsValid, Is.True);

            Assert.That(SetupWizardService.ValidateDescription(null).IsValid, Is.True);
            Assert.That(SetupWizardService.ValidateDescription("<b>hi</b>").IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateDescription("ok\nno").IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateDescription(new string('d', 201)).IsValid, Is.False);

            // Cannot skip or finish without a saved custom server name.
            Assert.That(SetupWizardService.CanSkipOrFinishServerNameStep(doc), Is.False);
            Assert.That(SetupWizardService.CompleteWizard(doc), Is.False);

            doc.CustomServerName = "Valoria MU";
            Assert.That(SetupWizardService.CanSkipOrFinishServerNameStep(doc), Is.True);
        });
    }

    /// <summary>Difficulty presets queue once in 3-step (auto-skipping safely), require confirmation in 5-step, and reset dropdown.</summary>
    [Test]
    public void DifficultyPresetsFollowQuickAndFullModeRules()
    {
        var doc = new SetupChecklistDocument();

        var queued = SetupWizardService.ApplyPresetSelection(doc, SetupWizardMode.Quick3Step, SetupSeasonId.Season63, SetupDifficultyPreset.Medium, false, false);
        var consumedSkip = SetupWizardService.ConsumePendingPresetOnFirstLoad(doc, SetupSeasonId.Season63, seasonHasRealCharacters: true, ratesAlreadyChanged: false);
        var skipReasonRecorded = doc.PresetSkipReasons.TryGetValue("Season63", out var recordedReason) ? recordedReason : null;

        var skipRates = SetupWizardService.ApplyPresetSelection(doc, SetupWizardMode.Quick3Step, SetupSeasonId.Season9, SetupDifficultyPreset.Hard, false, ratesAlreadyChanged: true);
        var fullNeedsConfirm = SetupWizardService.ApplyPresetSelection(doc, SetupWizardMode.Full5Step, SetupSeasonId.Season63, SetupDifficultyPreset.Easy, seasonHasRealCharacters: true, ratesAlreadyChanged: false, confirmedOverwrite: false);
        var fullConfirmed = SetupWizardService.ApplyPresetSelection(doc, SetupWizardMode.Full5Step, SetupSeasonId.Season63, SetupDifficultyPreset.Easy, seasonHasRealCharacters: true, ratesAlreadyChanged: false, confirmedOverwrite: true);

        Assert.Multiple(() =>
        {
            Assert.That((queued.AppliedOrQueued, queued.NextDropdownValue), Is.EqualTo((true, SetupDifficultyPreset.KeepAsIs)));
            Assert.That(consumedSkip, Is.Null);
            Assert.That(skipReasonRecorded, Is.Not.Null.And.Not.Empty);
            Assert.That((skipRates.AppliedOrQueued, skipRates.SkipReason), Is.EqualTo((false, "skipped: rates already changed")));
            Assert.That((fullNeedsConfirm.RequiresConfirmation, fullNeedsConfirm.NextDropdownValue), Is.EqualTo((true, SetupDifficultyPreset.KeepAsIs)));
            Assert.That((fullConfirmed.AppliedOrQueued, fullConfirmed.RequiresConfirmation, fullConfirmed.NextDropdownValue), Is.EqualTo((true, false, SetupDifficultyPreset.KeepAsIs)));
            Assert.That(doc.PresetSkipReasons.ContainsKey("Season63"), Is.False);
        });
    }

    /// <summary>Steps 3-5 validate network endpoints, probe address filtering, email password clearing, Google ID, dismiss, and finish.</summary>
    [Test]
    public void NetworkProbeEmailGoogleAndFinishRulesWork()
    {
        var doc = new SetupChecklistDocument { CustomServerName = "Valoria MU" };
        string? password = "temp-password-123";
        SetupWizardService.SaveOutboundEmail(doc, enabled: false, ref password);

        Assert.Multiple(() =>
        {
            Assert.That(SetupWizardService.ValidateNetworkEndpoint("play.example.com", 8080, "public").IsValid, Is.True);
            Assert.That(SetupWizardService.ValidateNetworkEndpoint("play.example.com", 70000, string.Empty).IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateNetworkEndpoint("play.example.com", 8080, "2001:db8::1").IsValid, Is.False);

            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Loopback), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.IPv6Loopback), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Any), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.IPv6Any), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("::ffff:127.0.0.1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("10.0.0.1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("172.16.0.1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("192.168.1.1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("169.254.1.1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("100.64.0.1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("fe80::1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("fc00::1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("fd00::1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("2001:db8::1")), Is.False);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("8.8.8.8")), Is.True);
            Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse("2001:4860:4860::8888")), Is.True);

            Assert.That(password, Is.Null);
            Assert.That(SetupWizardService.CanSendTestEmail(doc), Is.False);

            Assert.That(SetupWizardService.ValidateGoogleClientId("GOCSPX-secretvalue").IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateGoogleClientId("bad id.apps.googleusercontent.com").IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateGoogleClientId("<id>.apps.googleusercontent.com").IsValid, Is.False);
            Assert.That(SetupWizardService.ValidateGoogleClientId("123456789-abc.apps.googleusercontent.com").IsValid, Is.True);

            doc.GoogleClientId = "123456789-abc.apps.googleusercontent.com";
            SetupWizardService.SkipGoogleSignIn(doc);
            Assert.That(doc.GoogleClientId, Is.Null);

            SetupWizardService.DismissWizard(doc, SetupWizardStep.GoogleSignIn);
            Assert.That((doc.Dismissed, doc.CurrentStep), Is.EqualTo((true, SetupWizardStep.GoogleSignIn)));

            Assert.That(SetupWizardService.CompleteWizard(doc), Is.True);
            Assert.That(doc.CompletedOnce, Is.True);
            Assert.That(doc.Dismissed, Is.False);
            Assert.That(doc.CompletedSteps, Does.Not.Contain(nameof(SetupWizardStep.SafetyAndFinish)));
        });
    }
}
