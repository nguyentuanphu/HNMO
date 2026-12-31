// <copyright file="FunClonePurgeService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.FunMode;

using System;
using System.Collections.Generic;
using HNMO.DataModel.Entities;

/// <summary>
/// Result of the Admin Panel 1-click <c>Purge all Fun-Clone items</c> action.
/// </summary>
/// <param name="Succeeded">Whether the purge executed.</param>
/// <param name="PurgedCount">Exact count of <c>[Fun/Clone]</c> items removed.</param>
/// <param name="ErrorCode">Optional machine-readable error code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="MessageEn">Localized English status message.</param>
/// <param name="MessageVi">Localized Vietnamese status message.</param>
public sealed record FunClonePurgeResult(
    bool Succeeded,
    int PurgedCount,
    string? ErrorCode,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Executes the <c>Administrator</c>-guarded 1-click purge of all <c>[Fun/Clone]</c> items
/// across inventories, vaults, and active sessions while leaving 100% of normal player items untouched.
/// </summary>
public sealed class FunClonePurgeService
{
    /// <summary>Required confirmation keyword for inline purge confirmation.</summary>
    public const string RequiredConfirmationKeyword = "PURGE";

    private readonly Func<DateTimeOffset> _utcNow;

    /// <summary>
    /// Initializes a new instance of the <see cref="FunClonePurgeService"/> class.
    /// </summary>
    /// <param name="utcNow">Optional UTC clock for deterministic tests.</param>
    public FunClonePurgeService(Func<DateTimeOffset>? utcNow = null)
    {
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Counts how many items across <paramref name="itemContainers"/> carry <c>FunCloneTag</c>
    /// so the Admin Panel confirm modal can preview the affected count before purging.
    /// </summary>
    /// <param name="itemContainers">Inventories, vaults, and active session item collections.</param>
    /// <returns>The count of <c>[Fun/Clone]</c> items.</returns>
    public static int CountFunCloneItems(IEnumerable<IEnumerable<Item>> itemContainers)
    {
        ArgumentNullException.ThrowIfNull(itemContainers);

        var count = 0;
        foreach (var container in itemContainers)
        {
            if (container is null)
            {
                continue;
            }

            foreach (var item in container)
            {
                if (FunCloneTag.IsFunClone(item))
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>
    /// Atomically removes strictly items carrying <c>FunCloneTag</c> across all provided containers.
    /// Requires <c>Administrator</c> policy and explicit confirmation (<paramref name="confirmed"/> or <c>"PURGE"</c>).
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="isAdministrator">Whether the actor satisfies the <c>Administrator</c> authorization policy.</param>
    /// <param name="confirmed">Explicit confirmation flag.</param>
    /// <param name="confirmationText">Optional typed confirmation keyword (<c>"PURGE"</c>).</param>
    /// <param name="actorName">Admin actor name for audit logging.</param>
    /// <param name="itemContainers">Mutable inventories, vaults, and active session item lists.</param>
    /// <param name="auditService">Optional <see cref="FunLuckyModeService"/> to record the purge audit entry.</param>
    /// <returns>A <see cref="FunClonePurgeResult"/> with purged count and EN/VI messages.</returns>
    public FunClonePurgeResult PurgeAllFunClones(
        string seasonKey,
        bool isAdministrator,
        bool confirmed,
        string? confirmationText,
        string actorName,
        IEnumerable<ICollection<Item>> itemContainers,
        FunLuckyModeService? auditService = null)
    {
        ArgumentNullException.ThrowIfNull(itemContainers);

        if (!isAdministrator)
        {
            return new FunClonePurgeResult(
                false,
                0,
                "forbidden",
                "Administrator authorization is required to purge Fun-Clone items.",
                "Cần quyền Administrator để xóa toàn bộ vật phẩm Fun-Clone.");
        }

        var isConfirmed = confirmed
            || string.Equals(confirmationText?.Trim(), RequiredConfirmationKeyword, StringComparison.Ordinal);
        if (!isConfirmed)
        {
            return new FunClonePurgeResult(
                false,
                0,
                "confirmation_required",
                "Explicit confirmation is required before purging Fun-Clone items.",
                "Cần xác nhận rõ ràng trước khi xóa vật phẩm Fun-Clone.");
        }

        var purged = 0;
        foreach (var container in itemContainers)
        {
            if (container is null)
            {
                continue;
            }

            var toRemove = container.Where(FunCloneTag.IsFunClone).ToList();
            foreach (var item in toRemove)
            {
                if (container.Remove(item))
                {
                    purged++;
                }
            }
        }

        var actor = string.IsNullOrWhiteSpace(actorName) ? "admin" : actorName.Trim();
        auditService?.RecordAudit(new FunModeAuditEntry(
            "Purge",
            seasonKey?.Trim() ?? string.Empty,
            actor,
            "All [Fun/Clone] items",
            purged,
            null,
            this._utcNow()));

        return new FunClonePurgeResult(
            true,
            purged,
            null,
            $"Purged {purged} [Fun/Clone] item(s).",
            $"Đã xóa {purged} vật phẩm [Vui/Bản sao].");
    }
}
