// <copyright file="SkillIndexExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;
using HNMO.GameLogic.Views.Character;

/// <summary>Finds the skills of old clients, which only know their places in the list.</summary>
internal static class SkillIndexExtensions
{
    /// <summary>Gets the number of a skill.</summary>
    /// <param name="player">The player.</param>
    /// <param name="index">The place in the list.</param>
    /// <returns>The number; <c>null</c> if there is no skill at this place.</returns>
    public static ushort? GetSkillNumber(this Player player, byte index) => (ushort?)player.ViewPlugIns.GetPlugIn<ISkillListViewPlugIn>()?.GetSkillByIndex(index)?.Number;
}
