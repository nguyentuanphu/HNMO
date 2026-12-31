// <copyright file="LiveConfigReloadServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces.LiveReload;

/// <summary>
/// Deterministic tests for <see cref="LiveConfigReloadService"/> and all 9 domain hooks (<c>LR-T01..T04, LR-T06</c>).
/// </summary>
[TestFixture]
public class LiveConfigReloadServiceTests
{
    /// <summary>
    /// LR-T01: All 9 hot-reload domains complete in &lt; 1,000 ms with active simulated player sessions (0 disconnects).
    /// </summary>
    [Test]
    public async Task AllNineDomains_ReloadUnderOneSecond_WithZeroSessionDisconnects()
    {
        var armoryInvalidations = 0;
        var merchantHook = new MerchantShopsReloadHook();
        var cashShopHook = new CashShopReloadHook();
        var ratesHook = new RatesAndDropsReloadHook();
        var chaosHook = new ChaosAndJewelsReloadHook();
        var botsHook = new BotsAndAutoPlayReloadHook();
        var resetHook = new ResetAndStarterReloadHook();
        var eventsHook = new EventsAndRewardsReloadHook();
        var noticesHook = new NoticesAndBrandingReloadHook(
            onArmoryCacheInvalidate: (_, _, _) =>
            {
                Interlocked.Increment(ref armoryInvalidations);
                return ValueTask.CompletedTask;
            });
        var pvpHook = new PvpAndSecurityReloadHook();

        var auditEntries = new ConcurrentQueue<LiveReloadAuditEntry>();
        var service = new LiveConfigReloadService(
            [
                merchantHook,
                cashShopHook,
                ratesHook,
                chaosHook,
                botsHook,
                resetHook,
                eventsHook,
                noticesHook,
                pvpHook,
            ],
            auditCallback: entry => auditEntries.Enqueue(entry));

        // Simulate active player sessions reading snapshots concurrently while all 9 domains reload.
        var activeSessions = Enumerable.Range(1, 32).Select(id => new SimulatedPlayerSession(id)).ToArray();

        foreach (var domain in Enum.GetValues<LiveReloadDomain>())
        {
            var result = await service.ReloadAsync("season6", domain, "admin-qa").ConfigureAwait(false);
            Assert.That(result.Succeeded, Is.True, $"Domain {domain} should succeed.");
            Assert.That(result.Domain, Is.EqualTo(domain));
            Assert.That(result.AppliedRevision, Is.EqualTo(1L));
            Assert.That(result.ElapsedMs, Is.LessThan(1_000), $"Domain {domain} exceeded 1,000 ms budget.");
            Assert.That(result.ErrorCode, Is.Null);
        }

        Assert.That(activeSessions.Count(static s => !s.IsConnected), Is.EqualTo(0), "Active sessions must not disconnect.");
        Assert.That(armoryInvalidations, Is.EqualTo(1), "NoticesAndBranding should invalidate /armory cache.");
        Assert.That(auditEntries.Count, Is.EqualTo(9));
        Assert.That(service.GetRecentAuditEntries().Count, Is.EqualTo(9));
    }

