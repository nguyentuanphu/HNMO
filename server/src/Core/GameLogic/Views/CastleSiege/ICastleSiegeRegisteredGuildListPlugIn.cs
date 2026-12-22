// <copyright file="ICastleSiegeRegisteredGuildListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the guilds which are registered for the castle siege.
/// </summary>
public interface ICastleSiegeRegisteredGuildListPlugIn : IViewPlugIn
{
    /// <summary>Shows the list.</summary>
    /// <param name="registrations">The registered guilds.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRegisteredGuildListAsync(IReadOnlyCollection<CastleSiegeGuildRegistration> registrations);
}
