// <copyright file="PaymentsDay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>The credited top-ups of one day and method.</summary>
/// <param name="Day">The day in the host's timezone.</param>
/// <param name="Method">The method.</param>
/// <param name="Count">How many.</param>
/// <param name="Vnd">Their VND.</param>
/// <param name="Coins">Their coins.</param>
internal sealed record PaymentsDay(DateOnly Day, string Method, int Count, long Vnd, long Coins);
