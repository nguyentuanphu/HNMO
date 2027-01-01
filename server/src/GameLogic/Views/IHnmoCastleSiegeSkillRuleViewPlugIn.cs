// <copyright file="IHnmoCastleSiegeSkillRuleViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// Sends the host's <c>F5 87</c> setting (1 byte: <c>0</c> = blocked on ordinary maps, <c>1</c> = allowed on ordinary maps)
/// for Castle Siege skills (44, 45, 46, 57, 73, 74, 269). A client that never receives it behaves as OFF (<c>0</c>).
/// </summary>
public interface IHnmoCastleSiegeSkillRuleViewPlugIn : IViewPlugIn
{
    /// <summary>Sends the rule state.</summary>
    /// <param name="allowedOnOrdinaryMaps">Whether the seven Castle Siege skills may be cast on ordinary maps.</param>
    /// <returns>A task representing the send.</returns>
    ValueTask ShowCastleSiegeSkillRuleAsync(bool allowedOnOrdinaryMaps);
}
