// <copyright file="IsLinkToParentAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Marks a reference to the object which owns this one.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class IsLinkToParentAttribute : Attribute
{
}
