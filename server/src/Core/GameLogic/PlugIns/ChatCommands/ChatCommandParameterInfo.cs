// <copyright file="ChatCommandParameterInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;

/// <summary>Describes one value of a command.</summary>
/// <param name="Name">The name of the value.</param>
/// <param name="ShortName">The name with which players can write it; empty if there is none.</param>
/// <param name="Type">The type of the value, also of one which can be left out.</param>
/// <param name="IsRequired">Whether the command needs it.</param>
/// <param name="ValidValues">The possible values; empty if there are others.</param>
/// <param name="Minimum">The lowest value; <c>null</c> without a limit.</param>
/// <param name="Maximum">The highest value; <c>null</c> without a limit.</param>
/// <param name="ValueReference">What the value stands for.</param>
/// <param name="ValueReferenceGroupWith">The name of the value which belongs to it, if there is one.</param>
public sealed record ChatCommandParameterInfo(
    string Name,
    string ShortName,
    Type Type,
    bool IsRequired,
    IReadOnlyList<string> ValidValues,
    long? Minimum,
    long? Maximum,
    ChatCommandValueReference ValueReference,
    string? ValueReferenceGroupWith)
{
    /// <summary>Describes a value.</summary>
    /// <param name="property">The property of the value.</param>
    /// <returns>The description.</returns>
    internal static ChatCommandParameterInfo Create(ChatCommandArgumentProperty property) => new(
        property.Name,
        property.Argument?.ShortName ?? string.Empty,
        Nullable.GetUnderlyingType(property.Type) ?? property.Type,
        property.Argument?.IsRequired is true,
        property.ValidValues?.ValidValues ?? [],
        ToLimit(property.Range?.Minimum),
        ToLimit(property.Range?.Maximum),
        property.ValueReference?.Kind ?? ChatCommandValueReference.None,
        property.ValueReference?.GroupWith);

    private static long? ToLimit(object? value) => value is null ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture);
}
