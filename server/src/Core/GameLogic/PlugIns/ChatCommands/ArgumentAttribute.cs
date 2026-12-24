// <copyright file="ArgumentAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>Makes a property a value of a command. The values come in the order of the properties.</summary>
/// <param name="shortName">The name with which the value can be written, as in <c>name=value</c>.</param>
/// <param name="isRequired">If set to <c>true</c>, the command doesn't work without the value.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ArgumentAttribute(string shortName = "", bool isRequired = true) : Attribute
{
    /// <summary>Gets the name with which the value can be written.</summary>
    public string ShortName { get; } = shortName;

    /// <summary>Gets a value indicating whether the command needs the value.</summary>
    public bool IsRequired { get; } = isRequired;
}
