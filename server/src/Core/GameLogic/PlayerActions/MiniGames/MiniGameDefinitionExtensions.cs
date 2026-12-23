// <copyright file="MiniGameDefinitionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;

/// <summary>Extensions for the definition of a mini game.</summary>
public static class MiniGameDefinitionExtensions
{
    /// <summary>Selects the highest level of a mini game which fits to the level of the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameType">The type of the mini game.</param>
    /// <param name="eventLevel">The level which is taken if none fits.</param>
    /// <returns>The mini game; <c>null</c> if there is none.</returns>
    /// <remarks>A mini game which needs a master class is also selected for the others, who can't enter it.</remarks>
    public static MiniGameDefinition? GetSuitableMiniGameDefinition(this Player player, MiniGameType miniGameType, byte eventLevel)
    {
        var available = player.GameContext.Configuration.MiniGameDefinitions.Where(x => x.Type == miniGameType && x.IsAvailable(player.GameContext)).ToList();
        return available.Where(x => x.IsInLevelRange(player)).MaxBy(x => x.GameLevel) ?? available.FirstOrDefault(x => x.GameLevel == eventLevel);
    }

    /// <summary>Checks whether a mini game is switched on, whatever the realm says.</summary>
    /// <param name="definition">The mini game.</param>
    /// <returns><c>true</c> if it is.</returns>
    /// <remarks>Unconfirmed: the realm isn't known here, so whoever knows the game context asks with it.</remarks>
    public static bool IsAvailable(this MiniGameDefinition definition) => definition.IsActive;

    /// <summary>Checks whether a mini game is switched on and part of the realm.</summary>
    /// <param name="definition">The mini game.</param>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>true</c> if it is.</returns>
    public static bool IsAvailable(this MiniGameDefinition definition, IGameContext gameContext)
        => definition.IsAvailable() && gameContext.MiniGameRules.IsMiniGameAllowed(gameContext.Realm, definition);

    /// <summary>Checks whether the level of a player fits to a mini game.</summary>
    /// <param name="definition">The mini game.</param>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool IsInLevelRange(this MiniGameDefinition definition, Player player)
    {
        var (minimum, maximum) = definition.GetLevelRange(player);
        return player.Attributes is { } attributes && (int)attributes[Stats.Level] is var level && level >= minimum && level <= maximum;
    }

    /// <summary>Gets the levels for the class of a player. The special classes begin earlier.</summary>
    /// <param name="definition">The mini game.</param>
    /// <param name="player">The player.</param>
    /// <returns>The levels.</returns>
    internal static (int Minimum, int Maximum) GetLevelRange(this MiniGameDefinition definition, Player player)
        => player.SelectedCharacter?.CharacterClass?.LevelWarpRequirementReductionPercent > 30
            ? (definition.MinimumSpecialCharacterLevel, definition.MaximumSpecialCharacterLevel)
            : (definition.MinimumCharacterLevel, definition.MaximumCharacterLevel);
}
