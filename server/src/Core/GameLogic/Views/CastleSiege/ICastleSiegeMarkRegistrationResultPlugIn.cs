// <copyright file="ICastleSiegeMarkRegistrationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows the result of handing in marks.
/// </summary>
public interface ICastleSiegeMarkRegistrationResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="result">The result.</param>
    /// <param name="guildName">The name of the guild.</param>
    /// <param name="marks">The number of marks.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMarkRegistrationResultAsync(CastleSiegeMarkRegistrationResult result, string guildName, int marks);
}
