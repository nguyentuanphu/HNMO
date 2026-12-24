// <copyright file="ChatMessageCommandProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GmManager;

/// <summary>
/// A chat message processor which handles chat commands.
/// </summary>
public class ChatMessageCommandProcessor : IChatMessageProcessor
{
    private readonly GmPermissionStore? _gmStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatMessageCommandProcessor"/> class.
    /// </summary>
    public ChatMessageCommandProcessor()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatMessageCommandProcessor"/> class with an explicit store (testing).
    /// </summary>
    /// <param name="gmStore">Optional isolated GM permission store.</param>
    internal ChatMessageCommandProcessor(GmPermissionStore? gmStore)
    {
        this._gmStore = gmStore;
    }

    /// <inheritdoc />
    public async ValueTask ProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var commandKey = content.Message.Split(' ').First();
        var commandHandler = sender.GameContext.PlugInManager.GetStrategy<IChatCommandPlugIn>(commandKey)
            ?? sender.GameContext.PlugInManager.GetStrategyProvider<string, IChatCommandPlugIn>()?.AvailableStrategies
                .FirstOrDefault(c => string.Equals(c.Key, commandKey, StringComparison.OrdinalIgnoreCase));
        if (commandHandler is null)
        {
            await ShowUnknownCommandAsync(sender, commandKey).ConfigureAwait(false);
            return;
        }

        if (commandHandler.Key != commandKey)
        {
            // Written in capitals, e.g. by a phone keyboard. The permission and the audit need the real name.
            content.Message = commandHandler.Key + content.Message[commandKey.Length..];
            commandKey = commandHandler.Key;
        }

        if (sender.SelectedCharacter!.CharacterStatus < commandHandler.MinCharacterStatusRequirement)
        {
            sender.Logger.LogWarning($"{sender.Name} is trying to execute {commandKey} command without meeting the requirements");
            if (commandHandler.MinCharacterStatusRequirement == CharacterStatus.GameMaster)
            {
                // A GM command from a character who isn't a GM is kept in the GM audit (log only: nothing else happens).
                (this._gmStore ?? GmPermissionStore.Default).AuditRefused(
                    sender.SelectedCharacter.Name,
                    sender.Account?.LoginName ?? string.Empty,
                    commandKey,
                    content.Message,
                    "Denied (not a GM)");
            }

            // The same answer as for an unknown command, so it doesn't tell which commands exist for others.
            await ShowUnknownCommandAsync(sender, commandKey).ConfigureAwait(false);
            return;
        }

        if (commandHandler.MinCharacterStatusRequirement < CharacterStatus.GameMaster
            && await PlugIns.Arena.ArenaRules.RefuseAsync(sender, PlugIns.Arena.ArenaRules.Action.Command).ConfigureAwait(false))
        {
            return;
        }

        if (sender.BackupInventory is not null && commandHandler.MinCharacterStatusRequirement < CharacterStatus.GameMaster)
        {
            // A trade or crafting dialog keeps a backup of the inventory and the money, which comes back when
            // it's cancelled: a command which takes items or money now would give its reward for nothing.
            var vietnamese = string.Equals(sender.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await sender.ShowBlueMessageAsync(vietnamese
                ? "Hãy đóng cửa sổ giao dịch hoặc ép đồ trước khi dùng lệnh."
                : "Close the trade or crafting window before using a command.").ConfigureAwait(false);
            return;
        }

        if (commandHandler.MinCharacterStatusRequirement == CharacterStatus.GameMaster)
        {
            var store = this._gmStore ?? GmPermissionStore.Default;
            var (allowed, required) = store.AuthorizeAndAudit(
                sender.SelectedCharacter.Name,
                sender.Account?.LoginName ?? string.Empty,
                commandKey,
                content.Message);
            if (!allowed)
            {
                var isVi = string.Equals(sender.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                var label = GmCommandPermissionCatalog.FormatLabel(required, isVi);
                await sender.ShowBlueMessageAsync(isVi
                    ? $"Từ chối lệnh GM '{commandKey}': thiếu quyền '{label}'."
                    : $"GM command '{commandKey}' denied: missing permission '{label}'.").ConfigureAwait(false);
                return;
            }
        }

        if (this._gmStore is not null && commandHandler is IGmPermissionStoreConsumer consumer)
        {
            consumer.GmStore = this._gmStore;
        }

        await commandHandler.HandleCommandAsync(sender, content.Message).ConfigureAwait(false);
    }

    private static ValueTask ShowUnknownCommandAsync(Player player, string command)
    {
        const int maximumLength = 20;
        var shown = command.Length > maximumLength ? command[..maximumLength] + "..." : command;
        return player.ShowBlueMessageAsync(string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? $"Lệnh '{shown}' không có hoặc đang tắt."
            : $"The command '{shown}' doesn't exist or is switched off.");
    }
}