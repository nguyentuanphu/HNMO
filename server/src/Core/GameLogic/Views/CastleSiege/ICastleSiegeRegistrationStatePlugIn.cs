// <copyright file="ICastleSiegeRegistrationStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows the registration of the own guild.
/// </summary>
public interface ICastleSiegeRegistrationStatePlugIn : IViewPlugIn
{
    /// <summary>Shows the state.</summary>
    /// <param name="result">The result.</param>
    /// <param name="guildName">The name of the guild.</param>
    /// <param name="marks">The number of marks.</param>
    /// <param name="isGivingUp">If set to <c>true</c>, the guild gives up.</param>
    /// <param name="registrationRank">The place in the list.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRegistrationStateAsync(CastleSiegeRegistrationStateResult result, string guildName, int marks, bool isGivingUp, byte registrationRank);
}
