// <copyright file="AdminPanelRealmContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Carries the active realm season key for Admin Panel pages and checks.</summary>
/// <param name="SeasonKey">The configured realm season key (for example <c>"s6"</c>, <c>"s9"</c>, <c>"arena"</c>, or <c>"classic"</c>).</param>
public sealed record AdminPanelRealmContext(string SeasonKey);
