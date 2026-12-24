// <copyright file="ChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>A command with values behind it.</summary>
/// <typeparam name="T">The type of the values.</typeparam>
/// <remarks>Missing: accounts which wait for their deletion can't use commands.</remarks>
public abstract class ChatCommandPlugInBase<T> : IChatCommandPlugIn
    where T : ArgumentsBase, new()
{
    /// <inheritdoc />
    public abstract string Key { get; }

    /// <inheritdoc />
    public abstract CharacterStatus MinCharacterStatusRequirement { get; }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: an error is only logged, the player isn't told.</remarks>
    public async ValueTask HandleCommandAsync(Player player, string command)
    {
        var arguments = new T();
        if (arguments.Read(command) is { } error)
        {
            player.ShowMessage(error);
            return;
        }

        try
        {
            await this.DoHandleCommandAsync(player, arguments).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            player.Logger.LogError(exception, "The command {Command} has failed.", this.Key);
        }
    }

    /// <summary>Shows a text with places to the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="getFormat">Gets the text.</param>
    /// <param name="values">What stands in the places.</param>
    protected static void Show(Player player, Func<string> getFormat, params object?[] values)
        => player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, getFormat(), values));

    /// <summary>Finds who is meant by a command. If nobody is, the player is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="characterName">The name; the player is meant if there is none.</param>
    /// <returns>Who is meant.</returns>
    /// <remarks>Only who plays on the same server is found.</remarks>
    protected static async ValueTask<Player?> FindTargetAsync(Player player, string? characterName)
    {
        if (characterName is null)
        {
            return player;
        }

        if (characterName.Length == 0)
        {
            player.ShowMessage(() => PlayerMessage.CharacterNameIsRequired);
            return null;
        }

        var target = (await player.GameContext.GetPlayersAsync().ConfigureAwait(false))
            .FirstOrDefault(x => string.Equals(x.SelectedCharacter?.Name, characterName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            Show(player, () => PlayerMessage.CharacterNotFound, characterName);
        }

        return target;
    }

    /// <summary>Checks whether a game master has the permission for what only game masters can do with a command for everybody. If not, it is told.</summary>
    /// <param name="player">The game master.</param>
    /// <returns><c>false</c> if it isn't allowed.</returns>
    protected ValueTask<bool> IsGameMasterAllowedAsync(Player player) => player.GameContext.ChatRules.MayUseAsync(player, this, this.Key);

    /// <summary>Does what the player wants.</summary>
    /// <param name="player">The player.</param>
    /// <param name="arguments">The values.</param>
    /// <returns>The task.</returns>
    protected abstract ValueTask DoHandleCommandAsync(Player player, T arguments);
}
