// <copyright file="HiddenAtCreationAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Composition;

/// <summary>
/// Marks a property which is hidden while an object is created.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class HiddenAtCreationAttribute : Attribute
{
}
