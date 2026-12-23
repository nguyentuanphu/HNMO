// <copyright file="EnterBarracksOfBalgassAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

/// <summary>Brings a player to the barracks of the third change of the class.</summary>
public class EnterBarracksOfBalgassAction : EnterQuestMapAction
{
    /// <summary>Initializes a new instance of the <see cref="EnterBarracksOfBalgassAction"/> class.</summary>
    public EnterBarracksOfBalgassAction()
        : base(5, 41, 350, 3_000_000)
    {
    }
}
