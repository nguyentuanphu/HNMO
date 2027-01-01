// <copyright file="GmGiftCommandGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.Interfaces;

/// <summary>Enforces K3 host-only /set* restriction, delegated GM permissions, and bound-item registration on /item.</summary>
public sealed class GmGiftCommandGate
{
    private static readonly HashSet<string> HostOnlyCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "/set",
        "/setlevel",
        "/setleveluppoints",
        "/setmasterlevel",
        "/setmasterleveluppoints",
        "/setmoney",
        "/setresets",
    };

    private readonly GmPermissionStore _store;
    private readonly GiftItemRegistry _registry;

    /// <summary>Initializes a new instance of the <see cref="GmGiftCommandGate"/> class.</summary>
    /// <param name="store">The GM permission store.</param>
    /// <param name="registry">The bound-item registry.</param>
    public GmGiftCommandGate(GmPermissionStore store, GiftItemRegistry? registry = null)
    {
        this._store = store;
        this._registry = registry ?? GiftItemRegistry.Instance;
    }

    /// <summary>Returns whether <paramref name="commandKey"/> is restricted to full host administrators.</summary>
    /// <param name="commandKey">The slash command key.</param>
    /// <returns><c>true</c> if host-only.</returns>
    public static bool IsHostOnlyCommand(string commandKey)
        => !string.IsNullOrWhiteSpace(commandKey) && HostOnlyCommands.Contains(commandKey.Trim());

    /// <summary>Authorizes <paramref name="player"/> to execute <paramref name="command"/>.</summary>
    /// <param name="player">The executing player.</param>
    /// <param name="command">The command.</param>
    /// <param name="message">The full command line.</param>
    /// <returns><c>true</c> if authorized; otherwise <c>false</c> after notifying the player.</returns>
    public ValueTask<bool> MayUseAsync(Player player, IChatCommandPlugIn command, string message)
    {
        var login = player.Account?.LoginName;
        var characterName = player.SelectedCharacter?.Name;
        var now = player.GameContext.Clock.UtcNow;
        if (IsHostOnlyCommand(command.Key) && !this._store.IsFullHostAdmin(login))
        {
            var requiredGroup = GmCommandPermissionCatalog.Resolve(command.Key);
            this._store.RecordStructuredAudit(now, characterName, login, command.Key, message, requiredGroup, allowed: false, reason: "hostOnly");
            this._store.RecordAudit($"DENIED HOST-ONLY {login ?? "?"} {command.Key}: {GmPermissionStore.ShortenText(message)}");
            player.ShowMessage(() => player.GetText(
                $"GM command '{command.Key}' is restricted to Host Administrators.",
                $"Lệnh GM '{command.Key}' chỉ dành cho Quản trị viên máy chủ."));
            return new(false);
        }

        if (!this._store.AuthorizeAndAudit(characterName, login, command.Key, message, now, out var required, out var reason))
        {
            player.ShowMessage(() => reason == "unlistedStaff"
                ? player.GetText(
                    $"GM command '{command.Key}' denied: your character is not listed for staff permissions.",
                    $"Từ chối lệnh GM '{command.Key}': nhân vật của bạn chưa được cấp quyền trong danh sách nhân viên.")
                : reason == "accountMismatch"
                    ? player.GetText(
                        $"GM command '{command.Key}' denied: staff account does not match.",
                        $"Từ chối lệnh GM '{command.Key}': tài khoản nhân viên không khớp.")
                    : player.GetText(
                        $"GM command '{command.Key}' denied: missing permission '{required}'.",
                        $"Từ chối lệnh GM '{command.Key}': thiếu quyền '{required}'."));
            return new(false);
        }

        return new(true);
    }

    /// <summary>Checks whether <paramref name="player"/> may create an item via /item.</summary>
    /// <param name="player">The GM player.</param>
    /// <param name="reason">The optional reason text.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public ValueTask<bool> MayCreateItemAsync(Player player, string? reason)
    {
        var login = player.Account?.LoginName;
        if (this._store.IsFullHostAdmin(login))
        {
            return new(true);
        }

        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(reason))
        {
            player.ShowMessage(() => player.GetText(
                "Delegated GMs must provide a reason when creating items.",
                "GM được ủy quyền phải nhập lý do khi tạo vật phẩm."));
            return new(false);
        }

        if (!this._store.CanCreateItemToday(login, player.GameContext.Clock.UtcNow))
        {
            player.ShowMessage(() => player.GetText(
                "Daily GM item creation limit reached.",
                "Đã đạt giới hạn tạo vật phẩm GM trong ngày."));
            return new(false);
        }

        return new(true);
    }

    /// <summary>Records a created item and binds it when created by a delegated GM.</summary>
    /// <param name="player">The GM player.</param>
    /// <param name="item">The created item.</param>
    /// <param name="reason">The creation reason.</param>
    /// <returns>The completed task.</returns>
    public ValueTask NoteCreatedItemAsync(Player player, Item item, string? reason)
    {
        var login = player.Account?.LoginName;
        if (!string.IsNullOrWhiteSpace(login) && !this._store.IsFullHostAdmin(login))
        {
            this._registry.Bind(item);
            this._store.RecordCreatedItem(login, player.GameContext.Clock.UtcNow);
        }

        this._store.RecordAudit($"ITEM {login ?? "?"} {item.Serial} reason={reason ?? string.Empty}");
        return default;
    }

    /// <summary>Records a granted item and binds it when requested as bound.</summary>
    /// <param name="player">The receiving player.</param>
    /// <param name="item">The granted item.</param>
    /// <param name="specification">The grant specification.</param>
    /// <returns>The completed task.</returns>
    public ValueTask NoteGrantedItemAsync(Player player, Item item, ItemSpecification specification)
    {
        if (specification.Bound ?? true)
        {
            this._registry.Bind(item);
        }

        this._store.RecordAudit($"GRANT {player.SelectedCharacter?.Name ?? "?"} {item.Serial} by={specification.GrantedBy ?? string.Empty} reason={specification.GrantReason ?? string.Empty}");
        return default;
    }

    /// <summary>Records an unauthorized GM command attempt.</summary>
    /// <param name="player">The player.</param>
    /// <param name="command">The command.</param>
    /// <param name="message">The raw message.</param>
    public void NoteRefusal(Player player, IChatCommandPlugIn command, string message)
    {
        var group = GmCommandPermissionCatalog.Resolve(command.Key);
        this._store.RecordStructuredAudit(
            player.GameContext.Clock.UtcNow,
            player.SelectedCharacter?.Name,
            player.Account?.LoginName,
            command.Key,
            message,
            group,
            allowed: false,
            reason: "insufficientStatus");
        this._store.RecordAudit($"REFUSED {player.Account?.LoginName ?? "?"} {command.Key}: {GmPermissionStore.ShortenText(message)}");
    }
}
