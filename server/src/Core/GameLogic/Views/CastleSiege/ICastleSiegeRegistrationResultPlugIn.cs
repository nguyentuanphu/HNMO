// <copyright file="ICastleSiegeRegistrationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows results of registering for the castle siege.
/// </summary>
public interface ICastleSiegeRegistrationResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result of registering.</summary>
    /// <param name="result">The result.</param>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRegistrationResultAsync(CastleSiegeRegistrationResult result, string guildName);

    /// <summary>Shows the result of giving up.</summary>
    /// <param name="result">The result.</param>
    /// <param name="isGivingUp">If set to <c>true</c>, the guild gives up.</param>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The task.</returns>
    ValueTask ShowUnregistrationResultAsync(CastleSiegeUnregistrationResult result, bool isGivingUp, string guildName);
}
