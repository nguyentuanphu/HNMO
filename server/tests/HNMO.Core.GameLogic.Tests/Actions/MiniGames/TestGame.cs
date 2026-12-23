// <copyright file="TestGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;

/// <summary>A mini game whose state a test sets.</summary>
internal sealed class TestGame(MiniGameDefinition definition, GameMap map) : MiniGameContext(definition, map)
{
    public bool IsOpenForever { get; set; }

    public bool NeedsNoPendant { get; set; }

    public override bool AllowEnterWhilePlaying => this.IsOpenForever;

    public override bool SkipMapEntryRequirements => this.NeedsNoPendant;

    public void Set(MiniGameState state) => this.State = state;
}