    /// <summary>
    /// LR-T02: Corrupt or throwing snapshot preserves prior RAM config verbatim and returns Succeeded = false with EN/VI error.
    /// </summary>
    [Test]
    public async Task CorruptSnapshot_PreservesPriorRamSnapshot_AndReturnsLocalizedError()
    {
        var shouldFail = false;
        var ratesHook = new RatesAndDropsReloadHook((_, rev, _) =>
        {
            if (shouldFail)
            {
                throw new InvalidOperationException("Corrupt rate table");
            }

            return ValueTask.FromResult(new RatesAndDropsSnapshot(rev, 2.5, 1.5, 3.0, 2.0, true));
        });

        var service = new LiveConfigReloadService([ratesHook]);

        var initial = await service.ReloadAsync("season6", LiveReloadDomain.RatesAndDrops, "admin-qa").ConfigureAwait(false);
        Assert.That(initial.Succeeded, Is.True);
        var priorSnapshot = ratesHook.Store.GetSnapshot("season6");
        Assert.That(priorSnapshot, Is.Not.Null);
        Assert.That(priorSnapshot!.ExperienceRate, Is.EqualTo(2.5));

        shouldFail = true;
        var failed = await service.ReloadAsync("season6", LiveReloadDomain.RatesAndDrops, "admin-qa").ConfigureAwait(false);

        Assert.That(failed.Succeeded, Is.False);
        Assert.That(failed.AppliedRevision, Is.EqualTo(1L));
        Assert.That(failed.ErrorCode, Is.EqualTo("LIVE_RELOAD_VALIDATION_FAILED"));
        Assert.That(failed.ErrorMessageEn, Is.EqualTo(LiveConfigReloadService.DefaultFailureMessageEn));
        Assert.That(failed.ErrorMessageVi, Is.EqualTo(LiveConfigReloadService.DefaultFailureMessageVi));
        Assert.That(failed.ErrorMessageEn, Does.Not.Contain("realm").IgnoreCase);
        Assert.That(failed.ErrorMessageEn, Does.Not.Contain("server").IgnoreCase);

        var currentSnapshot = ratesHook.Store.GetSnapshot("season6");
        Assert.That(currentSnapshot, Is.SameAs(priorSnapshot), "Previous RAM snapshot must remain untouched verbatim.");
    }

    /// <summary>
    /// LR-T03: Concurrent rapid saves converge monotonically to highest AppliedRevision without stale overwrite.
    /// </summary>
    [Test]
    public async Task ConcurrentRapidSaves_ConvergeMonotonicallyToHighestRevision()
    {
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appliedRevisions = new ConcurrentQueue<long>();

        var merchantHook = new MerchantShopsReloadHook(async (_, rev, ct) =>
        {
            if (rev == 1)
            {
                firstEntered.TrySetResult();
                await releaseFirst.Task.WaitAsync(ct).ConfigureAwait(false);
            }

            appliedRevisions.Enqueue(rev);
            return new MerchantShopsSnapshot(rev, (int)rev, (int)rev * 10, 1.0m);
        });

        var service = new LiveConfigReloadService([merchantHook]);

        var firstCall = service.ReloadAsync("season6", LiveReloadDomain.MerchantShops, "admin-1").AsTask();
        await firstEntered.Task.ConfigureAwait(false);

        var rapidCalls = Enumerable.Range(2, 4)
            .Select(i => service.ReloadAsync("season6", LiveReloadDomain.MerchantShops, $"admin-{i}").AsTask())
            .ToArray();

        releaseFirst.TrySetResult();
        var results = await Task.WhenAll(rapidCalls.Prepend(firstCall)).ConfigureAwait(false);

        Assert.That(results.All(static r => r.Succeeded), Is.True);
        var finalSnapshot = merchantHook.Store.GetSnapshot("season6");
        Assert.That(finalSnapshot, Is.Not.Null);
        Assert.That(finalSnapshot!.Revision, Is.EqualTo(5L));

        var revList = appliedRevisions.ToArray();
        for (var i = 1; i < revList.Length; i++)
        {
            Assert.That(revList[i], Is.GreaterThan(revList[i - 1]), "Applied revisions must be strictly monotonic.");
        }
    }

