// <copyright file="HostBlockAdminPanelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Moq;

/// <summary>Tests for AdminPanel and server write-operation behavior while a Hub host block is active.</summary>
[TestFixture]
[NonParallelizable]
public sealed class HostBlockAdminPanelTests
{
    [Test]
    public void MainLayout_ShowsOnlyReasonContactAndBackupControlsWhenBlocked()
    {
        var path = FindRepoFile("server/src/Web/AdminPanel/Components/Layout/MainLayout.razor");
        var markup = File.ReadAllText(path);

        Assert.That(markup, Does.Contain("@if (!this.IsHostBlocked && !this.IsEmbedded)"));
        Assert.That(markup, Does.Contain("@if (this.IsHostBlocked)"));
        Assert.That(HNMO.Web.AdminPanel.Components.Layout.MainLayout.IsEmbeddedUri("http://127.0.0.1:8080/finish-setup?embedded=1"), Is.True);
        Assert.That(markup, Does.Contain("id=\"hub-host-block-panel\""));
        Assert.That(markup, Does.Contain("id=\"hub-host-block-reason\""));
        Assert.That(markup, Does.Contain("id=\"hub-host-block-contact\""));
        Assert.That(markup, Does.Contain("id=\"hub-block-download-backup\" href=\"/admin/backup?includeAccounts=true\" download"));
        Assert.That(markup, Does.Contain("id=\"hub-block-create-backup\""));
    }

    [Test]
    public void ServerWriteOperations_StartAsync_RefusesStartWhenHostBlockIsActive()
    {
        var server = new Mock<IGameServer>();
        server.Setup(s => s.Id).Returns(1);
        var provider = new Mock<IServerProvider>();
        provider.Setup(p => p.Servers).Returns([server.Object]);

        var ops = new ServerWriteOperations(provider.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false });

        var now = DateTimeOffset.UtcNow;
        var allFour = SeasonSwitchEntry.CanonicalSeasons
            .Select(s => new SeasonSwitchEntry(s, SeasonSwitchEntry.ModeEmergencyStop, true, SeasonSwitchEntry.ScopeGlobal, [], "Blocked", "Khóa", null, now, "hub"))
            .ToArray();
        HostBlockCoordinator.Shared.EvaluatePolicy(
            new EffectiveFeaturePolicyState(
                Status: FeaturePolicyStatus.Valid,
                IsVerified: true,
                EnforceFeatureGates: false,
                GlobalDisable: [],
                EnabledFeatures: [],
                DisabledFeatures: [],
                Revision: 99,
                IssuedAt: now,
                ExpiresAt: now.AddDays(7),
                Message: "OK",
                SeasonSwitches: allFour),
            immediateStopIfBlocked: true);

        try
        {
            Assert.ThrowsAsync<InvalidOperationException>(
                async () => await ops.StartAsync(1, ServerType.GameServer, CancellationToken.None).ConfigureAwait(false));
        }
        finally
        {
            HostBlockCoordinator.Shared.EvaluatePolicy(
                new EffectiveFeaturePolicyState(
                    Status: FeaturePolicyStatus.Valid,
                    IsVerified: true,
                    EnforceFeatureGates: false,
                    GlobalDisable: [],
                    EnabledFeatures: [],
                    DisabledFeatures: [],
                    Revision: 100,
                    IssuedAt: now.AddMinutes(1),
                    ExpiresAt: now.AddDays(7),
                    Message: "OK",
                    SeasonSwitches: []));
        }
    }

    private static string FindRepoFile(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {relativePath} from {AppContext.BaseDirectory}");
    }
}
