// <copyright file="MaintenanceAccountPreview.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>
/// What the search for inactive accounts found. All checked accounts are in exactly one of the numbers or in the list.
/// </summary>
/// <param name="Candidates">The accounts which the clean-up would delete.</param>
/// <param name="Checked">How many player accounts there are; bots and templates are left out.</param>
/// <param name="Protected">Game masters, and accounts which are banned or deleted already.</param>
/// <param name="Active">Players who were there within the chosen time.</param>
/// <param name="OwnSomething">Inactive players who would lose something, such as a character, coins or an item.</param>
public sealed record MaintenanceAccountPreview(
    IReadOnlyList<MaintenanceAccountCandidate> Candidates,
    int Checked,
    int Protected,
    int Active,
    int OwnSomething);