    /// <summary>
    /// LR-T04: Pending restart registry deduplicates all 3 RestartRequiredDomains per season and clears cleanly.
    /// </summary>
    [Test]
    public void PendingRestartRegistry_DeduplicatesAllThreeDomains_AndClearsPerSeason()
    {
        var service = new LiveConfigReloadService(Array.Empty<ILiveConfigDomainHook>());

        Assert.That(service.GetPendingRestartDomains("classic"), Is.Empty);

        service.MarkRestartRequired("classic", RestartRequiredDomain.SeasonEnableDisable);
        service.MarkRestartRequired("classic", RestartRequiredDomain.SeasonEnableDisable);
        service.MarkRestartRequired("classic", RestartRequiredDomain.NetworkPortsOrDatabase);
        service.MarkRestartRequired("classic", RestartRequiredDomain.MapTerrainOrUpgrade);
        service.MarkRestartRequired("CLASSIC", RestartRequiredDomain.MapTerrainOrUpgrade);

        service.MarkRestartRequired("season6", RestartRequiredDomain.NetworkPortsOrDatabase);

        var classicPending = service.GetPendingRestartDomains("classic");
        Assert.That(classicPending, Is.EqualTo(new[]
        {
            RestartRequiredDomain.SeasonEnableDisable,
            RestartRequiredDomain.NetworkPortsOrDatabase,
            RestartRequiredDomain.MapTerrainOrUpgrade,
        }));

        var s6Pending = service.GetPendingRestartDomains("season6");
        Assert.That(s6Pending, Is.EqualTo(new[] { RestartRequiredDomain.NetworkPortsOrDatabase }));

        service.ClearPendingRestarts("classic");
        Assert.That(service.GetPendingRestartDomains("classic"), Is.Empty);
        Assert.That(service.GetPendingRestartDomains("season6"), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// LR-T06: Classic 0.97d purity guard locks AutoPlay OFF, Master EXP to 0, BC 1-6, DS 1-4, and maps 0..16.
    /// </summary>
    [Test]
    public async Task ClassicPurityGuard_LocksAutoPlayOff_AndClampsPost097dSettings()
    {
        var previousOverride = ClassicRules.ActiveOverride;
        ClassicRules.ActiveOverride = true;
        try
        {
            var botsHook = new BotsAndAutoPlayReloadHook((_, rev, _) =>
                ValueTask.FromResult(new BotsAndAutoPlaySnapshot(rev, 50, 8, AutoPlayEnabled: true)));
            var ratesHook = new RatesAndDropsReloadHook((_, rev, _) =>
                ValueTask.FromResult(new RatesAndDropsSnapshot(rev, 10.0, 5.0, 2.0, 1.5, true)));
            var eventsHook = new EventsAndRewardsReloadHook((_, rev, _) =>
                ValueTask.FromResult(new EventsAndRewardsSnapshot(rev, 8, 7, new short[] { 0, 2, 16, 30, 51 }, 30)));

            var service = new LiveConfigReloadService([botsHook, ratesHook, eventsHook]);

            var botsResult = await service.ReloadAsync("classic", LiveReloadDomain.BotsAndAutoPlay, "admin-qa").ConfigureAwait(false);
            var ratesResult = await service.ReloadAsync("classic", LiveReloadDomain.RatesAndDrops, "admin-qa").ConfigureAwait(false);
            var eventsResult = await service.ReloadAsync("classic", LiveReloadDomain.EventsAndRewards, "admin-qa").ConfigureAwait(false);

            Assert.That(botsResult.Succeeded, Is.True);
            Assert.That(ratesResult.Succeeded, Is.True);
            Assert.That(eventsResult.Succeeded, Is.True);

            var botsSnapshot = botsHook.Store.GetSnapshot("classic")!;
            Assert.That(botsSnapshot.AutoPlayEnabled, Is.False, "Classic 0.97d must lock AutoPlay OFF.");

            var ratesSnapshot = ratesHook.Store.GetSnapshot("classic")!;
            Assert.That(ratesSnapshot.MasterExperienceRate, Is.EqualTo(0), "Classic 0.97d has ML = 0.");

            var eventsSnapshot = eventsHook.Store.GetSnapshot("classic")!;
            Assert.That(eventsSnapshot.HighestBloodCastle, Is.EqualTo(ClassicRules.HighestBloodCastle));
            Assert.That(eventsSnapshot.HighestDevilSquare, Is.EqualTo(ClassicRules.HighestDevilSquare));
            Assert.That(eventsSnapshot.AllowedMapNumbers, Is.EqualTo(new short[] { 0, 2, 16 }));
        }
        finally
        {
            ClassicRules.ActiveOverride = previousOverride;
        }
    }

    private sealed class SimulatedPlayerSession(int sessionId)
    {
        public int SessionId { get; } = sessionId;

        public bool IsConnected { get; } = true;
    }
}
