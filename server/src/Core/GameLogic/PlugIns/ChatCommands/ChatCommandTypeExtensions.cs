// <copyright file="ChatCommandTypeExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Reflection;

/// <summary>Finds the commands of a player, and how they are written.</summary>
public static class ChatCommandTypeExtensions
{
    /// <summary>Gets the commands which work now and which the character may use, in the order of their keys.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The commands.</returns>
    public static IEnumerable<IChatCommandPlugIn> GetAvailableChatCommands(this Player player)
        => player.SelectedCharacter is not { } character ? []
            : player.GameContext.PlugInManager.GetActivePlugInsOf<IChatCommandPlugIn>().Where(x => x.MinCharacterStatusRequirement <= character.CharacterStatus).OrderBy(x => x.Key, StringComparer.Ordinal);

    /// <summary>Gets what a client has to know about the commands which work now and which the character may use.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The descriptions in the language of the player, in the order of the keys.</returns>
    public static IReadOnlyCollection<ChatCommandInfo> GetAvailableChatCommandInfos(this Player player)
        => player.GetText(() => player.GetAvailableChatCommands().Select(CreateInfo).ToList());

    /// <summary>Gets how a command is written.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The command with its values; only its key if nothing describes it.</returns>
    public static string GetUsage(this IChatCommandPlugIn command) => command.GetType().GetCustomAttribute<ChatCommandHelpAttribute>()?.Usage ?? command.Key;

    private static ChatCommandInfo CreateInfo(IChatCommandPlugIn command)
    {
        var texts = command.GetType().GetCustomAttribute<DisplayAttribute>();
        var values = command.GetType().GetCustomAttribute<ChatCommandHelpAttribute>()?.ArgumentsType is { } type ? ChatCommandArguments.GetProperties(type) : [];
        return new(
            command.Key,
            texts?.GetName() ?? command.Key,
            texts?.GetDescription() ?? string.Empty,
            command.MinCharacterStatusRequirement,
            [.. values.Where(x => x.Argument is not null).Select(ChatCommandParameterInfo.Create)]);
    }
}
