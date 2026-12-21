// <copyright file="TypeNameFactoryAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Annotations;

/// <summary>
/// Marks a static partial factory method whose first parameter is a runtime <c>Type.FullName</c> string
/// so compile-time generation emits a closed constructor switch over assembly types.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TypeNameFactoryAttribute : Attribute
{
}
