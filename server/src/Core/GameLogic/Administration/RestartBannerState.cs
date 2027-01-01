// <copyright file="RestartBannerState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Deduplicated yellow restart-required banner state computed against the startup baseline.</summary>
/// <param name="ShowBanner">True only while at least one startup-only field differs from the running process baseline.</param>
/// <param name="Severity">Always <c>"warning"</c> (yellow) when shown.</param>
/// <param name="ChangedDomains">Deduplicated logical domains that differ from baseline.</param>
/// <param name="MessageEn">English banner text.</param>
/// <param name="MessageVi">Vietnamese banner text.</param>
public sealed record RestartBannerState(
    bool ShowBanner,
    string Severity,
    IReadOnlyList<string> ChangedDomains,
    string MessageEn,
    string MessageVi);
