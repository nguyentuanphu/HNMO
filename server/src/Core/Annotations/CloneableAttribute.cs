// <copyright file="CloneableAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Annotations;

/// <summary>
/// Marks a partial class so compile-time source generation emits <c>ICloneable&lt;T&gt;</c>
/// and <c>IAssignable&lt;T&gt;</c> configuration copy implementations.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class CloneableAttribute : Attribute
{
}
