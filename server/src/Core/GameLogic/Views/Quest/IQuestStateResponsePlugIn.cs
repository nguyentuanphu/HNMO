// <copyright file="IQuestStateResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the state of a group of quests.
/// </summary>
public interface IQuestStateResponsePlugIn : IViewPlugIn
{
    /// <summary>Shows the state.</summary>
    /// <param name="questState">The state, if there is one.</param>
    /// <returns>The task.</returns>
    ValueTask ShowQuestStateAsync(CharacterQuestState? questState);
}
