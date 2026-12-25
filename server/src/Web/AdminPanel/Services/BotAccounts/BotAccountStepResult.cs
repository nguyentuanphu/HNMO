// <copyright file="BotAccountStepResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

/// <summary>
/// How a part of the test with real accounts went.
/// </summary>
/// <param name="Step">The part.</param>
/// <param name="IsGood"><c>null</c> while it goes on.</param>
/// <param name="Time">How long it took.</param>
/// <param name="English">What is to say about it, in English.</param>
/// <param name="Vietnamese">What is to say about it, in Vietnamese.</param>
public sealed record BotAccountStepResult(BotAccountStep Step, bool? IsGood, TimeSpan Time, string? English = null, string? Vietnamese = null);
