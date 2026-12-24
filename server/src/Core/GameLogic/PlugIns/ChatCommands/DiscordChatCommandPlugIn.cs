// <copyright file="DiscordChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.AccountLinking;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.Discord;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Links the account of a player with a user of Discord.</summary>
[Guid("6694D50F-49B1-481D-8F65-B0D7DCCA77C3")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DiscordChatCommandPlugIn_Name), Description = nameof(PlugInResources.DiscordChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(DiscordChatCommandArgs))]
public class DiscordChatCommandPlugIn : ChatCommandPlugInBase<DiscordChatCommandArgs>
{
    private const string Command = "/discord";

    private static readonly DiscordIntegrationAction Action = new();

    private static readonly (AccountNotificationTypes Type, string Name)[] Notifications =
    [
        (AccountNotificationTypes.LoginAttempt, "login"),
        (AccountNotificationTypes.LetterReceived, "letter"),
        (AccountNotificationTypes.FriendOnline, "friend"),
    ];

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, DiscordChatCommandArgs arguments)
    {
        if (player.Account is not { } account)
        {
            return;
        }

        var service = new AccountLinkService(player.GameContext);
        switch (arguments.Action)
        {
            case "link" when !Action.TryStartLinkCode(player, out var remaining):
                Show(player, () => PlayerMessage.DiscordLinkCodeCooldown, Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds)));
                break;
            case "link":
                var code = await Action.CreateLinkCodeAsync(player).ConfigureAwait(false);
                Show(player, () => PlayerMessage.DiscordLinkCode, code, (int)AccountLinkService.CodeLifetime.TotalMinutes);
                break;
            case "unlink":
                var wasLinked = await DiscordIntegrationAction.UnlinkAsync(player).ConfigureAwait(false);
                player.ShowMessage(() => wasLinked ? PlayerMessage.DiscordUnlinked : PlayerMessage.DiscordNotLinked);
                break;
            case "notify" when Notifications.FirstOrDefault(x => x.Name == arguments.NotificationType) is { Name: not null } kind:
                ShowNotifications(player, await service.ToggleNotificationAsync(AccountLinkService.Discord, account.GetAccountId(), kind.Type).ConfigureAwait(false));
                break;
            default:
                var link = await service.FindAsync(AccountLinkService.Discord, account.GetAccountId()).ConfigureAwait(false);
                if (link is not null && arguments.Action is null)
                {
                    Show(player, () => PlayerMessage.DiscordLinked, link.ExternalUserName ?? link.ExternalUserId, link.CharacterName ?? "-");
                }
                else
                {
                    // Unconfirmed: an unknown action, or an unknown kind, shows what is switched on.
                    ShowNotifications(player, link?.Notifications);
                }

                break;
        }
    }

    private static void ShowNotifications(Player player, AccountNotificationTypes? types)
    {
        if (types is not { } known)
        {
            player.ShowMessage(() => PlayerMessage.DiscordNotLinked);
            return;
        }

        var names = string.Join(", ", Notifications.Where(x => known.HasFlag(x.Type)).Select(x => x.Name));
        Show(player, () => PlayerMessage.DiscordNotifications, names.Length > 0 ? names : "-");
    }
}
