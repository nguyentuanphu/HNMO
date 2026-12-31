// <copyright file="AdminInfographicsSummaryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Deterministic tests for <see cref="AdminInfographicsSummaryEndpoints"/> (<c>INFO-AE-01</c>).
/// </summary>
[TestFixture]
public sealed class AdminInfographicsSummaryTests
{
    /// <summary>Rejects unauthenticated/non-admin callers and returns complete summary DTO with no-store for admins.</summary>
    [Test]
    public async Task EnforcesAdminAuthAndReturnsAllFourSummarySections()
    {
        var provider = new FakeSummaryProvider { ReferralCard = BuildEnabledReferralCard(qualifiedCount: 2) };

        var unauthCtx = CreateContext(authenticated: false, isAdmin: false);
        var unauthResult = await AdminInfographicsSummaryEndpoints.HandleGetAsync(unauthCtx, provider);
        await unauthResult.ExecuteAsync(unauthCtx);

        var viewerCtx = CreateContext(authenticated: true, isAdmin: false);
        var viewerResult = await AdminInfographicsSummaryEndpoints.HandleGetAsync(viewerCtx, provider);
        await viewerResult.ExecuteAsync(viewerCtx);

        var adminCtx = CreateContext(authenticated: true, isAdmin: true);
        var okResult = await AdminInfographicsSummaryEndpoints.HandleGetAsync(adminCtx, provider, "s6");
        await okResult.ExecuteAsync(adminCtx);

        adminCtx.Response.Body.Position = 0;
        var json = await new StreamReader(adminCtx.Response.Body).ReadToEndAsync();
        var dto = JsonSerializer.Deserialize<AdminInfographicsSummaryDto>(json);

        Assert.Multiple(() =>
        {
            Assert.That(unauthCtx.Response.StatusCode, Is.EqualTo(401));
            Assert.That(unauthCtx.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
            Assert.That(viewerCtx.Response.StatusCode, Is.EqualTo(403));
            Assert.That(viewerCtx.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
            Assert.That(adminCtx.Response.StatusCode, Is.EqualTo(200));
            Assert.That(adminCtx.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
            Assert.That(dto, Is.Not.Null);
            Assert.That(dto!.SchemaVersion, Is.EqualTo(1));
            Assert.That(dto.NetworkFlow.Nodes.Count, Is.EqualTo(7));
            Assert.That(dto.NetworkFlow.Edges.Count, Is.EqualTo(8));
            Assert.That(dto.PresetBalance.Bars.Count, Is.EqualTo(5));
            Assert.That(dto.PresetBalance.Bars.Select(b => b.Key), Is.EqualTo(new[]
            {
                "exp_speed",
                "drop_rate",
                "boss_difficulty",
                "zen_economy",
                "upgrade_rate",
            }));
            Assert.That(dto.BackupUpdateFlow.Steps.Count, Is.EqualTo(3));
            Assert.That(dto.ReferralLadder.Enabled, Is.True);
            Assert.That(dto.ReferralLadder.Milestones.Select(m => m.Threshold), Is.EqualTo(new[] { 1, 3, 5, 10 }));
            Assert.That(dto.ReferralLadder.NextUnlock?.Threshold, Is.EqualTo(3));
            Assert.That(json, Does.Not.Contain("github" + ".com"));
        });
    }

    /// <summary>INFO-T02: Referral ladder reports enabled=false when referral:host-program is off.</summary>
    [Test]
    public async Task ReferralLadderIsDisabledWhenFeatureSwitchIsOff()
    {
        var provider = new FakeSummaryProvider { ReferralCard = null };
        var adminCtx = CreateContext(authenticated: true, isAdmin: true);
        var okResult = await AdminInfographicsSummaryEndpoints.HandleGetAsync(adminCtx, provider, "classic");
        await okResult.ExecuteAsync(adminCtx);

        adminCtx.Response.Body.Position = 0;
        var dto = await JsonSerializer.DeserializeAsync<AdminInfographicsSummaryDto>(adminCtx.Response.Body);

        Assert.Multiple(() =>
        {
            Assert.That(adminCtx.Response.StatusCode, Is.EqualTo(200));
            Assert.That(dto, Is.Not.Null);
            Assert.That(dto!.ReferralLadder.Enabled, Is.False);
            Assert.That(dto.ReferralLadder.Milestones, Is.Empty);
            Assert.That(dto.ReferralLadder.NextUnlock, Is.Null);
        });
    }

    private static HostReferralCardState BuildEnabledReferralCard(int qualifiedCount)
    {
        return new HostReferralCardState(
            SchemaVersion: 1,
            MasterSwitch: new ReferralMasterSwitch(
                FeatureId: HostReferralValidator.FeatureId,
                PolicyDomain: "referral",
                DefaultEnabled: false,
                Enabled: true,
                FailClosedWhenPolicyInvalid: true,
                Revision: 1),
            ReferralCode: "HNMO1234",
            QualifiedHostsCount: qualifiedCount,
            MonthlyQualificationsRemaining: 5,
            Milestones:
            [
                new("t1", 1, "b1", new("Starter", "Khởi đầu"), ["cap"]),
                new("t2", 3, "b3", new("Builder", "Xây dựng"), ["cap"]),
                new("t3", 5, "b5", new("Partner", "Đối tác"), ["cap"]),
                new("t4", 10, "b10", new("Champion", "Quán quân"), ["cap"]),
            ],
            Invariants: new ReferralProgramInvariants(
                NoCashPayouts: true,
                NoPricingInContract: true,
                EnforceFeatureGates: true,
                NoRegularPolling: true,
                ClassicAutoPlayRemainsLockedOff: true,
                ZeroGitHubLinksInUi: true));
    }

    private static DefaultHttpContext CreateContext(bool authenticated, bool isAdmin)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();

        var ctx = new DefaultHttpContext
        {
            RequestServices = services,
        };
        ctx.Response.Body = new MemoryStream();

        if (authenticated)
        {
            var claims = isAdmin
                ? new[] { new Claim(ClaimTypes.Name, "host"), new Claim(ClaimTypes.Role, AdminRoles.Administrator) }
                : new[] { new Claim(ClaimTypes.Name, "viewer"), new Claim(ClaimTypes.Role, AdminRoles.Viewer) };
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }

        return ctx;
    }

    private sealed class FakeSummaryProvider : IAdminInfographicsSummaryProvider
    {
        public HostReferralCardState? ReferralCard { get; set; }

        public Task<AdminInfographicsSummaryDto> GetSummaryAsync(string realmKey, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new AdminInfographicsSummaryDto
            {
                SchemaVersion = 1,
                GeneratedAtUtc = "2026-12-31T00:40:00Z",
                NetworkFlow = DefaultAdminInfographicsSummaryProvider.BuildNetworkFlow(null, []),
                PresetBalance = DefaultAdminInfographicsSummaryProvider.BuildPresetBalance(realmKey, null),
                BackupUpdateFlow = DefaultAdminInfographicsSummaryProvider.BuildBackupUpdateFlow(),
                ReferralLadder = DefaultAdminInfographicsSummaryProvider.BuildReferralLadder(
                    this.ReferralCard,
                    TimeSpan.FromHours(64)),
            });
        }
    }
}
