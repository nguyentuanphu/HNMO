// <copyright file="AdminPanelSeason.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.Interfaces;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The season of this admin panel (each season runs its own program with its own panel; the program's season comes
/// from <see cref="HnmoSeasonInstance.Current"/>). Registered only where another season is wanted, e.g. in tests.
/// </summary>
/// <param name="Season">The season key.</param>
public sealed record AdminPanelSeason(string Season)
{
    /// <summary>Gets the season of this panel: a registered <see cref="AdminPanelSeason"/>, else the program's season.</summary>
    /// <param name="services">The services.</param>
    /// <returns>The season key.</returns>
    public static string Of(IServiceProvider services) =>
        services.GetService<AdminPanelSeason>()?.Season ?? HnmoSeasonInstance.Current;

    /// <summary>Gets which of the <see cref="SeasonPanels"/> this panel is: the Shared Host's own, else its season's.</summary>
    /// <param name="services">The services.</param>
    /// <returns><see cref="SeasonPanels.SharedHost"/> or the season key.</returns>
    public static string PanelOf(IServiceProvider services) =>
        services.GetService<AdminPanelSeason>()?.Season
        ?? (HnmoSeasonInstance.IsStandaloneSharedHostEnabled() ? SeasonPanels.SharedHost : HnmoSeasonInstance.Current);
}
