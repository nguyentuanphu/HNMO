// <copyright file="GmGiftCommandK3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.Administration;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// K3: the admin panel's rules for GM chat commands (<see cref="GmGiftAuthority"/>). The set commands are host only;
/// <c>/item</c> works for the host and for a delegate with a reason inside the daily limits; a plain GM is refused.
/// Allowed commands go into the admin audit as <c>gm_command</c> and count towards the same limits as panel gifts.
/// </summary>
[TestFixture]
[NonParallelizable]
public class GmGiftCommandK3Tests
{
    private const string Reason = "Event prize for the winner";

    private static HostSettings Settings(int? dailyItems = null) => new()
    {
        HostLoginName = "owner",
        HostGameAccounts = ["owner"],
        GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", GameAccounts = ["gm1"], DailyItemLimit = dailyItems, GrantedBy = "owner", GrantedAtUtc = DateTimeOffset.UtcNow }],
    };

    /// <summary>
    /// K3 review #9: a game account whose login equals the host's admin login is not the host; only the game accounts
    /// the host listed are. Likewise a game account named like a delegate's admin login is not that delegate.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AGameAccountNamedLikeTheHostsAdminLoginIsNotTheHostAsync()
    {
        var audit = new MemoryAudit();
        var settings = new HostSettings
        {
            HostLoginName = "owner",
            HostGameAccounts = ["ownergame"],
            GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", GameAccounts = ["gm1game"], GrantedBy = "owner", GrantedAtUtc = DateTimeOffset.UtcNow }],
        };
        var authority = new GmGiftAuthority(audit) { SettingsOverride = settings };

        Assert.That(await authority.CheckAsync("owner", "/setmoney", "Hero", "money=1", null, 0, 0, hostOnly: true).ConfigureAwait(false), Does.Contain("host"));
        Assert.That(await authority.CheckAsync("gm1", "/item", "Hero", "0:1+0", Reason, 1, 0, hostOnly: false).ConfigureAwait(false), Is.Not.Null);
        Assert.That(audit.Entries, Is.Empty);

        // The mapped accounts work.
        Assert.That(await authority.CheckAsync("ownergame", "/setmoney", "Hero", "money=1", null, 0, 0, hostOnly: true).ConfigureAwait(false), Is.Null);
        Assert.That(await authority.CheckAsync("gm1game", "/item", "Hero", "0:1+0", Reason, 1, 0, hostOnly: false).ConfigureAwait(false), Is.Null);
        Assert.That(audit.Entries.Last().PrincipalName, Is.EqualTo("gm1"), "a delegate's game command counts for the delegate");
    }

    /// <summary>The host may use a host-only command, and it is written to the audit.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheHostMayUseASetCommandAsync()
    {
        var audit = new MemoryAudit();
        var authority = new GmGiftAuthority(audit) { SettingsOverride = Settings() };

        var refusal = await authority.CheckAsync("owner", "/setmoney", "Hero", "money=5000000", null, 0, 0, hostOnly: true).ConfigureAwait(false);

        Assert.That(refusal, Is.Null);
        var entry = audit.Entries.Single();
        Assert.That(entry.Operation, Is.EqualTo(GmGiftAuthority.AuditOperation));
        Assert.That(entry.Frontend, Is.EqualTo("GameChat"));
        Assert.That(entry.PrincipalName, Is.EqualTo("owner"));
        Assert.That(entry.ArgumentsJson, Does.Contain("/setmoney").And.Contain("money=5000000"));
    }

    /// <summary>
    /// The in-memory demo has no audit storage: a host game account's command is allowed and only logged there.
    /// Negative control: outside the demo the same missing storage refuses the command (fails closed). A delegate's
    /// command is unchanged: it still goes through the stored reservation.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheDemoLogsTheHostsCommandWithoutAuditStorageAsync()
    {
        var unavailable = new Moq.Mock<IAdminAuditRepository>();
        unavailable.Setup(a => a.AddAsync(Moq.It.IsAny<AdminAuditEntry>(), Moq.It.IsAny<CancellationToken>()))
            .Returns(ValueTask.FromException(new InvalidOperationException("Audit storage is unavailable; no action was executed.")));

        var demo = new GmGiftAuthority(unavailable.Object, isDemo: true) { SettingsOverride = Settings() };
        Assert.That(await demo.CheckAsync("owner", "/item", "Hero", "13:80+0", null, 1, 0, hostOnly: false).ConfigureAwait(false), Is.Null);
        unavailable.Verify(a => a.AddAsync(Moq.It.IsAny<AdminAuditEntry>(), Moq.It.IsAny<CancellationToken>()), Moq.Times.Never);

        var real = new GmGiftAuthority(unavailable.Object) { SettingsOverride = Settings() };
        Assert.ThrowsAsync<InvalidOperationException>(async () => await real.CheckAsync("owner", "/item", "Hero", "13:80+0", null, 1, 0, hostOnly: false).ConfigureAwait(false), "not the demo");
    }

