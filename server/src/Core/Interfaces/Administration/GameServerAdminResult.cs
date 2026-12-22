// <copyright file="GameServerAdminResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The result of an administrative operation.</summary>
/// <param name="Succeeded">If set to <c>true</c>, it succeeded.</param>
/// <param name="Error">The error, if it didn't succeed.</param>
public sealed record GameServerAdminResult(bool Succeeded, string? Error = null)
{
    /// <summary>Gets the result of a success.</summary>
    public static GameServerAdminResult Success { get; } = new(true);
}
