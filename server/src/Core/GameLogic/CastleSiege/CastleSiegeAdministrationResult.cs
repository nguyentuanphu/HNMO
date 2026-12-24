// <copyright file="CastleSiegeAdministrationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>What came out of a change by the administration of the castle siege.</summary>
/// <param name="Error">What was wrong.</param>
public sealed record CastleSiegeAdministrationResult(CastleSiegeAdministrationError Error)
{
    /// <summary>Gets the result of a change which was made.</summary>
    public static CastleSiegeAdministrationResult Succeeded { get; } = new(CastleSiegeAdministrationError.None);

    /// <summary>Gets a value indicating whether the change was made.</summary>
    public bool IsSuccess => this.Error == CastleSiegeAdministrationError.None;

    /// <summary>Creates the result of a change which wasn't made.</summary>
    /// <param name="error">What was wrong.</param>
    /// <returns>The result.</returns>
    public static CastleSiegeAdministrationResult Failed(CastleSiegeAdministrationError error) => new(error);
}
