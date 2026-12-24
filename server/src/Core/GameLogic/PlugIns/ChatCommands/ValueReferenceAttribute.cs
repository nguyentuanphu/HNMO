// <copyright file="ValueReferenceAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>Says what the number in a property stands for.</summary>
/// <param name="kind">What it stands for.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ValueReferenceAttribute(ChatCommandValueReference kind) : Attribute
{
    /// <summary>Gets what the number stands for.</summary>
    public ChatCommandValueReference Kind { get; } = kind;

    /// <summary>Gets or sets the name of the property which belongs to it, for example the group of an item.</summary>
    public string? GroupWith { get; set; }
}
