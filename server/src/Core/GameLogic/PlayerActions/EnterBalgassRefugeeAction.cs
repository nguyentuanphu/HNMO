// <copyright file="EnterBalgassRefugeeAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

/// <summary>Brings a player to the refuge of the third change of the class.</summary>
public class EnterBalgassRefugeeAction : EnterQuestMapAction
{
    /// <summary>Initializes a new instance of the <see cref="EnterBalgassRefugeeAction"/> class.</summary>
    public EnterBalgassRefugeeAction()
        : base(6, 42, 400, 0)
    {
    }
}
