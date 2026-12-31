// <copyright file="GiftAuthorityBoundAuditK3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// K3 tests: host/delegated gift authority, daily limits, mandatory 10-char reasons, bound gift items,
/// unbinding, and append-only hash-chained <see cref="AdminAuditEntry"/> verification.
/// </summary>
[TestFixture]
[NonParallelizable]
public class GiftAuthorityBoundAuditK3Tests
{
    private DirectoryInfo _dir = null!;

    /// <summary>Isolates HostSettings and GiftItemRegistry per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-k3-");
        AdminGiftAuthorityService.HostSettingsPathOverride = Path.Combine(this._dir.FullName, "hnmo-settings.json");
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>Cleans up temporary test directory and static overrides.</summary>
    [TearDown]
    public void TearDown()
    {
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
        GiftItemRegistry.ResetForTests();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies host-only, delegation, 10-char reason, daily limits, and revocation.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AuthorizeGift_EnforcesHostDelegationReasonAndDailyLimitsAsync()
    {
        var settings = new HostSettings
        {
            HostLoginName = "owner",
            GiftBoundByDefault = true,
            GmItemChatCommandEnabled = false,
            GiftDelegates =
            [
                new GiftDelegateRule
                {
                    LoginName = "gm1",
                    DailyItemLimit = 2,
                    DailyCoinLimit = 500,
                    GrantedBy = "owner",
                    GrantedAtUtc = DateTimeOffset.UtcNow,
                },
            ],
        };
        AdminGiftAuthorityService.SaveHostSettings(settings);

        var host = new AdminActor("owner", "owner", "AdminPanel", [AdminRoles.Administrator]);
        var gm1 = new AdminActor("gm1", "gm1", "AdminPanel", [AdminRoles.Administrator]);
        var other = new AdminActor("otheradmin", "otheradmin", "AdminPanel", [AdminRoles.Administrator]);

        // Host is always allowed.
        await AdminGiftAuthorityService.AuthorizeGiftAsync(host, "ok", 10, 10000, null, null).ConfigureAwait(false);

        // Non-delegated admin is rejected.
        var exOther = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(other, "valid long reason", 1, 0, null, null).ConfigureAwait(false));
        Assert.That(exOther!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));

