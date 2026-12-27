// <copyright file="ItemChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Views.Inventory;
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
                await gameMaster.ShowBlueMessageAsync(
                    LocalizedString.WithVietnamese(
                        "The /item command is disabled by the host.",
                        "Lệnh /item đang bị chủ server tắt.")
                        .GetTranslation(gameMaster.Culture)!).ConfigureAwait(false);
                return;
            }

            var actorLogin = gameMaster.Account?.LoginName ?? string.Empty;
            var reason = arguments.Reason?.Trim() ?? string.Empty;
            var (isValid, itemDefinition) = await TryParseArgumentsAsync(gameMaster, arguments).ConfigureAwait(false);
            if (!isValid)
            {
                return;
            }

            // An option which the item doesn't have is left out; the skill and the other options stay. The ancient set is
            // taken as asked: the command also allows one without its bonus option.
            var item = GameMasterItemFactory.CreateItem(itemDefinition!, GameMasterItemFactory.KeepValidParts(itemDefinition!, new ItemSpecification(arguments.Group, arguments.Number, arguments.Level, arguments.Skill, arguments.Luck, arguments.Opt, arguments.ExcellentNumber, arguments.Ancient, arguments.AncientBonusLevel)) with { AncientSet = arguments.Ancient });

            // K3: the item goes into the GM's own bag (never onto the ground, where anyone nearby could pick it up), so
            // the GM's character is who receives it.
            if (gameMaster.Inventory is not { } inventory || inventory.CheckInvSpace(item) is not { } slot)
            {
                await gameMaster.ShowBlueMessageAsync(
                    LocalizedString.WithVietnamese(
                        $"{Command}: the bag has no room for this item. Free space first.",
                        $"{Command}: túi đồ không đủ chỗ trống cho vật phẩm này. Hãy dọn chỗ trước.")
                        .GetTranslation(gameMaster.Culture)!).ConfigureAwait(false);
                return;
            }

            // K3: the host, or a delegate with a reason of at least 10 characters inside the daily limits; logged either way.
            var targetName = gameMaster.SelectedCharacter?.Name ?? string.Empty;
            var values = $"{arguments.Group}:{arguments.Number}+{arguments.Level}";
            if (!await GmGiftCommandGate.AuthorizeAsync(gameMaster, Command, targetName, values, reason, itemCount: 1, coinCount: 0, hostOnly: false).ConfigureAwait(false))
            {
                return;
            }

            var outcomeRecorded = false;
            try
            {
                // The tag is written before the item exists: if it can't be written, no item is made, so a gift is never
                // tradable for lack of its tag.
                var serial = item.EnsureSerial();
                var giftTag = new GiftItemTag(
                    serial,
                    IsGift: true,
                    IsBound: settings.GiftBoundByDefault,
                    GiftId: Guid.NewGuid(),
                    Source: "GmChatCommand",
                    GrantedBy: actorLogin,
                    Reason: string.IsNullOrWhiteSpace(reason) ? "Host /item command" : reason,
                    CreatedAtUtc: DateTimeOffset.UtcNow);
                GiftItemRegistry.Register(giftTag);

                var persistent = item.MakePersistent(gameMaster.PersistenceContext);
                if (!await inventory.AddItemAsync(slot, persistent).ConfigureAwait(false))
                {
                    gameMaster.PersistenceContext.Detach(persistent);
                    outcomeRecorded = true;
                    await GmGiftCommandGate.RecordOutcomeAsync(gameMaster, Command, targetName, values, reason, itemCount: 1, coinCount: 0, succeeded: false, "The bag changed before the item could be added.").ConfigureAwait(false);
                    await gameMaster.ShowBlueMessageAsync(
                        LocalizedString.WithVietnamese(
                            $"{Command}: the bag changed before the item could be added. Try again.",
                            $"{Command}: túi đồ đã thay đổi trước khi thêm vật phẩm. Hãy thử lại.")
                            .GetTranslation(gameMaster.Culture)!).ConfigureAwait(false);
                    return;
                }

                outcomeRecorded = true;
                await GmGiftCommandGate.RecordOutcomeAsync(gameMaster, Command, targetName, values, reason, itemCount: 1, coinCount: 0, succeeded: true).ConfigureAwait(false);
                AuditCallback?.Invoke(actorLogin, serial, values, reason);
                await gameMaster.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(persistent)).ConfigureAwait(false);
                ActivityLog.ActivityLogPlugIn.Get(gameMaster.GameContext)?.RecordGrant(gameMaster, persistent, "GameMaster");
                ItemTraceHelper.RecordGiftOrigin(persistent, giftTag, gameMaster.Account?.LoginName, gameMaster.SelectedCharacter?.Name);
                await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCreatedResult), this.Key, persistent).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!outcomeRecorded)
                {
                    await GmGiftCommandGate.RecordOutcomeAsync(gameMaster, Command, targetName, values, reason, itemCount: 1, coinCount: 0, succeeded: false, ex.Message).ConfigureAwait(false);
                }

                throw;
            }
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

        if (!itemDefinition.IsActive)
        {
            await gameMaster.ShowBlueMessageAsync(
                LocalizedString.WithVietnamese(
                    $"Item {arguments.Group}:{arguments.Number} is inactive in this realm and cannot be created.",
                    $"Vật phẩm {arguments.Group}:{arguments.Number} đang tắt ở máy chủ này nên không thể tạo.")
                    .GetTranslation(gameMaster.Culture)!).ConfigureAwait(false);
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
