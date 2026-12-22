// <copyright file="IConvertibleTo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

/// <summary>Can be converted to another type.</summary>
/// <typeparam name="TTarget">The other type.</typeparam>
/// <remarks>Unconfirmed: the namespace, because the spec has two of them for this type, and the <c>out</c> of the parameter.</remarks>
public interface IConvertibleTo<out TTarget>
{
    /// <summary>Converts this object.</summary>
    /// <returns>The converted object.</returns>
    TTarget Convert();
}
