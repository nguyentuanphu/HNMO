// <copyright file="BotStoreQuotaState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Optimistically versioned daily purchase quotas shared across restarts and processes.</summary>
public sealed class BotStoreQuotaState
{
    /// <summary>Gets or sets the monotonic optimistic concurrency version.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets normal purchase counts keyed by <c>{dayKey}:{accountKey}</c>.</summary>
    public Dictionary<string, int> NormalByAccountDay { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets special-ware purchase counts keyed by <c>{dayKey}:{accountKey}</c>.</summary>
    public Dictionary<string, int> SpecialByAccountDay { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets special-ware purchase counts keyed by <c>{dayKey}:{seasonKey}</c>.</summary>
    public Dictionary<string, int> SpecialBySeasonDay { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
