// <copyright file="TransientAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Composition;

/// <summary>
/// Marks a property which only exists at runtime and is not stored.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class TransientAttribute : Attribute
{
}
