// <copyright file="ChatCommandArgumentProperty.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;

/// <summary>A property which holds a value of a command.</summary>
/// <param name="Name">The name of the property.</param>
/// <param name="Type">The type of the property.</param>
/// <param name="Argument">How the value is written; <c>null</c> if players can't write it.</param>
/// <param name="ValidValues">The possible values; <c>null</c> if there are others.</param>
/// <param name="Range">The lowest and the highest value; <c>null</c> if there are no limits.</param>
/// <param name="ValueReference">What the number stands for, if anything.</param>
/// <param name="SetValue">Sets the property.</param>
public sealed record ChatCommandArgumentProperty(
    string Name,
    Type Type,
    ArgumentAttribute? Argument,
    ValidValuesAttribute? ValidValues,
    RangeAttribute? Range,
    ValueReferenceAttribute? ValueReference,
    Action<ArgumentsBase, object?> SetValue);
