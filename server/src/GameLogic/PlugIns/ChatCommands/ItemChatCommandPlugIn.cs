// <copyright file="ItemChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// A chat command plugin which handles gm item command.
/// </summary>
/// <seealso cref="HNMO.GameLogic.PlugIns.ChatCommands.IChatCommandPlugIn" />
[Guid("ABFE2440-E765-4F17-A588-BD9AE3799887")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemChatCommandPlugIn_Name), Description = nameof(PlugInResources.ItemChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ItemChatCommandArgs), CharacterStatus.GameMaster)]
public class ItemChatCommandPlugIn : ChatCommandPlugInBase<ItemChatCommandArgs>
{
    private const string Command = "/item";

    /// <summary>Gets or sets an optional <see cref="HostSettings"/> file override (used by tests).</summary>
    internal static string? HostSettingsPathOverride { get; set; }

    /// <summary>Gets or sets an optional audit callback invoked when an item is created via <c>/item</c> (K3).</summary>
    public static Action<string, Guid, string, string>? AuditCallback { get; set; }

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player gameMaster, ItemChatCommandArgs arguments)
    {
        if (gameMaster.CurrentMap != null)
        {
            var settingsPath = HostSettingsPathOverride ?? HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
            var settings = HostSettingsStore.TryLoad(settingsPath) ?? new HostSettings();
            if (!settings.GmItemChatCommandEnabled)
            {
                await gameMaster.ShowBlueMessageAsync("The /item command is disabled by the host.").ConfigureAwait(false);
                return;
            }

            var actorLogin = gameMaster.Account?.LoginName ?? gameMaster.Name;
            var isHost = string.IsNullOrWhiteSpace(settings.HostLoginName)
                ? string.Equals(actorLogin, "admin", StringComparison.OrdinalIgnoreCase)
                : string.Equals(actorLogin, settings.HostLoginName, StringComparison.OrdinalIgnoreCase);
            var reason = arguments.Reason?.Trim() ?? string.Empty;
            if (!isHost)
            {
                var rule = settings.GiftDelegates.FirstOrDefault(d => string.Equals(d.LoginName, actorLogin, StringComparison.OrdinalIgnoreCase));
                if (rule is null)
                {
                    await gameMaster.ShowBlueMessageAsync("Only the host or a delegated admin may use /item.").ConfigureAwait(false);
                    return;
                }

                if (reason.Length < 10)
                {
                    await gameMaster.ShowBlueMessageAsync("Delegated admins must supply a reason of at least 10 characters.").ConfigureAwait(false);
                    return;
                }
            }

            var (isValid, itemDefinition) = await TryParseArgumentsAsync(gameMaster, arguments).ConfigureAwait(false);
            if (!isValid)
            {
                return;
            }

            var item = GameMasterItemFactory.CreateItem(itemDefinition!, new ItemSpecification(arguments.Group, arguments.Number, arguments.Level, arguments.Skill, arguments.Luck, arguments.Opt, arguments.ExcellentNumber, arguments.Ancient, arguments.AncientBonusLevel));
            var serial = item.EnsureSerial();
            var giftId = Guid.NewGuid();
            GiftItemRegistry.Register(new GiftItemTag(
                serial,
                IsGift: true,
                IsBound: settings.GiftBoundByDefault,
                GiftId: giftId,
                Source: "GmChatCommand",
                GrantedBy: actorLogin,
                Reason: string.IsNullOrWhiteSpace(reason) ? "Host /item command" : reason,
                CreatedAtUtc: DateTimeOffset.UtcNow));
            AuditCallback?.Invoke(actorLogin, serial, $"{arguments.Group}:{arguments.Number}+{arguments.Level}", reason);
            var dropCoordinates = gameMaster.CurrentMap.Terrain.GetRandomCoordinate(gameMaster.Position, 1);
            var droppedItem = new DroppedItem(item, dropCoordinates, gameMaster.CurrentMap, gameMaster);
            await gameMaster.CurrentMap.AddAsync(droppedItem).ConfigureAwait(false);
            ActivityLog.ActivityLogPlugIn.Get(gameMaster.GameContext)?.RecordGrant(gameMaster, item, "GameMasterDrop");
            await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCreatedResult), this.Key, item).ConfigureAwait(false);
        }
    }

    private static async ValueTask<(bool Success, ItemDefinition? Definition)> TryParseArgumentsAsync(Player gameMaster, ItemChatCommandArgs arguments)
    {
        var itemDefinition = gameMaster.GameContext.Configuration.Items
            .FirstOrDefault(def => def.Group == arguments.Group && def.Number == arguments.Number);
        if (itemDefinition is null)
        {
            await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemGroupNumberNotExists), arguments.Group, arguments.Number).ConfigureAwait(false);
            return (false, null);
        }

        if (arguments.Level > itemDefinition.MaximumItemLevel)
        {
            await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemLevelExceeded), itemDefinition.MaximumItemLevel).ConfigureAwait(false);
            return (false, null);
        }

        return (true, itemDefinition);
    }
}
