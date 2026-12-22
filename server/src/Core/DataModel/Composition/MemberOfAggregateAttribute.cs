// <copyright file="MemberOfAggregateAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Composition;

/// <summary>
/// Marks a property whose objects belong to the object with the property. They are deleted together with it.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MemberOfAggregateAttribute : Attribute
{
}
