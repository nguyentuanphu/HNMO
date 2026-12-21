// <copyright file="IgnoreWhenCloningAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Annotations;

/// <summary>
/// Excludes a writable property from generated <see cref="CloneableAttribute"/> value-assignment code.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class IgnoreWhenCloningAttribute : Attribute
{
}
