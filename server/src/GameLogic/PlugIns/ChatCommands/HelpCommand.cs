// <copyright file="HelpCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The help command which shows the usage of a command.
/// </summary>
[Guid("EFE9399A-9A14-4B94-BBC1-20718584C4C2")]
[PlugIn]
[Display(Name = nameof(PlugInResources.HelpCommand_Name), Description = nameof(PlugInResources.HelpCommand_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(Arguments), CharacterStatus.Normal)]
public class HelpCommand : IChatCommandPlugIn
{
    private const string Command = "/help";

    /// <inheritdoc />
    public string Key => Command;

    /// <inheritdoc />
    public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public async ValueTask HandleCommandAsync(Player player, string command)
    {
        try
        {
            if (await command.TryParseArgumentsAsync<Arguments>(player).ConfigureAwait(false) is not { } arguments)
            {
                return;
            }

            var commandName = arguments.CommandName?.TrimStart('/');
            if (string.IsNullOrWhiteSpace(commandName))
            {
                var commands = player.GetAvailableChatCommands()
                    .Select(c => c.Command)
                    .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (commands.Count > 0)
                {
                    await player.ShowBlueMessageAsync(string.Join(", ", commands)).ConfigureAwait(false);
                    return;
                }
            }

            var commandPluginAttribute = player.GetAvailableChatCommands()
                .FirstOrDefault(x => x.Command.Equals("/" + commandName, StringComparison.InvariantCultureIgnoreCase));
            if (commandPluginAttribute is null)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CommandDoesNotExist), commandName ?? string.Empty).ConfigureAwait(false);
                return;
            }

            await player.ShowBlueMessageAsync(commandPluginAttribute.Usage).ConfigureAwait(false);
        }
        catch (ArgumentException e)
        {
            // Should not happen, as we don't throw them anymore. But just in case...
            await player.ShowBlueMessageAsync(e.Message).ConfigureAwait(false);
        }
    }

    private class Arguments
    {
        [Argument("command", false)]
        public string? CommandName { get; set; }
    }
}