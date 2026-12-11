// <copyright file="GmGiftAuthority.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.Administration;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using Microsoft.Extensions.Hosting;

/// <summary>
/// K3: the admin panel's gift rules for GM chat commands. The GM's account login is checked like an admin login: the
/// host may always, a delegate needs a reason and stays inside the daily limits, anyone else is refused. An allowed
/// command is written to the hash-chained admin audit as <c>gm_command</c>, so it counts towards the same limits.
/// </summary>
public sealed class GmGiftAuthority(IAdminAuditRepository audit, IAdminUserRepository? users = null) : IGmGiftAuthority
{
    /// <summary>The audit operation of an allowed GM command.</summary>
    public const string AuditOperation = "gm_command";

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
        var actor = new AdminActor(accountLogin, accountLogin, "GameChat", []);
        var isHost = await AdminGiftAuthorityService.IsHostAsync(accountLogin, accountLogin, users, settings, cancellationToken).ConfigureAwait(false);
        if (hostOnly && !isHost)
        {
            return "Only the host account may use this command.";
        }

        try
        {
            await AdminGiftAuthorityService.AuthorizeGiftAsync(actor, reason, itemCount, coinCount, audit, users, settings, cancellationToken).ConfigureAwait(false);
        }
        catch (AdminOperationException ex)
        {
            return ex.Message;
        }

        var now = DateTime.UtcNow;
        await audit.AddAsync(
            new AdminAuditEntry
            {
                Id = Guid.NewGuid(),
                StartedAt = now,
                CompletedAt = now,
                PrincipalId = accountLogin,
                PrincipalName = accountLogin,
                Frontend = "GameChat",
                Operation = AuditOperation,
                ArgumentsJson = JsonSerializer.Serialize(new { command, target, values, reason, itemCount, coinCount }),
                ResultJson = """{"allowed":true}""",
                Outcome = "Succeeded",
            },
            cancellationToken).ConfigureAwait(false);
        return null;
    }
}

/// <summary>Connects <see cref="GmGiftAuthority"/> to the game while the admin panel runs.</summary>
internal sealed class GmGiftAuthorityRegistration(IAdminAuditRepository audit, IAdminUserRepository? users = null) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        GmGiftCommandGate.Authority = new GmGiftAuthority(audit, users);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        GmGiftCommandGate.Authority = null;
        return Task.CompletedTask;
    }
}
