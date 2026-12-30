// <copyright file="InspectedItemOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EquipmentInspect;

/// <summary>Read-only description of a single item option returned by an equipment inspect query.</summary>
/// <param name="OptionKind">The normalized option category key (for example <c>excellent</c>, <c>ancient</c>, <c>harmony</c>, <c>guardian</c>, or <c>socket</c>).</param>
/// <param name="OptionNumber">The option number from its definition.</param>
/// <param name="SubOptionType">The sub-option type from its definition.</param>
/// <param name="Level">The option level stored on the item.</param>
/// <param name="Index">The option index stored on the item (for example socket slot index).</param>
/// <param name="Description">The formatted effect text, if available.</param>
public sealed record InspectedItemOption(
    string OptionKind,
    int OptionNumber,
    int SubOptionType,
    int Level,
    int Index,
    string Description);
