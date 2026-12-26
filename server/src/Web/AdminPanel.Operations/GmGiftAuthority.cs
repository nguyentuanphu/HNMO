// <copyright file="GmGiftAuthority.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.Administration;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// K3: the admin panel's gift rules for GM chat commands. The host names the game accounts that act as the host
/// (<see cref="HostSettings.HostGameAccounts"/>) and as each delegate (<see cref="GiftDelegateRule.GameAccounts"/>): a
/// host game account may always, a delegate's game account needs a reason and stays inside the delegate's daily
/// limits, anyone else is refused. An allowed command is written to the hash-chained admin audit as
/// <c>gm_command</c>, so it counts towards the same limits.
/// </summary>
/// <remarks>
/// In the in-memory demo (<c>-demo</c>) there is no audit storage: as for the panel's own actions there, a host game
/// account's command is written to the log instead. A delegate's command still needs the stored audit for its limits,
/// so it is refused there.
/// </remarks>
public sealed class GmGiftAuthority(IAdminAuditRepository audit, IAdminUserRepository? users = null, bool isDemo = false, ILogger? logger = null) : IGmGiftAuthority
{
    /// <summary>The audit operation of an allowed GM command.</summary>
    public const string AuditOperation = "gm_command";

    private readonly ConcurrentDictionary<string, ConcurrentQueue<Guid>> _pendingHostEntries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the host settings used instead of the saved file (tests).</summary>
    internal HostSettings? SettingsOverride { get; set; }

    /// <inheritdoc />
    public async ValueTask<string?> CheckAsync(
        string accountLogin,
        string command,
        string target,
        string values,
        string? reason,
        long itemCount,
        long coinCount,
        bool hostOnly,
        CancellationToken cancellationToken = default)
    {
        var settings = this.SettingsOverride ?? AdminGiftAuthorityService.LoadHostSettings();

        // A game account is the host, or a delegate, only when the host listed it as one. Its login is never compared
        // with an admin login: a game account named like the host's admin login is just a game account.
        if (!AdminGiftAuthorityService.IsHostGameAccount(accountLogin, settings))
        {
            if (hostOnly)
            {
                return "Only the host's game accounts may use this command.";
            }

            if (AdminGiftAuthorityService.FindDelegateByGameAccount(accountLogin, settings) is not { } rule)
            {
                return "Only the host's game accounts or a delegate's game accounts may use this command.";
            }

            // The delegate's own limits, shared with what they give in the admin panel; the actual command outcome is
            // written by RecordOutcomeAsync after execution.
            var refusal = await AdminGiftAuthorityService.ReserveDelegateGiftAsync(
                rule,
                rule.LoginName,
                rule.LoginName,
                "GameChat",
                AdminGiftAuthorityService.ReservationOperation,
                reason,
                new GiftAmounts(itemCount, coinCount),
                new { command, target, values, gameAccount = accountLogin },
                audit,
                cancellationToken).ConfigureAwait(false);
            return refusal?.Message;
        }

        var now = DateTime.UtcNow;
        var isGiftCommand = itemCount > 0 || coinCount > 0;
        var entry = new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now,
            CompletedAt = now,
            PrincipalId = accountLogin,
            PrincipalName = accountLogin,
            Frontend = "GameChat",
            Operation = AuditOperation,
            ArgumentsJson = JsonSerializer.Serialize(new { command, target, values, reason, itemCount, coinCount }),
            ResultJson = isGiftCommand ? """{"allowed":true,"pending":true}""" : """{"allowed":true}""",
            Outcome = isGiftCommand ? "Pending" : "Succeeded",
        };
        if (isDemo)
        {
            logger?.LogWarning("Non-durable demo GM command audit {AuditId}: account {Account}, operation {Operation}, outcome {Outcome}, arguments {ArgumentsJson}.", entry.Id, accountLogin, AuditOperation, entry.Outcome, entry.ArgumentsJson);
            return null;
        }

        await audit.AddAsync(entry, cancellationToken).ConfigureAwait(false);
        if (isGiftCommand)
        {
            var queue = this._pendingHostEntries.GetOrAdd(PendingKey(accountLogin, command, target, values), _ => new ConcurrentQueue<Guid>());
            queue.Enqueue(entry.Id);
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask RecordOutcomeAsync(
        string accountLogin,
        string command,
        string target,
        string values,
        string? reason,
        long itemCount,
        long coinCount,
        bool succeeded,
        string? failureReason = null,
        CancellationToken cancellationToken = default)
    {
        var outcome = succeeded ? "Succeeded" : "Failed";
        var resultJson = succeeded
            ? """{"allowed":true}"""
            : JsonSerializer.Serialize(new { allowed = true, failed = true, error = failureReason });
        if (isDemo)
        {
            logger?.LogWarning("Non-durable demo GM command outcome: account {Account}, operation {Operation}, command {Command}, outcome {Outcome}.", accountLogin, AuditOperation, command, outcome);
            return;
        }

        if (this._pendingHostEntries.TryGetValue(PendingKey(accountLogin, command, target, values), out var queue)
            && queue.TryDequeue(out var pendingId))
        {
            await audit.CompleteAsync(pendingId, outcome, resultJson, cancellationToken).ConfigureAwait(false);
            return;
        }

        var settings = this.SettingsOverride ?? AdminGiftAuthorityService.LoadHostSettings();
        var rule = AdminGiftAuthorityService.IsHostGameAccount(accountLogin, settings)
            ? null
            : AdminGiftAuthorityService.FindDelegateByGameAccount(accountLogin, settings);
        var principal = rule?.LoginName ?? accountLogin;
        var now = DateTime.UtcNow;
        var entry = new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now,
            CompletedAt = now,
            PrincipalId = principal,
            PrincipalName = principal,
            Frontend = "GameChat",
            Operation = AuditOperation,
            ArgumentsJson = JsonSerializer.Serialize(new { command, target, values, reason, itemCount, coinCount, gameAccount = accountLogin }),
            ResultJson = resultJson,
            Outcome = outcome,
        };

        await audit.AddAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    private static string PendingKey(string accountLogin, string command, string target, string values)
        => $"{accountLogin}\0{command}\0{target}\0{values}";
}

/// <summary>Connects <see cref="GmGiftAuthority"/> to the game while the admin panel runs.</summary>
internal sealed class GmGiftAuthorityRegistration(IAdminAuditRepository audit, AdminAuditSettings auditSettings, ILogger<GmGiftAuthority> logger, IAdminUserRepository? users = null) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        GmGiftCommandGate.Authority = new GmGiftAuthority(audit, users, auditSettings.IsDemo, logger);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        GmGiftCommandGate.Authority = null;
        return Task.CompletedTask;
    }
}
