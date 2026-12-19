// <copyright file="VipDailyReceipt.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

/// <summary>Metadata for a durable, once-per-host-day pending coin credit.</summary>
/// <param name="Kind">The versioned format.</param>
/// <param name="AccountId">The credited account.</param>
/// <param name="SydneyDay">The eligible host calendar day.</param>
/// <param name="VipOperationId">The paid subscription authorizing this bonus.</param>
/// <param name="NameEn">The purchased English level name.</param>
/// <param name="NameVi">The purchased Vietnamese level name.</param>
/// <param name="TimeZoneId">The host time zone identifier under which the daily bonus was claimed.</param>
/// <param name="Realm">Optional normalized realm identifier (<c>s6</c>, <c>s9</c>, <c>arena</c>).</param>
public sealed record VipDailyReceipt(string Kind, Guid AccountId, string SydneyDay, Guid VipOperationId, string NameEn, string NameVi, string? TimeZoneId = null, string? Realm = null);
