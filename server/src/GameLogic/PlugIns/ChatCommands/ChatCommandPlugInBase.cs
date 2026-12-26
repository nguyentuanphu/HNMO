// <copyright file="ChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.AttributeSystem;
using HNMO.Interfaces;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.GmManager;
using HNMO.GameLogic.Seasons;
using HNMO.Pathfinding;
using HNMO.Persistence;

/// <summary>
/// Internal hook allowing <see cref="PlayerActions.Chat.ChatMessageCommandProcessor"/> to inject an isolated <see cref="GmPermissionStore"/> for tests.
/// </summary>
internal interface IGmPermissionStoreConsumer
{
    /// <summary>Gets or sets the GM permission store.</summary>
    GmPermissionStore? GmStore { get; set; }
}

/// <summary>
/// The base of every chat command plug in.
/// </summary>
/// <typeparam name="T">The type of arguments base.</typeparam>
public abstract class ChatCommandPlugInBase<T> : IChatCommandPlugIn, IGmPermissionStoreConsumer
    where T : ArgumentsBase, new()
{
    private readonly System.Threading.AsyncLocal<string?> _currentCommandText = new();

    /// <inheritdoc/>
    GmPermissionStore? IGmPermissionStoreConsumer.GmStore { get; set; }
    /// <inheritdoc/>
    public abstract string Key { get; }

    /// <inheritdoc/>
    public abstract CharacterStatus MinCharacterStatusRequirement { get; }

    /// <inheritdoc/>
    public virtual async ValueTask HandleCommandAsync(Player player, string command)
    {
        var previousCommand = this._currentCommandText.Value;
        this._currentCommandText.Value = command;
        try
        {
            var arguments = await command.TryParseArgumentsAsync<T>(player).ConfigureAwait(false);
            if (arguments is not null)
            {
                await this.DoHandleCommandAsync(player, arguments).ConfigureAwait(false);
            }
        }
        catch (PersistenceConflictException ex)
        {
            player.Logger.LogWarning(ex, "The change of the chat command '{command}' was not saved.", this.Key);
            await ShowNotSavedAsync(player).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, $"Unexpected error handling the chat command '{this.Key}'.", command);
        }
        finally
        {
            this._currentCommandText.Value = previousCommand;
        }
    }

    /// <summary>
    /// Handles the chat command safely.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="arguments">The arguments.</param>
    protected abstract ValueTask DoHandleCommandAsync(Player player, T arguments);

    /// <summary>
    /// Authorizes and audits a GM-privileged branch inside a command whose <see cref="MinCharacterStatusRequirement"/>
    /// is below <see cref="CharacterStatus.GameMaster"/>.
    /// </summary>
    /// <param name="player">The invoking player.</param>
    /// <returns><c>true</c> if authorized; otherwise <c>false</c> after sending a localized denial message.</returns>
    protected async ValueTask<bool> AuthorizeGmCommandBranchAsync(Player player)
    {
        var store = ((IGmPermissionStoreConsumer)this).GmStore ?? GmPermissionStore.Default;
        var fullCommandText = this._currentCommandText.Value ?? this.Key;
        var (allowed, required) = store.AuthorizeAndAudit(
            player.SelectedCharacter?.Name ?? player.Name,
            player.Account?.LoginName ?? string.Empty,
            this.Key,
            fullCommandText);
        if (!allowed)
        {
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            var label = GmCommandPermissionCatalog.FormatLabel(required, isVi);
            await player.ShowBlueMessageAsync(isVi
                ? $"Từ chối lệnh GM '{this.Key}': thiếu quyền '{label}'."
                : $"GM command '{this.Key}' denied: missing permission '{label}'.").ConfigureAwait(false);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Gets a player by his character name.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="characterName">The character name.</param>
    /// <returns>The target player.</returns>
    protected async ValueTask<Player?> GetPlayerByCharacterNameAsync(Player player, string characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharacterNameIsRequired)).ConfigureAwait(false);
            return null;
        }

        var result = player.GameContext.GetPlayerByCharacterName(characterName);
        if (result is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharacterNotFound), characterName).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// Gets a guild id by name.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="guildName">The guild name.</param>
    /// <returns>The guild id.</returns>
    protected async ValueTask<uint?> GetGuildIdByNameAsync(Player player, string guildName)
    {
        var guildServer = (player.GameContext as IGameServerContext)!.GuildServer;
        var guildId = await guildServer.GetGuildIdByNameAsync(guildName).ConfigureAwait(false);

        if (guildId == 0)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GuildNotFound), guildName).ConfigureAwait(false);
            return null;
        }

        return guildId;
    }

    /// <summary>
    /// Gets a exit gate.
    /// </summary>
    /// <param name="gameMaster">The game master.</param>
    /// <param name="map">The name or id of the map.</param>
    /// <param name="coordinates">The coordinates X and Y.</param>
    /// <returns>The ExitGate.</returns>
    protected async ValueTask<ExitGate?> GetExitGateAsync(Player gameMaster, string map, Point coordinates)
    {
        if (coordinates == default)
        {
            var result = this.GetWarpInfo(gameMaster, map)?.Gate;
            if (result is null)
            {
                await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MapNotFound), map).ConfigureAwait(false);
            }

            return result;
        }

        var mapDefinition = ushort.TryParse(map, out var mapId)
            ? (await gameMaster.GameContext.GetMapAsync(mapId).ConfigureAwait(false))?.Definition
            : gameMaster.GameContext.Configuration.Maps.FirstOrDefault(x =>
                x.Name.GetTranslationAsSpan(gameMaster.Culture).Equals(map, StringComparison.OrdinalIgnoreCase)
                || x.Name.ValueInNeutralLanguageAsSpan.Equals(map, StringComparison.OrdinalIgnoreCase));

        if (mapDefinition is null)
        {
            await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MapNotFound), map).ConfigureAwait(false);
            return null;
        }

        return new ExitGate
        {
            Map = mapDefinition,
            X1 = coordinates.X,
            X2 = coordinates.X,
            Y1 = coordinates.Y,
            Y2 = coordinates.Y,
        };
    }

    /// <summary>
    /// Gets a warp info.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The name or id of the map.</param>
    /// <returns>The WarpInfo.</returns>
    protected WarpInfo? GetWarpInfo(Player player, string map)
    {
        var warpList = player.GameContext.Configuration.WarpList;
        return ushort.TryParse(map, out var mapId)
            ? warpList.FirstOrDefault(info => info.Gate?.Map?.Number == mapId)
            : warpList.FirstOrDefault(info => map.Equals(info.Name.GetTranslationAsSpan(player.Culture), StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>
    /// Change <see cref="AccountState"/> from Account by character name.
    /// </summary>
    /// <param name="gameMaster">GameMaster Player.</param>
    /// <param name="name">Name of character to be changed.</param>
    /// <param name="accountState">New <see cref="AccountState"/>.</param>
    /// <returns>Flag, if successful.</returns>
    protected async ValueTask<bool> TryChangeAccountStateByCharacterNameAsync(Player gameMaster, string? name, AccountState accountState)
    {
        if (string.IsNullOrEmpty(name))
        {
            await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharacterNameIsRequired)).ConfigureAwait(false);
            return false;
        }

        return await this.ChangeAccountStateAsync(gameMaster, context => context.GetAccountByCharacterNameAsync(name), accountState).ConfigureAwait(false);
    }

    /// <summary>
    /// Change <see cref="AccountState"/> from Account by login name.
    /// </summary>
    /// <param name="gameMaster">GameMaster Player.</param>
    /// <param name="loginName">Login from account to be changed.</param>
    /// <param name="accountState">New <see cref="AccountState"/>.</param>
    protected async ValueTask<bool> ChangeAccountStateByLoginNameAsync(Player gameMaster, string? loginName, AccountState accountState)
    {
        if (string.IsNullOrEmpty(loginName))
        {
            await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LoginNameRequired)).ConfigureAwait(false);
            return false;
        }

        return await this.ChangeAccountStateAsync(gameMaster, context => context.GetAccountByLoginNameAsync(loginName), accountState).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes ChatBanUntil value from Account.
    /// </summary>
    /// <param name="player">Player to be banned/unbanned.</param>
    /// <param name="chatBanUntil">Date and time until which the chat ban is in effect.</param>
    protected async ValueTask<bool> ChangeAccountChatBanUntilAsync(Player player, DateTime? chatBanUntil)
    {
        if (player.Account == null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AccountNotFound)).ConfigureAwait(false);
            return false;
        }

        player.Account.ChatBanUntil = chatBanUntil;
        await SeasonSharedAccounts.ChangeSharedAccountAsync(player.Account.LoginName, player.GameContext.Configuration, account => account.ChatBanUntil = chatBanUntil).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Tries to get the stat attribute of the player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="statType">Type of the stat.</param>
    /// <returns>The found stat attribute, or <see langword="null"/>.</returns>
    protected async ValueTask<AttributeDefinition?> TryGetAttributeAsync(Player player, string? statType)
    {
        if (player.SelectedCharacter is not { } selectedCharacter)
        {
            return null;
        }

        var attribute = statType switch
        {
            "str" => Stats.BaseStrength,
            "agi" => Stats.BaseAgility,
            "vit" => Stats.BaseVitality,
            "ene" => Stats.BaseEnergy,
            "cmd" => Stats.BaseLeadership,
            _ => null,
        };
        if (attribute is null)
        {
            await player.ShowLocalizedBlueMessageAsync(PlayerMessage.UnknownAttribute, statType).ConfigureAwait(false);
            return null;
        }

        if (selectedCharacter.Attributes.All(sa => sa.Definition != attribute))
        {
            await player.ShowLocalizedBlueMessageAsync(PlayerMessage.CharacterHasNoStatAttribute, statType).ConfigureAwait(false);
            return null;
        }

        return attribute;
    }

    private async ValueTask<bool> ChangeAccountStateAsync(Player gameMaster, Func<HNMO.Persistence.IPlayerContext, ValueTask<Account?>> accountSelector, AccountState accountState)
    {
        using var context = gameMaster.GameContext.PersistenceContextProvider.CreateNewPlayerContext(gameMaster.GameContext.Configuration);
        var account = await accountSelector(context).ConfigureAwait(false);

        if (account == null)
        {
            await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AccountNotFound)).ConfigureAwait(false);
            return false;
        }

        if (accountState == AccountState.Normal && IsSoftDeleted(account.LoginName))
        {
            await gameMaster.ShowBlueMessageAsync(
                LocalizedString.WithVietnamese(
                    "This account is soft-deleted. Use Restore in the admin panel instead.",
                    "Tài khoản này đã bị xóa tạm thời. Hãy dùng chức năng Khôi phục trong trang quản trị.")
                    .GetTranslation(gameMaster.Culture)!).ConfigureAwait(false);
            return false;
        }

        foreach (var character in account.Characters)
        {
            var player = gameMaster.GameContext.GetPlayerByCharacterName(character.Name ?? string.Empty);

            // disconnect to change account
            if (player != null)
            {
                await player.DisconnectAsync().ConfigureAwait(false);
                break;
            }
        }

        if (HNMO.Persistence.SharedAccountStore.Current is { } sharedStore)
        {
            var updated = await sharedStore.SetAccountStateAsync(account.LoginName, accountState).ConfigureAwait(false);
            if (!updated && sharedStore is HNMO.Persistence.IPersistenceContextProvider sharedProvider)
            {
                using var sharedContext = sharedProvider.CreateNewPlayerContext(gameMaster.GameContext.Configuration);
                if (await sharedContext.GetAccountByLoginNameAsync(account.LoginName).ConfigureAwait(false) is { } sharedAccount)
                {
                    sharedAccount.State = accountState;
                    updated = await sharedContext.SaveChangesAsync().ConfigureAwait(false);
                }
            }

            if (!updated)
            {
                await ShowNotSavedAsync(gameMaster).ConfigureAwait(false);
                return false;
            }
        }
        else if (HNMO.Interfaces.HnmoSeasonInstance.UsesSeparateSharedDatabase())
        {
            await ShowNotSavedAsync(gameMaster).ConfigureAwait(false);
            return false;
        }

        account.State = accountState;
        if (!await context.SaveChangesAsync().ConfigureAwait(false))
        {
            await ShowNotSavedAsync(gameMaster).ConfigureAwait(false);
            return false;
        }

        return true;
    }

    private static ValueTask ShowNotSavedAsync(Player gameMaster) =>
        gameMaster.ShowBlueMessageAsync(string.Equals(gameMaster.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? "Chưa lưu được thay đổi. Hãy thử lại."
            : "The change could not be saved. Please try again.");

    private static bool IsSoftDeleted(string loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        var statePath = HNMO.GameLogic.PlugIns.HnmoStateStore.ResolveStateFilePath(HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName)
            ?? System.IO.Path.GetFullPath(HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName);
        var backend = HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(statePath);
        backend.EnsureSchema();
        var key = loginName.Trim().ToLowerInvariant();
        return backend.LoadAll("accounts.softDelete").Any(r => string.Equals(r.ScopeId, key, StringComparison.OrdinalIgnoreCase));
    }
}