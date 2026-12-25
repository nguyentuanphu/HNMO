// <copyright file="SettingsCopyThing.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Something of the game to which settings point: an item, a map, a monster or NPC, a skill, an effect or a character class.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Group">The group of an item; 0 for everything else.</param>
/// <param name="Number">Its number.</param>
/// <param name="NameEn">Its English name.</param>
/// <param name="NameVi">Its Vietnamese name.</param>
public sealed record SettingsCopyThing(string Kind, int Group, int Number, string NameEn, string NameVi);
