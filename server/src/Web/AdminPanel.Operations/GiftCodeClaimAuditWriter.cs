// <copyright file="GiftCodeClaimAuditWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Writes one admin audit row per delivered gift code claim (K4, owner decision 12 Dec 2026): the weekly gift summary
/// counts these, so a code counts what players really got, not the most it could give. The row is in the name of the
/// admin who saved the code.
/// </summary>
public static class GiftCodeClaimAuditWriter
{
    /// <summary>The audit operation of a claim row.</summary>
    public const string AuditOperation = "gift_code_claim";

    /// <summary>Builds the audit row of a claim.</summary>
    /// <param name="claim">The claim.</param>
    /// <returns>The audit entry.</returns>
    public static AdminAuditEntry ToEntry(GiftCodeClaim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);
        var admin = string.IsNullOrWhiteSpace(claim.GrantedBy) ? "(unknown admin)" : claim.GrantedBy;
        return new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = claim.AtUtc,
            CompletedAt = claim.AtUtc,
            PrincipalId = admin,
            PrincipalName = admin,
            Frontend = "GameClaim",
            Operation = AuditOperation,
            ArgumentsJson = JsonSerializer.Serialize(new
            {
                code = claim.Code,
                reference = claim.Reference,
                account = claim.AccountLogin,
                character = claim.CharacterName,
                reason = claim.Reason,
                itemCount = claim.ItemCount,
                coinCount = claim.CoinCount,
                coinType = claim.CoinType,
                zen = claim.Zen,
            }),
            ResultJson = """{"delivered":true}""",
            Outcome = "Succeeded",
        };
    }
}

/// <summary>Connects <see cref="GiftCodeClaimAudit"/> to the admin audit while the host runs.</summary>
internal sealed class GiftCodeClaimAuditRegistration(IAdminAuditRepository audit, AdminAuditSettings auditSettings, ILogger<GiftCodeClaimAuditRegistration> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        GiftCodeClaimAudit.OnProblem = (message, exception) => logger.LogWarning(exception, "{Message}", message);
        GiftCodeClaimAudit.Sink = async (claim, ct) =>
        {
            var entry = GiftCodeClaimAuditWriter.ToEntry(claim);
            if (auditSettings.IsDemo)
            {
                logger.LogWarning("Non-durable demo gift code claim audit {AuditId}: {ArgumentsJson}.", entry.Id, entry.ArgumentsJson);
                return;
            }

            await audit.AddAsync(entry, ct).ConfigureAwait(false);
        };
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await GiftCodeClaimAudit.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        GiftCodeClaimAudit.Sink = null;
    }
}
