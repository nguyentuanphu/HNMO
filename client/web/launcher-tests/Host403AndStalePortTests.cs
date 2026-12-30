// <copyright file="Host403AndStalePortTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using HNMO.Web;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public sealed class Host403AndStalePortTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-w5-403-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [Test]
    public async Task ExecuteWith403RecoveryAsync_RefreshesStaleTokenAndRetriesOnce()
    {
        File.WriteAllText(Path.Combine(this._tempDir, "host-setup.token"), "fresh-token-123");

        int calls = 0;
        string? claimedToken = null;
        var res = await HostLauncherSessionRecovery.ExecuteWith403RecoveryAsync(
            this._tempDir,
            "stale-token-000",
            (token, _) =>
            {
                calls++;
                return Task.FromResult(token == "fresh-token-123" ? 200 : 403);
            },
            (token, _) =>
            {
                claimedToken = token;
                return Task.FromResult(true);
            });

        Assert.That(res.Succeeded, Is.True);
        Assert.That(res.TokenRefreshed, Is.True);
        Assert.That(claimedToken, Is.EqualTo("fresh-token-123"));
        Assert.That(calls, Is.EqualTo(2));
    }

    [Test]
    public async Task ExecuteWith403RecoveryAsync_FailsClosedIfRetryStillReturns403()
    {
        File.WriteAllText(Path.Combine(this._tempDir, "host-setup.token"), "fresh-token-123");

        var res = await HostLauncherSessionRecovery.ExecuteWith403RecoveryAsync(
            this._tempDir,
            "stale-token-000",
            (_, _) => Task.FromResult(403),
            (_, _) => Task.FromResult(true));

        Assert.That(res.Succeeded, Is.False);
        Assert.That(res.StatusCode, Is.EqualTo(403));
        Assert.That(res.ErrorVi, Does.Contain("HTTP 403"));
    }

    [Test]
    public async Task StalePortAndSaveWriteRecovery_DetectsStaleStartupExe_And_ChecksSaveWriteAccess()
    {
        var stalePlan = StalePortAndSaveWriteRecovery.EvaluateStalePort(
            StalePortAndSaveWriteRecovery.DefaultConnectServerPort,
            portOccupied: true,
            ownerPid: 4242,
            ownerProcessName: "HNMO.Startup.exe");

        Assert.That(stalePlan.StaleServerDetected, Is.True);
        Assert.That(stalePlan.CanStopSafely, Is.True);
        Assert.That(stalePlan.ActionLabelEn, Is.EqualTo("Stop Stale Server & Retry"));
        Assert.That(stalePlan.ActionLabelVi, Is.EqualTo("Dừng máy chủ cũ & Thử lại"));

        int? stoppedPid = null;
        bool stopped = await StalePortAndSaveWriteRecovery.StopStaleServerAndRetryAsync(
            stalePlan,
            (pid, _) =>
            {
                stoppedPid = pid;
                return Task.FromResult(true);
            });
        Assert.That(stopped, Is.True);
        Assert.That(stoppedPid, Is.EqualTo(4242));

        // Non-HNMO process must NOT be marked safe to stop.
        var foreignPlan = StalePortAndSaveWriteRecovery.EvaluateStalePort(44406, true, 9999, "nginx.exe");
        Assert.That(foreignPlan.StaleServerDetected, Is.False);
        Assert.That(foreignPlan.CanStopSafely, Is.False);
        Assert.That(await StalePortAndSaveWriteRecovery.StopStaleServerAndRetryAsync(foreignPlan, (_, _) => Task.FromResult(true)), Is.False);

        // Save write check passes on writable dir and reports EN/VI remediation when blocked.
        string saveDir = Path.Combine(this._tempDir, "save");
        var okWrite = StalePortAndSaveWriteRecovery.CheckAndRepairSaveWriteAccess(saveDir);
        Assert.That(okWrite.Writable, Is.True);

        var blockedWrite = StalePortAndSaveWriteRecovery.CheckAndRepairSaveWriteAccess(saveDir, _ => false);
        Assert.That(blockedWrite.Writable, Is.False);
        Assert.That(blockedWrite.MessageEn, Does.Contain("NTFS permissions"));
        Assert.That(blockedWrite.MessageVi, Does.Contain("quyền NTFS"));
    }
}
