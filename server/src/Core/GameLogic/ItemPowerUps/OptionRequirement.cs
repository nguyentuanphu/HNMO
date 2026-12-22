// <copyright file="OptionRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Options which are needed for a combination bonus.
/// </summary>
/// <typeparam name="TOptionKind">The type which identifies options, usually by type and sub type.</typeparam>
/// <param name="Kind">The needed option.</param>
/// <param name="Count">How many of them are needed.</param>
public sealed record OptionRequirement<TOptionKind>(TOptionKind Kind, int Count = 1);
