// <copyright file="SettingsCopy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>The settings of an admin page which wait to be taken over by another season.</summary>
/// <param name="Page">The route of the page.</param>
/// <param name="Season">The season they come from.</param>
/// <param name="AtUtc">When they were copied.</param>
/// <param name="PlugIns">The settings of each plug-in, without secrets and file names.</param>
/// <param name="Things">What the settings point to, as far as the first season has it.</param>
public sealed record SettingsCopy(string Page, string Season, DateTime AtUtc, IReadOnlyDictionary<Guid, string> PlugIns, IReadOnlyList<SettingsCopyThing> Things);