    /// <summary>A delegate may not use a host-only command, even with a reason; nothing is audited.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ADelegateMayNotUseASetCommandAsync()
    {
        var audit = new MemoryAudit();
        var authority = new GmGiftAuthority(audit) { SettingsOverride = Settings() };

        var refusal = await authority.CheckAsync("gm1", "/setresets", "Hero", "resets=50", Reason, 0, 0, hostOnly: true).ConfigureAwait(false);

        Assert.That(refusal, Does.Contain("host"));
        Assert.That(audit.Entries, Is.Empty);
    }

    /// <summary>A delegate may use <c>/item</c> with a reason inside the daily limit; the next item over the limit is refused.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ADelegateStaysInsideTheDailyItemLimitAsync()
    {
        var audit = new MemoryAudit();
        var authority = new GmGiftAuthority(audit) { SettingsOverride = Settings(dailyItems: 2) };

        Assert.That(await authority.CheckAsync("gm1", "/item", "Hero", "0:1+0", Reason, 1, 0, hostOnly: false).ConfigureAwait(false), Is.Null);
        Assert.That(await authority.CheckAsync("gm1", "/item", "Hero", "0:1+0", Reason, 1, 0, hostOnly: false).ConfigureAwait(false), Is.Null);
        var refusal = await authority.CheckAsync("gm1", "/item", "Hero", "0:1+0", Reason, 1, 0, hostOnly: false).ConfigureAwait(false);

        Assert.That(refusal, Does.Contain("limit"));
        Assert.That(audit.Entries, Has.Count.EqualTo(2));
    }

    /// <summary>GM commands and admin panel gifts share one daily limit.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PanelGiftsAndGmCommandsShareTheDailyLimitAsync()
    {
        var audit = new MemoryAudit();
        await audit.AddAsync(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            PrincipalId = "gm1",
            PrincipalName = "gm1",
            Frontend = "AdminPanel",
            Operation = AdminGiftAuthorityService.ReservationOperation,
            ArgumentsJson = JsonSerializer.Serialize(new { itemCount = 1, coinCount = 0 }),
            ResultJson = "{}",
            Outcome = "Succeeded",
        }).ConfigureAwait(false);
        var authority = new GmGiftAuthority(audit) { SettingsOverride = Settings(dailyItems: 1) };

        var refusal = await authority.CheckAsync("gm1", "/item", "Hero", "0:1+0", Reason, 1, 0, hostOnly: false).ConfigureAwait(false);

        Assert.That(refusal, Does.Contain("limit"));
    }

    /// <summary>A delegate without a reason of at least 10 characters is refused.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ADelegateNeedsAReasonAsync()
    {
        var audit = new MemoryAudit();
        var authority = new GmGiftAuthority(audit) { SettingsOverride = Settings() };

        var refusal = await authority.CheckAsync("gm1", "/item", "Hero", "0:1+0", "short", 1, 0, hostOnly: false).ConfigureAwait(false);

        Assert.That(refusal, Does.Contain("reason"));
        Assert.That(audit.Entries, Is.Empty);
    }

    /// <summary>A GM account that is neither the host nor a delegate is refused, and an account named "admin" is not the host.</summary>
    /// <param name="login">The GM's account login.</param>
    /// <returns>The test task.</returns>
    [TestCase("plaingm")]
    [TestCase("admin")]
    public async Task APlainGmIsRefusedAsync(string login)
    {
        var audit = new MemoryAudit();
        var authority = new GmGiftAuthority(audit) { SettingsOverride = Settings() };

        var refusal = await authority.CheckAsync(login, "/item", "Hero", "0:1+0", Reason, 1, 0, hostOnly: false).ConfigureAwait(false);

        Assert.That(refusal, Is.Not.Null);
        Assert.That(audit.Entries, Is.Empty);
    }

    /// <summary>The admin panel connects its rules to the game while it runs, and disconnects them when it stops.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheRegistrationConnectsTheGameAsync()
    {
        var previous = GmGiftCommandGate.Authority;
        try
        {
            var registration = new GmGiftAuthorityRegistration(new MemoryAudit(), new AdminAuditSettings(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GmGiftAuthority>.Instance);
            await registration.StartAsync(default).ConfigureAwait(false);
            Assert.That(GmGiftCommandGate.Authority, Is.InstanceOf<GmGiftAuthority>());
            await registration.StopAsync(default).ConfigureAwait(false);
            Assert.That(GmGiftCommandGate.Authority, Is.Null);
        }
        finally
        {
            GmGiftCommandGate.Authority = previous;
        }
    }

    private sealed class MemoryAudit : IAdminAuditRepository
    {
        public List<AdminAuditEntry> Entries { get; } = [];

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this.Entries.FirstOrDefault(e => e.Id == id));

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<(IReadOnlyList<AdminAuditEntry>, int)>((this.Entries.Skip(offset).Take(limit).ToList(), this.Entries.Count));
    }
}
