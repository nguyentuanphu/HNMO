// <copyright file="CharacterWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Edits offline characters under an exclusive login-server reservation.</summary>
/// <param name="persistence">The persistence provider.</param>
/// <param name="configurations">The configuration source.</param>
/// <param name="login">The login coordinator.</param>
/// <param name="executor">The audit executor.</param>
/// <param name="confirmations">The preview coordinator.</param>
/// <param name="settings">The write policy.</param>
public sealed class CharacterWriteOperations(IPersistenceContextProvider persistence, IDataSource<GameConfiguration> configurations, ILoginServer login, AdminOperationExecutor executor, AdminChangeConfirmation confirmations, AdminWriteSettings settings)
{
    private static readonly IReadOnlyDictionary<string, AttributeDefinition> EditableStats = new Dictionary<string, AttributeDefinition>(StringComparer.Ordinal)
    {
        ["level"] = Stats.Level, ["masterLevel"] = Stats.MasterLevel, ["resets"] = Stats.Resets,
        ["strength"] = Stats.BaseStrength, ["agility"] = Stats.BaseAgility, ["vitality"] = Stats.BaseVitality,
        ["energy"] = Stats.BaseEnergy, ["leadership"] = Stats.BaseLeadership,
    };

    /// <summary>Updates level, stats, money or position of an offline character after preview.</summary>
    /// <param name="characterName">The exact character name.</param>
    /// <param name="patch">JSON object: level, masterLevel, resets, strength, agility, vitality, energy, leadership, money, mapNumber, x, y.</param>
    /// <param name="apply">Whether to apply the confirmed preview.</param>
    /// <param name="confirmationToken">The preview token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied result.</returns>
    /// <param name="reason">Why; required (10+ characters) for a delegated admin when the patch raises money, level, resets or stats (K3).</param>
    [AdminOperation(AdminRole.Operator, ReadOnly = false)]
    public ValueTask<JsonObject> UpdateAsync(string characterName, string patch, bool apply, string? confirmationToken, CancellationToken cancellationToken, string? reason = null)
        => this.ChangeAsync(characterName, patch, null, 0, false, apply, confirmationToken, cancellationToken, reason);

    /// <summary>Adds one plain item to an offline character's bag or vault, respecting item dimensions.</summary>
    /// <param name="characterName">The exact character name.</param>
    /// <param name="itemId">The item definition identifier.</param>
    /// <param name="level">The item level, bounded by the definition.</param>
    /// <param name="vault">Whether to use the account vault instead of the bag.</param>
    /// <param name="apply">Whether to apply the preview.</param>
    /// <param name="confirmationToken">The preview token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The proposed slot and item, or applied result.</returns>
    /// <param name="reason">Why; required (10+ characters) for a delegated admin (K3).</param>
    [AdminOperation(AdminRole.Operator, ReadOnly = false)]
    public ValueTask<JsonObject> AddItemAsync(string characterName, Guid itemId, byte level, bool vault, bool apply, string? confirmationToken, CancellationToken cancellationToken, string? reason = null)
        => this.ChangeAsync(characterName, "{}", itemId, level, vault, apply, confirmationToken, cancellationToken, reason);

    /// <summary>K3: whether <paramref name="changes"/> gives something: more money, level, resets or stats than now.</summary>
    private static bool RaisesValue(JsonObject changes, Character character)
    {
        foreach (var (field, value) in changes)
        {
            var number = value!.GetValue<int>();
            if (EditableStats.TryGetValue(field, out var stat))
            {
                if (number > (character.Attributes.SingleOrDefault(a => a.Definition.Id == stat.Id)?.Value ?? 0))
                {
                    return true;
                }
            }
            else if (field == "money" && number > (character.Inventory?.Money ?? 0))
            {
                return true;
            }
        }

        return false;
    }

    private static JsonObject Snapshot(Character character) => new()
    {
        ["id"] = character.Id.ToString(),
        ["stats"] = JsonSerializer.SerializeToNode(character.Attributes.OrderBy(a => a.Definition.Id).Select(a => new { id = a.Definition.Id, a.Value })),
        ["money"] = character.Inventory?.Money, ["mapId"] = character.CurrentMap?.GetId().ToString(),
        ["x"] = character.PositionX, ["y"] = character.PositionY,
    };