        // Delegated admin with short reason (<10 chars) is rejected.
        var exShort = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "too short", 1, 0, null, null).ConfigureAwait(false));
        Assert.That(exShort!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));

        // Delegated admin with >= 10 char reason and existing audit usage hitting daily limit.
        var audit = new FakeAuditRepo();
        await audit.AddAsync(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            PrincipalId = "gm1",
            PrincipalName = "gm1",
            Frontend = "AdminPanel",
            Operation = AdminGiftAuthorityService.ReservationOperation,
            ArgumentsJson = JsonSerializer.Serialize(new { itemCount = 2, coinCount = 400 }),
            ResultJson = "{}",
            Outcome = "Succeeded",
        }).ConfigureAwait(false);

        // Exceeds DailyItemLimit (2 + 1 > 2).
        var exItems = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 1, 0, audit, null).ConfigureAwait(false));
        Assert.That(exItems!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));

        // Exceeds DailyCoinLimit (400 + 200 > 500).
        var exCoins = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 0, 200, audit, null).ConfigureAwait(false));
        Assert.That(exCoins!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));

        // Within remaining coin limit (400 + 100 <= 500) succeeds.
        await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 0, 100, audit, null).ConfigureAwait(false);

        // Revoking removes right immediately.
        settings.GiftDelegates.Clear();
        AdminGiftAuthorityService.SaveHostSettings(settings);
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 0, 10, audit, null).ConfigureAwait(false));
    }

    /// <summary>
    /// Without a configured host and without admin users, nobody is the host: an account merely named "admin"
    /// gets no gift authority (the old name fallback is gone).
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AuthorizeGift_AnAccountNamedAdminIsNotTheHostByNameAsync()
    {
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings());
        var named = new AdminActor("admin", "admin", "AdminPanel", [AdminRoles.Administrator]);

        Assert.That(await AdminGiftAuthorityService.IsHostAsync("admin", "admin", null).ConfigureAwait(false), Is.False);
        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(named, "a valid long reason", 1, 0, null, null).ConfigureAwait(false));
        Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
    }

    /// <summary>A delegate with a daily limit is refused when the audit can't be read (fail closed).</summary>
    [Test]
    public void AuthorizeGift_ALimitedDelegateIsRefusedWithoutAnAudit()
    {
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = "owner",
            GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", DailyItemLimit = 5, GrantedBy = "owner", GrantedAtUtc = DateTimeOffset.UtcNow }],
        });
        var gm1 = new AdminActor("gm1", "gm1", "AdminPanel", [AdminRoles.Administrator]);

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 1, 0, null, null).ConfigureAwait(false));
        Assert.That(ex!.Kind, Is.Not.EqualTo(AdminOperationErrorKind.InvalidInput));
    }

    /// <summary>
    /// K3 review #4: every allowed delegate gift writes one reservation row before it is given, and those rows are what
    /// the limits count, for items, coins, zen and points alike.
    /// </summary>
    /// <param name="kind">Which amount is limited.</param>
    /// <returns>The test task.</returns>
    [TestCase("items")]
    [TestCase("coins")]
    [TestCase("zen")]
    [TestCase("points")]
    public async Task AuthorizeGift_EachAmountIsCountedAgainstItsLimitAsync(string kind)
    {
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = "owner",
            GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", DailyItemLimit = 3, DailyCoinLimit = 3, DailyZenLimit = 3, DailyPointLimit = 3, GrantedBy = "owner", GrantedAtUtc = DateTimeOffset.UtcNow }],
        });
        var gm1 = new AdminActor("gm1", "gm1", "AdminPanel", [AdminRoles.Administrator]);
        var audit = new FakeAuditRepo();
        var two = kind switch
        {
            "items" => new GiftAmounts(2, 0),
            "coins" => new GiftAmounts(0, 2),
            "zen" => new GiftAmounts(0, 0, Zen: 2),
            _ => new GiftAmounts(0, 0, Points: 2),
        };

        await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", two, audit, null).ConfigureAwait(false);
        Assert.That(audit.Entries.Single().Operation, Is.EqualTo(AdminGiftAuthorityService.ReservationOperation));

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", two, audit, null).ConfigureAwait(false));
        Assert.That(ex!.Message, Does.Contain("limit"));
        Assert.That(audit.Entries, Has.Count.EqualTo(1), "a refused gift reserves nothing");
    }

    /// <summary>A negative amount of any kind is refused and reserves nothing.</summary>
    /// <param name="items">The items.</param>
    /// <param name="coins">The coins.</param>
    /// <param name="zen">The zen.</param>
    /// <param name="points">The points.</param>
    [TestCase(-1, 0, 0, 0)]
    [TestCase(0, -1, 0, 0)]
    [TestCase(0, 0, -1, 0)]
    [TestCase(0, 0, 0, -1)]
    public void AuthorizeGift_ANegativeAmountIsRefused(long items, long coins, long zen, long points)
    {
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = "owner",
            GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", GrantedBy = "owner", GrantedAtUtc = DateTimeOffset.UtcNow }],
        });
        var gm1 = new AdminActor("gm1", "gm1", "AdminPanel", [AdminRoles.Administrator]);
        var audit = new FakeAuditRepo();

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", new GiftAmounts(items, coins, zen, points), audit, null).ConfigureAwait(false));
        Assert.That(ex!.Message, Does.Contain("negative"));
        Assert.That(audit.Entries, Is.Empty);
    }

    /// <summary>
    /// K3 review #4(a): a delegation saved without limits (before they were required) is not unlimited; it gets the
    /// default limits.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AuthorizeGift_ADelegationWithoutLimitsGetsTheDefaultLimitsAsync()
    {
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = "owner",
            GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", GrantedBy = "owner", GrantedAtUtc = DateTimeOffset.UtcNow }],
        });
        var gm1 = new AdminActor("gm1", "gm1", "AdminPanel", [AdminRoles.Administrator]);
        var audit = new FakeAuditRepo();

        await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", GiftDelegateRule.DefaultDailyItemLimit, 0, audit, null).ConfigureAwait(false);
        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 1, 0, audit, null).ConfigureAwait(false));
        Assert.That(ex!.Message, Does.Contain($"({GiftDelegateRule.DefaultDailyItemLimit})"));
    }

    /// <summary>
    /// K3 review #4(c): parallel gifts of one delegate are counted one after another, so exactly the limit passes.
    /// The negative control without the reservation lock lets more through.
    /// </summary>
    /// <param name="withLock">Whether the reservation runs under its lock (the real code).</param>
    /// <returns>The test task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AuthorizeGift_ParallelGiftsStayInsideTheLimitAsync(bool withLock)
    {
        const int limit = 5;
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = "owner",
            GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", DailyItemLimit = limit, GrantedBy = "owner", GrantedAtUtc = DateTimeOffset.UtcNow }],
        });
        var gm1 = new AdminActor("gm1", "gm1", "AdminPanel", [AdminRoles.Administrator]);
        var audit = new FakeAuditRepo { SlowReads = true, BypassLock = !withLock };

        var attempts = Enumerable.Range(0, 20).Select(_ => Task.Run(async () =>
        {
            try
            {
                await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 1, 0, audit, null).ConfigureAwait(false);
                return true;
            }
            catch (AdminOperationException)
            {
                return false;
            }
        })).ToArray();
        var allowed = (await Task.WhenAll(attempts).ConfigureAwait(false)).Count(a => a);

        if (withLock)
        {
            Assert.That(allowed, Is.EqualTo(limit));
        }
        else
        {
            Assert.That(allowed, Is.GreaterThan(limit), "without the lock the same check passes in parallel (the race the lock closes)");
        }
    }

    /// <summary>
    /// Owner answer (K3 review): a delegate can't choose "unbound"; only the host may override the default per gift.
    /// </summary>
    [Test]
    public void ADelegatesUnboundChoiceIsRefusedButTheHostsIsKept()
    {
        var settings = new HostSettings { GiftBoundByDefault = true };
        var delegatePermit = new GiftPermit(false, settings);
        var hostPermit = new GiftPermit(true, settings);

        var ex = Assert.Throws<AdminOperationException>(() => delegatePermit.ResolveBound(false));
        Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
        Assert.That(delegatePermit.ResolveBound(null), Is.True);
        Assert.That(delegatePermit.ResolveBound(true), Is.True);
        Assert.That(hostPermit.ResolveBound(false), Is.False);
    }

    /// <summary>Verifies GiftItemRegistry bound flag, unbinding with reason, and default bound setting.</summary>
    [Test]
    public void GiftItemRegistry_TracksBoundStateAndUnbindsWithReason()
    {
        var serial = Guid.NewGuid();
        var giftId = Guid.NewGuid();
        GiftItemRegistry.Register(new GiftItemTag(
            serial,
            IsGift: true,
            IsBound: AdminGiftAuthorityService.ResolveBound(null),
            GiftId: giftId,
            Source: "GiftBox",
            GrantedBy: "owner",
            Reason: "Launch event winner",
            CreatedAtUtc: DateTimeOffset.UtcNow));

        Assert.That(GiftItemRegistry.IsGift(serial), Is.True);
        Assert.That(GiftItemRegistry.IsBound(serial), Is.True);

        var unbound = GiftItemRegistry.Unbind(serial, "owner", "Player won tradable upgrade");
        Assert.That(unbound, Is.Not.Null);
        Assert.That(GiftItemRegistry.IsGift(serial), Is.True);
        Assert.That(GiftItemRegistry.IsBound(serial), Is.False);
        Assert.That(unbound!.UnboundBy, Is.EqualTo("owner"));
        Assert.That(unbound.UnboundReason, Is.EqualTo("Player won tradable upgrade"));
    }

    /// <summary>Verifies the SHA-256 chain: an edited entry, a removed middle entry and an unnumbered hash all fail.</summary>
    [Test]
    public void AdminAuditHashChain_DetectsTamperingAndGaps()
    {
        var e1 = NewEntry("owner", "gift_box_send", """{"itemCount":1}""", 1);
        var e2 = NewEntry("gm1", "gift_item_unbind", """{"reason":"Verified"}""", 2);
        var e3 = NewEntry("gm1", "cashshop_grant", """{"coinCount":5}""", 3);
        AdminAuditHashChain.Seal(e1, 0, string.Empty);
        AdminAuditHashChain.Seal(e2, e1.ChainSequence, e1.EntryHash);
        AdminAuditHashChain.Seal(e3, e2.ChainSequence, e2.EntryHash);

        // Any order in, chain order checked.
        Assert.That(AdminAuditHashChain.Verify([e3, e1, e2]).IsValid, Is.True);
        Assert.That(AdminAuditHashChain.Verify([e1, e2, e3]).CheckedCount, Is.EqualTo(3));

        // A removed middle entry leaves a gap.
        var gap = AdminAuditHashChain.Verify([e1, e3]);
        Assert.That(gap.IsValid, Is.False);
        Assert.That(gap.FirstBrokenEntryId, Is.EqualTo(e3.Id));

        // An edited entry no longer matches its hash.
        e1.ArgumentsJson = """{"itemCount":999}""";
        var tampered = AdminAuditHashChain.Verify([e1, e2, e3]);
        Assert.That(tampered.IsValid, Is.False);
        Assert.That(tampered.FirstBrokenEntryId, Is.EqualTo(e1.Id));
    }

    private static AdminAuditEntry NewEntry(string who, string operation, string arguments, int minute) => new()
    {
        Id = Guid.NewGuid(),
        StartedAt = new DateTime(2026, 12, 11, 1, minute, 0, DateTimeKind.Utc),
        CompletedAt = new DateTime(2026, 12, 11, 1, minute, 0, DateTimeKind.Utc),
        PrincipalId = who,
        PrincipalName = who,
        Frontend = "AdminPanel",
        Operation = operation,
        ArgumentsJson = arguments,
        ResultJson = "{}",
        Outcome = "Succeeded",
    };

    private sealed class FakeAuditRepo : IAdminAuditRepository
    {
        private readonly List<AdminAuditEntry> _entries = [];

        /// <summary>Gets the entries written.</summary>
        public IReadOnlyList<AdminAuditEntry> Entries
        {
            get
            {
                lock (this._entries)
                {
                    return this._entries.ToList();
                }
            }
        }

        /// <summary>Gets or sets a value indicating whether reading the day's entries takes a moment (widens a race).</summary>
        public bool SlowReads { get; set; }

        /// <summary>Gets or sets a value indicating whether the reservation skips its lock (negative control).</summary>
        public bool BypassLock { get; set; }

        public ValueTask AddAsync(AdminAuditEntry entry, System.Threading.CancellationToken cancellationToken = default)
        {
            lock (this._entries)
            {
                this._entries.Add(entry);
            }

            return ValueTask.CompletedTask;
        }

        public async ValueTask<IReadOnlyList<AdminAuditEntry>> ReadSucceededSinceAsync(string principalId, string principalName, DateTime sinceUtc, IReadOnlyCollection<string> operations, System.Threading.CancellationToken cancellationToken = default)
        {
            var result = this.Entries
                .Where(e => e.StartedAt >= sinceUtc && e.Outcome == "Succeeded" && operations.Contains(e.Operation)
                            && (e.PrincipalId == principalId || e.PrincipalName == principalName))
                .ToList();
            if (this.SlowReads)
            {
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }

        public async ValueTask<string?> ReserveAsync(string principalId, string principalName, DateTime sinceUtc, IReadOnlyCollection<string> operations, Func<IReadOnlyList<AdminAuditEntry>, string?> check, AdminAuditEntry reservation, System.Threading.CancellationToken cancellationToken = default)
        {
            if (!this.BypassLock)
            {
                // The interface's own implementation: one lock around read, check and write.
                return await ((IAdminAuditRepository)new LockedView(this)).ReserveAsync(principalId, principalName, sinceUtc, operations, check, reservation, cancellationToken).ConfigureAwait(false);
            }

            var entries = await this.ReadSucceededSinceAsync(principalId, principalName, sinceUtc, operations, cancellationToken).ConfigureAwait(false);
            if (check(entries) is { } refusal)
            {
                return refusal;
            }

            await this.AddAsync(reservation, cancellationToken).ConfigureAwait(false);
            return null;
        }

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, System.Threading.CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, System.Threading.CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this._entries.FirstOrDefault(e => e.Id == id));

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, System.Threading.CancellationToken cancellationToken = default)
        {
            var all = this.Entries;
            return ValueTask.FromResult<(IReadOnlyList<AdminAuditEntry>, int)>((all.Skip(offset).Take(limit).ToList(), all.Count));
        }

        /// <summary>Forwards everything but <see cref="IAdminAuditRepository.ReserveAsync"/>, so that one runs the interface's locked default.</summary>
        private sealed class LockedView(FakeAuditRepo inner) : IAdminAuditRepository
        {
            public ValueTask AddAsync(AdminAuditEntry entry, System.Threading.CancellationToken cancellationToken = default) => inner.AddAsync(entry, cancellationToken);

            public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, System.Threading.CancellationToken cancellationToken = default) => inner.CompleteAsync(id, outcome, resultJson, cancellationToken);

            public ValueTask<AdminAuditEntry?> GetAsync(Guid id, System.Threading.CancellationToken cancellationToken = default) => inner.GetAsync(id, cancellationToken);

            public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, System.Threading.CancellationToken cancellationToken = default) => inner.ReadAsync(offset, limit, cancellationToken);

            public ValueTask<IReadOnlyList<AdminAuditEntry>> ReadSucceededSinceAsync(string principalId, string principalName, DateTime sinceUtc, IReadOnlyCollection<string> operations, System.Threading.CancellationToken cancellationToken = default)
                => inner.ReadSucceededSinceAsync(principalId, principalName, sinceUtc, operations, cancellationToken);
        }
    }
}
