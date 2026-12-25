// <copyright file="I312HardenedPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using NUnit.Framework;

/// <summary>
/// Requirements tests for i312 H1 (revised): free hosts keep all standard catalog features ON,
/// sold add-ons require a valid signed entitlement, Hub-off counts as unreachable without blocking free updates,
/// empty HTTP 2xx bodies are ignored, and unlicensed folder limit defaults ON (1 folder, fail-closed on 2nd folder).
/// </summary>
[TestFixture]
[NonParallelizable]
public class I312HardenedPolicyTests
{
    private string _tempDir = string.Empty;
    private string? _previousHubEnv;
    private string? _previousStateFile;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i312-h1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this._previousHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._previousStateFile = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.ResetMemoryState();
        FolderSeat.Reset();
        FolderSeat.FallbackDirectoryOverrideForTests = Path.Combine(this._tempDir, "fallback-seats");
    }

    [TearDown]
    public void TearDown()
    {
        FolderSeat.Reset();
        FolderSeat.FallbackDirectoryOverrideForTests = null;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._previousStateFile;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHubEnv);
        if (Directory.Exists(this._tempDir))
        {
            try
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Verifies free hosts with no signed policy keep all standard catalog features and 4 protections ON.</summary>
    [Test]
    public void FreeHostWithoutSignedPolicyKeepsCatalogFeaturesAndProtectionsOn()
    {
        var now = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        var state = SignedFeaturePolicyEvaluator.EvaluateEffective(null, "0123456789ABCDEF", now);

        Assert.Multiple(() =>
        {
            Assert.That(state.EnforceFeatureGates, Is.False);
            Assert.That(state.IsFeatureAllowed("payments-vip:vip"), Is.True);
            Assert.That(state.IsFeatureAllowed("studio-content:world-editor"), Is.True);
            Assert.That(state.IsFeatureAllowed("enterprise-security:anti-cheat"), Is.True);
            Assert.That(state.IsFeatureAllowed("enterprise-security:duplicate-freeze"), Is.True);
            Assert.That(state.IsFeatureAllowed("enterprise-security:account-safety"), Is.True);
            Assert.That(state.IsFeatureAllowed("enterprise-security:banned-words"), Is.True);
            Assert.That(FeatureGateCatalog.PaidAddOnFeatureIds, Is.Empty);
        });
    }

    /// <summary>Verifies Hub kill switches still disable features across verified policies.</summary>
    [Test]
    public void HubKillSwitchesRemainEnforced()
    {
        var now = DateTimeOffset.UtcNow;
        var state = SignedFeaturePolicyEvaluator.ToEffectiveState(new FeaturePolicyValidationResult(
            FeaturePolicyStatus.Valid,
            true,
            "ok",
            new FeaturePolicyClaims(1, "0123456789ABCDEF", false, ["payments-vip:market"], [], ["studio-content:arena"], 1, now, now.AddDays(14))));

        Assert.Multiple(() =>
        {
            Assert.That(state.IsFeatureAllowed("payments-vip:market"), Is.False);
            Assert.That(state.IsFeatureAllowed("studio-content:arena"), Is.False);
            Assert.That(state.IsFeatureAllowed("payments-vip:vip"), Is.True);
        });
    }

    /// <summary>Verifies empty or non-object JSON responses do not overwrite persisted FolderLimits.</summary>
    [Test]
    public void RememberFolderLimitsIgnoresEmptyAndNonObjectBodies()
    {
        var now = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        DeveloperHub.RememberFolderLimits(JsonNode.Parse("""{"limits":{"enforce":true}}"""), now);
        Assert.That(DeveloperHub.ReadState().FolderLimits?.Enforce, Is.True);

        DeveloperHub.RememberFolderLimits(null, now.AddMinutes(1));
        DeveloperHub.RememberFolderLimits(JsonNode.Parse("[]"), now.AddMinutes(2));
        DeveloperHub.RememberFolderLimits(JsonNode.Parse("\"ok\""), now.AddMinutes(3));

        Assert.That(DeveloperHub.ReadState().FolderLimits?.Enforce, Is.True);
    }

    /// <summary>Verifies Hub-off counts as unreachable for grace/folder rules without throwing during update checks.</summary>
    [Test]
    public void HubOffCountsAsUnreachableAndKeepsFolderLimitOn()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var t0 = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);

        Assert.That(DeveloperHub.IsHubUnreachablePastGrace(t0), Is.False);
        Assert.That(DeveloperHub.ReadState().FirstHubUnreachableUtc, Is.EqualTo(t0));
        Assert.That(DeveloperHub.HubOfflineGraceDays, Is.EqualTo(14), "owner H1 (20 Dec): paid features survive 14 days without the hub");
        Assert.That(DeveloperHub.IsHubUnreachablePastGrace(t0.AddDays(DeveloperHub.GraceDays)), Is.False, "7 days offline is still inside the 14-day hub grace");
        Assert.That(DeveloperHub.IsHubUnreachablePastGrace(t0.AddDays(DeveloperHub.HubOfflineGraceDays).AddMinutes(-1)), Is.False);
        Assert.That(DeveloperHub.IsHubUnreachablePastGrace(t0.AddDays(DeveloperHub.HubOfflineGraceDays)), Is.True);
        Assert.That(DeveloperHub.FolderLimitEnforced(t0), Is.True);

        // Even with an explicit recent { enforce: false }, Hub-off does not relax the folder limit.
        DeveloperHub.RememberFolderLimits(JsonNode.Parse("""{"limits":{"enforce":false}}"""), t0);
        Assert.That(DeveloperHub.FolderLimitEnforced(t0), Is.True);
    }

    /// <summary>Verifies folder limit defaults ON (1 folder) on fresh unlicensed state and ignores unsigned enforce=false.</summary>
    [Test]
    public void UnlicensedFolderLimitDefaultsOnAndIgnoresUnsignedFalse()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        var now = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(DeveloperHub.FolderLimitEnforced(now), Is.True);

        DeveloperHub.RememberFolderLimits(JsonNode.Parse("""{"limits":{"enforce":false}}"""), now);
        Assert.That(DeveloperHub.FolderLimitEnforced(now), Is.True);
    }

    /// <summary>Verifies Hub-off update check behaves identically to before without any feature-policy block.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HubOffUpdateCheckBehavesAsBeforeAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var result = await DeveloperHub.CheckForUpdateAsync("20261220", licenceFile: string.Empty).ConfigureAwait(false);
        Assert.That(result.Error, Is.EqualTo("No hub or machine id."));
    }

    /// <summary>Verifies when primary seat directory is unwritable, the first folder gets a fallback seat and a second folder fails closed.</summary>
    [Test]
    public void UnwritableSeatDirectoryAllowsFirstFolderAndBlocksSecond()
    {
        var badPath = Path.Combine(this._tempDir, "not-a-dir");
        File.WriteAllText(badPath, "blocker");
        var first = new FolderSeats(badPath, "0123456789ABCDEF", "folder-a", Path.Combine(this._tempDir, "hnmo-a"));
        var now = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);

        FolderSeat.Configure(first, null);
        var firstStatus = FolderSeat.Evaluate(now);
        Assert.Multiple(() =>
        {
            Assert.That(firstStatus.Enforced, Is.True);
            Assert.That(firstStatus.HasSeat, Is.True);
        });

        // Another realm of the same folder shares its seat.
        var realm = new FolderSeats(FolderSeat.FallbackDirectoryOverrideForTests!, "0123456789ABCDEF", "folder-a", Path.Combine(this._tempDir, "hnmo-a"), null, DateTime.UtcNow.AddMinutes(1));
        Assert.That(realm.Refresh(1).HasSeat, Is.True);

        // A second folder, started later.
        var second = new FolderSeats(FolderSeat.FallbackDirectoryOverrideForTests!, "0123456789ABCDEF", "folder-b", Path.Combine(this._tempDir, "hnmo-b"), null, DateTime.UtcNow.AddMinutes(1));
        Assert.That(second.Refresh(1).HasSeat, Is.False);
    }
}