    private static void ValidateStats(JsonObject patch, Character character, GameConfiguration config)
    {
        foreach (var (field, value) in patch)
        {
            if (EditableStats.TryGetValue(field, out var definition))
            {
                var existing = character.Attributes.SingleOrDefault(a => a.Definition.Id == definition.Id);
                var maximum = field == "level" ? config.MaximumLevel : field == "masterLevel" ? config.MaximumMasterLevel : existing?.Definition.MaximumValue ?? int.MaxValue;
                if (value is not JsonValue scalar || !scalar.TryGetValue<int>(out var number) || number < (field == "level" ? 1 : 0) || number > maximum
                    || existing is null)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L(
                            "A stat is missing or outside its configured range. Use characters_get to inspect it.",
                            "Chỉ số bị thiếu hoặc nằm ngoài giới hạn cấu hình. Hãy dùng characters_get để kiểm tra."),
                        AdminOperationErrorKind.InvalidInput);
                }
            }
            else if (field is "money" or "mapNumber" or "x" or "y")
            {
                if (value is not JsonValue scalar || !scalar.TryGetValue<int>(out var number) || number < 0
                    || (field is "x" or "y" && number > byte.MaxValue) || (field == "money" && number > config.MaximumInventoryMoney)
                    || (field == "mapNumber" && config.Maps.All(m => m.Number != number)))
                {
                    throw new AdminOperationException(
                        AdminOperationException.L(
                            "Money or position is outside its configured range.",
                            "Số tiền hoặc tọa độ nằm ngoài giới hạn cấu hình."),
                        AdminOperationErrorKind.InvalidInput);
                }
            }
            else
            {
                throw new AdminOperationException(
                    AdminOperationException.L(
                        $"Unknown {nameof(character)} field. Allowed fields: level, masterLevel, resets, strength, agility, vitality, energy, leadership, money, mapNumber, x, y.",
                        $"Trường {nameof(character)} không hợp lệ. Các trường được phép: level, masterLevel, resets, strength, agility, vitality, energy, leadership, money, mapNumber, x, y."),
                    AdminOperationErrorKind.InvalidInput);
            }
        }
    }

    private async ValueTask<JsonObject> ChangeAsync(string characterName, string patch, Guid? itemId, byte level, bool vault, bool apply, string? token, CancellationToken cancellationToken, string? reason = null)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        cancellationToken = timeout.Token;
        using var gate = apply ? await confirmations.Gate.LockAsync(cancellationToken).ConfigureAwait(false) : null;
        using var read = new ConfigurationReadScope();
        await read.LoadAsync(persistence, configurations, cancellationToken).ConfigureAwait(false);
        var config = read.Configuration;
        using var context = persistence.CreateNewPlayerContext(config);
        var account = await context.GetAccountByCharacterNameAsync(characterName, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminOperationException(
                AdminOperationException.L("Character not found.", "Không tìm thấy nhân vật."),
                AdminOperationErrorKind.InvalidInput);
        if (account.State is not (AccountState.Normal or AccountState.Banned or AccountState.TemporarilyBanned))
        {
            await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        }

        var reservationId = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        JsonObject? result = null;
        Exception? operationFailure = null;
        try
        {
            if (!await login.TryReserveAccountAsync(account.LoginName, reservationId).ConfigureAwait(false))
            {
                throw new AdminOperationException(AdminOperationException.L(
                    "The account is online, reserved, or its login state is unavailable. Disconnect it first; in distributed deployments, log in and out once to initialize a new account's login state.",
                    "Tài khoản đang trực tuyến, đang được giữ chỗ hoặc trạng thái đăng nhập chưa sẵn sàng. Hãy ngắt kết nối trước; ở mô hình phân tán, hãy đăng nhập rồi thoát một lần để khởi tạo trạng thái đăng nhập cho tài khoản mới."));
            }

            // Reload only after the login reservation: an online session may have saved just before it was acquired.
            using var edit = persistence.CreateNewPlayerContext(config);
            account = await edit.GetAccountByCharacterNameAsync(characterName, cancellationToken).ConfigureAwait(false)
                ?? throw new AdminOperationException(AdminOperationException.L("Character no longer exists.", "Nhân vật không còn tồn tại."));
            var character = account.Characters.Single(c => c.Name == characterName);
            if (account.State is not (AccountState.Normal or AccountState.Banned or AccountState.TemporarilyBanned) || character.CharacterStatus == CharacterStatus.GameMaster)
            {
                await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
            }

            var before = Snapshot(character);
            before["accountState"] = account.State.ToString();
            before["characterStatus"] = character.CharacterStatus.ToString();
            var changes = ConfigurationPatch.Parse(patch);
            ValidateStats(changes, character, config);
            var after = before.DeepClone().AsObject();
            ItemStorage? storage = null;
            DataModel.Configuration.Items.ItemDefinition? definition = null;
            byte? slot = null;
            if (itemId is { } definitionId)
            {
                definition = config.Items.SingleOrDefault(d => d.GetId() == definitionId)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L("Item definition not found.", "Không tìm thấy định nghĩa vật phẩm."),
                        AdminOperationErrorKind.InvalidInput);
                if (!definition.IsActive)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L("This item is inactive in the current realm and cannot be granted.", "Vật phẩm này đang tắt ở máy chủ hiện tại nên không thể cấp."),
                        AdminOperationErrorKind.InvalidInput);
                }
                if (level > definition.MaximumItemLevel)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L("The requested item level exceeds its definition's maximum.", "Cấp độ vật phẩm vượt quá mức tối đa cho phép."),
                        AdminOperationErrorKind.InvalidInput);
                }

                storage = vault ? (account.Vault ??= edit.CreateNew<ItemStorage>()) : character.Inventory;
                if (storage is null)
                {
                    throw new AdminOperationException(AdminOperationException.L("The character has no inventory. Open it in game first.", "Nhân vật chưa có túi đồ. Hãy mở trong game trước."));
                }

                // Use detached storage/items for placement checks: Storage repairs malformed layouts in its constructor.
                var detached = new PreviewStorage(storage);
                var grid = vault ? new Storage(InventoryConstants.WarehouseSize, detached)
                    : new Storage(
                        InventoryConstants.GetInventorySize(0),
                        InventoryConstants.EquippableSlotsCount,
                        0,
                        new ItemStorageAdapter(detached, 0, InventoryConstants.GetInventorySize(0)));
                slot = grid.CheckInvSpace(new Item { Definition = definition, Level = level });
                if (slot is null)
                {
                    throw new AdminOperationException(AdminOperationException.L("The base bag or vault has no free rectangle for this item. Free space first.", "Túi đồ chính hoặc rương không còn đủ chỗ trống cho vật phẩm này. Hãy dọn trống trước."));
                }

                before["storage"] = JsonSerializer.SerializeToNode(storage.Items.OrderBy(i => i.ItemSlot).Select(i => new { id = i.GetId(), i.ItemSlot, definitionId = i.Definition?.GetId(), i.Level, i.Durability }));
                after["addItem"] = JsonSerializer.SerializeToNode(new { itemId, level, vault, slot });
            }
            else
            {
                after["requestedValues"] = changes.DeepClone();
            }

            var operation = itemId is null ? "characters_update" : "characters_add_item";

            // K3: raising money, level, master level, resets or stats sets a value, which only the host may do (like
            // the /set... commands). Giving an item is a gift: the host, or a delegate inside the daily limits, counted
            // only when the change is applied (a preview reserves nothing).
            if (RaisesValue(changes, character))
            {
                await executor.Gifts.RequireHostAsync(
                    actor,
                    AdminOperationException.L("raise a character's money, level, resets or stats", "tăng tiền, cấp độ, số lần reset hoặc chỉ số của nhân vật"),
                    cancellationToken).ConfigureAwait(false);
            }

            var bound = AdminGiftAuthorityService.ResolveBound(null);
            if (itemId is not null && apply)
            {
                var permit = await executor.Gifts.AuthorizeAsync(actor, reason, 1, 0, cancellationToken).ConfigureAwait(false);
                bound = permit.ResolveBound(null);
            }

            result = await AdminChangeExecution.RunAsync(
                executor,
                confirmations,
                actor,
                AdminRoles.Operator,
                operation,
                new { characterName, patch, itemId, level, vault, itemCount = itemId is null ? 0 : 1, coinCount = 0, reason = reason ?? string.Empty, bound = itemId is null ? (bool?)null : bound },
                new JsonObject { ["before"] = before, ["after"] = after },
                apply,
                token,
                async () =>
                {
                    foreach (var (field, value) in changes)
                    {
                        var number = value!.GetValue<int>();
                        if (EditableStats.TryGetValue(field, out var stat))
                        {
                            var attribute = character.Attributes.Single(a => a.Definition.Id == stat.Id);
                            var isOther = (int)attribute.Value != number;
                            attribute.Value = number;
                            if (!isOther)
                            {
                                // The same level again: the progress inside of this level stays.
                                continue;
                            }

                            if (field == "level")
                            {
                                character.Experience = ResetApplier.ExperienceOfLevel(GameContext.BuildExperienceTable(config.ExperienceFormula, config.MaximumLevel), number);
                            }
                            else if (field == "masterLevel")
                            {
                                character.MasterExperience = ResetApplier.ExperienceOfMasterLevel(GameContext.BuildMasterExperienceTable(config.MasterExperienceFormula, config.MaximumMasterLevel), number);
                            }
                        }
                        else
                        {
                            switch (field)
                            {
                                case "money":
                                    (character.Inventory ?? throw new AdminOperationException(AdminOperationException.L("Inventory is missing.", "Thiếu túi đồ nhân vật."))).Money = number;
                                    break;
                                case "mapNumber":
                                    character.CurrentMap = config.Maps.Single(m => m.Number == number);
                                    break;
                                case "x":
                                    character.PositionX = (byte)number;
                                    break;
                                case "y":
                                    character.PositionY = (byte)number;
                                    break;
                                default:
                                    throw new AdminOperationException(
                                        AdminOperationException.L("Unknown character field.", "Trường nhân vật không hợp lệ."),
                                        AdminOperationErrorKind.InvalidInput);
                            }
                        }
                    }

                    if (definition is not null && storage is not null && slot is { } freeSlot)
                    {
                        var item = edit.CreateNew<Item>();
                        item.Definition = definition;
                        item.Level = level;
                        item.OpenAllSockets();
                        item.Durability = definition.Durability;
                        item.SetFullDurability();
                        item.ItemSlot = freeSlot;
                        var serial = item.EnsureSerial();

                        // K3: the tag first; an item is never saved without it.
                        var giftTag = new GiftItemTag(serial, IsGift: true, IsBound: bound, GiftId: Guid.NewGuid(), Source: "AdminAddItem", GrantedBy: actor.Name, Reason: reason?.Trim() ?? string.Empty, CreatedAtUtc: DateTimeOffset.UtcNow);
                        GiftItemRegistry.Register(giftTag);
                        storage.Items.Add(item);
                        await AdminChangeExecution.SaveAsync(edit, cancellationToken).ConfigureAwait(false);

                        // K4: the origin names the admin, the gift id and the reason (queued; written in the background).
                        HNMO.GameLogic.ItemTraceHelper.RecordGiftOrigin(item, giftTag, account.LoginName, vault ? "Vault" : character.Name);
                        return;
                    }

                    await AdminChangeExecution.SaveAsync(edit, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            operationFailure = exception;
        }

        try
        {
            // Also release after a lost reserve response; ownership checking makes this safe for online accounts.
            await login.ReleaseAccountReservationAsync(account.LoginName, reservationId).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "The offline edit or preview finished, but releasing its login reservation could not be confirmed. Check the current state and login coordination before retrying.",
                    "Thao tác sửa hoặc xem trước khi ngoại tuyến đã xong, nhưng chưa xác nhận được việc nhả giữ chỗ đăng nhập. Hãy kiểm tra trạng thái hiện tại trước khi thử lại."),
                AdminOperationErrorKind.Uncertain,
                operationFailure is null ? exception : new AggregateException(operationFailure, exception));
        }

        if (operationFailure is not null)
        {
            ExceptionDispatchInfo.Capture(operationFailure).Throw();
        }

        return result ?? throw new HostVisibleException(AdminOperationException.L("The offline operation produced no result.", "Thao tác ngoại tuyến không trả về kết quả."));
    }

    private sealed class PreviewStorage : ItemStorage
    {
        internal PreviewStorage(ItemStorage source)
        {
            this.Items = source.Items.Select(i => new Item { Definition = i.Definition, ItemSlot = i.ItemSlot, Level = i.Level }).ToList();
        }
    }
}
