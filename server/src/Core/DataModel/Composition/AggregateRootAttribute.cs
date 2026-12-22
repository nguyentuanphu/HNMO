// <copyright file="AggregateRootAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Composition;

/// <summary>
/// Marks a class whose objects stand on their own, at the top of the objects which belong to them.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AggregateRootAttribute : Attribute
{
}
