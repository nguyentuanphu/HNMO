// <copyright file="GiftBoxCollectAuditWriter.cs" company="HNMO">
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
/// Writes one admin audit row per delivered Gift Box letter collection (K4 weekly gift summary): collected letters
/// count as delivered rather than remaining only in obligations.
/// </summary>
public static class GiftBoxCollectAuditWriter
{
    /// <summary>The audit operation of a collection row.</summary>
    public const string AuditOperation = "gift_box_collect";

    /// <summary>Builds the audit row of a Gift Box collection.</summary>
    /// <param name="collect">The collection.</param>
    /// <returns>The audit entry.</returns>
    public static AdminAuditEntry ToEntry(GiftBoxCollect collect)
    {
        ArgumentNullException.ThrowIfNull(collect);
        var admin = string.IsNullOrWhiteSpace(collect.GrantedBy) ? "(gift box)" : collect.GrantedBy;
        return new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = collect.AtUtc,
            CompletedAt = collect.AtUtc,
            PrincipalId = admin,
            PrincipalName = admin,
            Frontend = "GameClaim",
            Operation = AuditOperation,
            ArgumentsJson = JsonSerializer.Serialize(new
            {
                letterId = collect.LetterId,
                account = collect.AccountLogin,
                character = collect.CharacterName,
                title = collect.Title,
                itemCount = collect.ItemCount,
                coinCount = collect.CoinCount,
                coinType = collect.CoinType,
                zen = collect.Zen,
            }),
            ResultJson = """{"delivered":true}""",
            Outcome = "Succeeded",
        };
    }
}

/// <summary>Connects <see cref="GiftBoxCollectAudit"/> to the admin audit while the host runs.</summary>
internal sealed class GiftBoxCollectAuditRegistration(IAdminAuditRepository audit, AdminAuditSettings auditSettings, ILogger<GiftBoxCollectAuditRegistration> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        GiftBoxCollectAudit.OnProblem = (message, exception) => logger.LogWarning(exception, "{Message}", message);
        GiftBoxCollectAudit.Sink = async (collect, ct) =>
        {
            var entry = GiftBoxCollectAuditWriter.ToEntry(collect);
            if (auditSettings.IsDemo)
            {
                logger.LogWarning("Non-durable demo Gift Box collect audit {AuditId}: {ArgumentsJson}.", entry.Id, entry.ArgumentsJson);
                return;
            }

            await audit.AddAsync(entry, ct).ConfigureAwait(false);
        };
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await GiftBoxCollectAudit.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        GiftBoxCollectAudit.Sink = null;
    }
}
