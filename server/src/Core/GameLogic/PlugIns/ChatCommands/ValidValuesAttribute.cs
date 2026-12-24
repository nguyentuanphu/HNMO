// <copyright file="ValidValuesAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>Names all values which are possible for a property.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ValidValuesAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="ValidValuesAttribute"/> class.</summary>
    /// <param name="validValues">The values.</param>
    public ValidValuesAttribute(params string[] validValues)
    {
        this.ValidValues = validValues;
    }

    /// <summary>Gets the values.</summary>
    public IReadOnlyList<string> ValidValues { get; }
}
