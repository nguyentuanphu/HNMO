// <copyright file="GremoryCaseAdminOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>A reviewed Gremory Case gift: one item for one account (account storage) or one of its characters.</summary>
/// <param name="RewardId">A stable id; the same id sent twice adds the reward once.</param>
/// <param name="Login">The account's login name.</param>
/// <param name="CharacterName">The character, for the character storage; empty for the account storage.</param>
/// <param name="Group">The item group.</param>
/// <param name="Number">The item number.</param>
/// <param name="Level">The item level.</param>
/// <param name="Skill">Whether the item has its skill.</param>
/// <param name="Luck">Whether the item has luck.</param>
/// <param name="OptionLevel">The option level (0-7).</param>
/// <param name="ExcellentOptions">The excellent option bits.</param>
/// <param name="ExpiresInDays">Days until the reward expires in the case (1-365).</param>
/// <param name="Bound">The host's bound choice; <c>null</c> uses the host's default. A delegate always gets the default.</param>
public sealed record GremoryCaseGiftDraft(Guid RewardId, string Login, string? CharacterName, byte Group, short Number, byte Level, bool Skill, bool Luck, byte OptionLevel, byte ExcellentOptions, int ExpiresInDays, bool? Bound);

/// <summary>
/// The Gremory Case in the admin panel: see what waits in a player's case (this Realm's database), and give one item
/// into it under the K3 gift rule (the host, or a delegate within the daily limits; a reason; reviewed and audited).
/// </summary>
/// <param name="persistence">The Realm's persistence.</param>
/// <param name="configurations">The game configuration.</param>
/// <param name="executor">Authorization and the durable audit.</param>
/// <param name="confirmations">Single-use confirmations of a reviewed preview.</param>
/// <param name="settings">The host write policy.</param>
/// <param name="logger">The logger.</param>
public sealed class GremoryCaseAdminOperations(IPersistenceContextProvider persistence, IDataSource<GameConfiguration> configurations, AdminOperationExecutor executor, AdminChangeConfirmation confirmations, AdminWriteSettings settings, ILogger<GremoryCaseAdminOperations>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    /// <summary>Lists the rewards waiting in an account's Gremory Case (account storage and every character).</summary>
    /// <param name="login">The account's login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rewards; never the auth codes.</returns>
    [AdminOperation(AdminRole.Operator, ReadOnly = true)]
    [NotExposedToAgents("A player's Gremory Case is shown on its admin panel page only.")]
    public async ValueTask<JsonObject> ListAsync(string login, CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        var game = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var accountId = await this.AccountIdAsync(game, login, cancellationToken).ConfigureAwait(false);
        var now = GremoryCaseStore.UtcNow();
        var rewards = new JsonArray();
        foreach (var entry in await GremoryCaseStore.ListAccountAsync(persistence, game, accountId).ConfigureAwait(false))
        {
            var reward = entry.Reward;
            var definition = reward.Item.FindDefinition(game);
            rewards.Add(new JsonObject
            {
                ["id"] = entry.Id.ToString("N"),
                ["storage"] = reward.Storage == GremoryCaseStorage.Account ? "account" : "character",
                ["character"] = reward.CharacterName,
                ["item"] = definition?.Name.ToString() ?? $"{reward.Item.Group}:{reward.Item.Number}",
                ["level"] = reward.Item.Level,
                ["source"] = GremoryCaseReward.SourceName(reward.Source).En,
                ["gift"] = reward.IsGift,
                ["bound"] = reward.Bound,
                ["grantedBy"] = reward.GrantedBy,
                ["receivedAtUtc"] = DateTimeOffset.FromUnixTimeMilliseconds(reward.ReceivedAtUnixMs).UtcDateTime,
                ["expiresAtUtc"] = reward.ExpiresAtUnixMs is { } expires ? DateTimeOffset.FromUnixTimeMilliseconds(expires).UtcDateTime : null,
                ["expired"] = reward.IsExpired(now),
            });
        }

        return new JsonObject { ["login"] = login.Trim(), ["realm"] = GremoryCaseStore.CurrentRealm(), ["max"] = GremoryCaseStore.MaximumPerView, ["rewards"] = rewards };
    }

    /// <summary>Reads the Gremory Case host settings.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The days an event reward waits in the case.</returns>
    [AdminOperation(AdminRole.Operator, ReadOnly = true)]
    [NotExposedToAgents("The Gremory Case settings are shown on its admin panel page only.")]
    public async ValueTask<JsonObject> GetSettingsAsync(CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        return new JsonObject { ["eventRewardDays"] = EventRewardDaysOf(AdminGiftAuthorityService.LoadHostSettings()) };
    }

    /// <summary>
    /// Sets how many days an event reward (one that didn't fit the bag) waits in the Gremory Case (owner decision
    /// 12 Dec 2026: a host setting, default 7). The host or a gift delegate may change it; it is audited.
    /// </summary>
    /// <param name="days">The days, 1-365.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The saved value and the one before.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents("The Gremory Case settings need the interactive admin panel page.")]
    public async ValueTask<JsonObject> SaveEventRewardDaysAsync(int days, CancellationToken cancellationToken)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        if (days is < 1 or > 365)
        {
            throw new AdminOperationException(
                AdminOperationException.L("Choose 1-365 days.", "Hãy chọn từ 1 đến 365 ngày."),
                AdminOperationErrorKind.InvalidInput);
        }

        // The host or a gift delegate, as for the other reward settings; anyone else is refused here.
        await executor.Gifts.PreviewAsync(actor, cancellationToken).ConfigureAwait(false);
        var before = EventRewardDaysOf(AdminGiftAuthorityService.LoadHostSettings());
        return await executor.ExecuteAsync(
            AdminRoles.Administrator,
            "gremory_case_settings_save",
            new { eventRewardDays = days, before },
            verified =>
            {
                var hostSettings = AdminGiftAuthorityService.LoadHostSettings();
                hostSettings.GremoryEventRewardDays = days;
                AdminGiftAuthorityService.SaveHostSettings(hostSettings);
                GremoryCaseService.RefreshSettings();
                this._logger.LogInformation("Gremory Case: event rewards now wait {Days} day(s) (was {Before}), set by {Actor}.", days, before, verified.Name);
                return ValueTask.FromResult(new JsonObject { ["eventRewardDays"] = days, ["before"] = before });
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Previews or gives one reviewed item into a player's Gremory Case under the K3 gift rule.</summary>
    /// <param name="draft">The reviewed gift.</param>
    /// <param name="reason">The mandatory reason (kept with the reward and in the audit, never shown to the player).</param>
    /// <param name="apply">Whether to apply the confirmed preview.</param>
    /// <param name="confirmationToken">The token of this operation's preview.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A preview, or the added reward's id.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents("Gremory Case gifts need the interactive host confirmation page.")]
    public async ValueTask<JsonObject> GiveAsync(GremoryCaseGiftDraft draft, string reason, bool apply, string? confirmationToken, CancellationToken cancellationToken)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        if (draft is null || draft.RewardId == Guid.Empty || string.IsNullOrWhiteSpace(draft.Login) || draft.Login.Trim().Length > 10
            || (draft.CharacterName?.Trim().Length ?? 0) > 10 || draft.ExpiresInDays is < 1 or > 365 || draft.OptionLevel > 7 || draft.ExcellentOptions > 63 || draft.Level > 15
            || string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            throw new AdminOperationException(
                AdminOperationException.L("Supply one account, an item, 1-365 days and a reason.", "Cần nhập một tài khoản, một vật phẩm, số ngày từ 1 đến 365 và lý do."),
                AdminOperationErrorKind.InvalidInput);
        }

        reason = reason.Trim();
        var login = draft.Login.Trim();
        var characterName = string.IsNullOrWhiteSpace(draft.CharacterName) ? null : draft.CharacterName.Trim();
        using (await confirmations.Gate.LockAsync(cancellationToken).ConfigureAwait(false))
        {
            var game = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var definition = game.Items.FirstOrDefault(d => d.Group == draft.Group && d.Number == draft.Number);
            var specification = new ItemSpecification(draft.Group, draft.Number, draft.Level, draft.Skill, draft.Luck, draft.OptionLevel, draft.ExcellentOptions);
            if (definition is null || !GameMasterItemFactory.IsValid(definition, specification))
            {
                throw new AdminOperationException(
                    AdminOperationException.L("The item or its options are not valid for this server.", "Vật phẩm hoặc tùy chọn không hợp lệ cho máy chủ này."),
                    AdminOperationErrorKind.InvalidInput);
            }

            if (!definition.IsActive)
            {
                throw new AdminOperationException(
                    AdminOperationException.L("This item is inactive in the current realm and cannot be granted.", "Vật phẩm này đang tắt ở máy chủ hiện tại nên không thể cấp."),
                    AdminOperationErrorKind.InvalidInput);
            }

            Guid accountId;
            Guid? characterId = null;
            using (var context = persistence.CreateNewPlayerContext(game))
            {
                var account = await context.GetAccountByLoginNameAsync(login, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L("The account does not exist.", "Tài khoản không tồn tại."),
                        AdminOperationErrorKind.InvalidInput);
                accountId = account.GetId();
                if (characterName is not null)
                {
                    var character = account.Characters.FirstOrDefault(c => string.Equals(c.Name, characterName, StringComparison.Ordinal))
                        ?? throw new AdminOperationException(
                            AdminOperationException.L("The character is not on this account.", "Nhân vật không thuộc tài khoản này."),
                            AdminOperationErrorKind.InvalidInput);
                    characterId = character.GetId();
                }
            }

            // K3: the review only checks who may give and resolves the bound choice; the gift counts towards a delegate's
            // daily item limit only once its confirmation was taken (below).
            var preview = await executor.Gifts.PreviewAsync(actor, cancellationToken).ConfigureAwait(false);
            var isBound = preview.ResolveBound(draft.Bound);
            var storage = characterName is null ? GremoryCaseStorage.Account : GremoryCaseStorage.Character;
            var arguments = new
            {
                draft.RewardId,
                login,
                character = characterName,
                storage = characterName is null ? "account" : "character",
                item = $"{draft.Group}:{draft.Number}+{draft.Level}",
                draft.Skill,
                draft.Luck,
                draft.OptionLevel,
                draft.ExcellentOptions,
                draft.ExpiresInDays,
                bound = isBound,
                reason,
            };

            // Owner decision 12 Dec: a full case removes its oldest reward(s); the review shows which.
            var evictions = await GremoryCaseStore.PreviewEvictionAsync(persistence, game, accountId, storage, characterId).ConfigureAwait(false);
            var removesOldest = new JsonArray(evictions.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.Id.ToString("N"),
                ["item"] = e.Reward.Item.FindDefinition(game)?.Name.ToString() ?? $"{e.Reward.Item.Group}:{e.Reward.Item.Number}",
                ["character"] = e.Reward.CharacterName,
            }).ToArray());
            var change = new JsonObject { ["item"] = definition.Name.ToString(), ["bound"] = isBound, ["storage"] = arguments.storage, ["removesOldest"] = removesOldest };
            const string operation = "gremory_case_give";
            if (!apply)
            {
                return confirmations.Preview(actor, operation, arguments, change);
            }

            confirmations.Consume(actor, operation, arguments, change, confirmationToken);
            var permit = await executor.Gifts.AuthorizeAsync(actor, reason, new GiftAmounts(1, 0), cancellationToken).ConfigureAwait(false);
            if (permit.ResolveBound(draft.Bound) != isBound)
            {
                throw new AdminOperationException(
                    AdminOperationException.L("The gift rule changed; review the gift again.", "Quy tắc quà tặng đã thay đổi; hãy kiểm tra lại quà tặng."),
                    AdminOperationErrorKind.Conflict);
            }

            return await executor.ExecuteAsync(
                AdminRoles.Administrator,
                operation,
                arguments,
                async verified =>
                {
                    if (verified.Id != actor.Id || verified.Frontend != actor.Frontend)
                    {
                        throw new AdminOperationException(
                            AdminOperationException.L("The authenticated host changed; review the gift again.", "Tài khoản chủ máy xác thực đã thay đổi; hãy kiểm tra lại quà tặng."),
                            AdminOperationErrorKind.Forbidden);
                    }

                    var item = GremoryCaseItem.From(GameMasterItemFactory.CreateItem(definition, specification));
                    var result = await GremoryCaseStore.AddAsync(
                        persistence,
                        game,
                        accountId,
                        characterName is null ? GremoryCaseStorage.Account : GremoryCaseStorage.Character,
                        characterId,
                        characterName,
                        item,
                        GremoryCaseSource.Gift,
                        draft.ExpiresInDays,
                        (isBound, verified.Name, reason),
                        "admin",
                        this._logger,
                        draft.RewardId).ConfigureAwait(false);
                    if (!result.Added)
                    {
                        if (result.Error == "conflict")
                        {
                            throw new AdminOperationException(
                                AdminOperationException.L("This reward id belongs to another gift. Review the gift again to get a new id.", "Mã phần thưởng này thuộc về một quà tặng khác. Hãy kiểm tra lại để lấy mã mới."),
                                AdminOperationErrorKind.Conflict);
                        }

                        // A database error may still have written it: the same reward id, unchanged, can be given again safely.
                        throw new AdminOperationException(
                            AdminOperationException.L("The gift needs confirmation. Give the same gift again unchanged to settle it.", "Quà tặng cần xác nhận lại. Hãy gửi lại đúng quà tặng này để hoàn tất."),
                            AdminOperationErrorKind.Uncertain);
                    }

                    return new JsonObject
                    {
                        ["status"] = "Added",
                        ["rewardId"] = result.Id.ToString("N"),
                        ["bound"] = isBound,
                        ["removedOldest"] = JsonSerializer.SerializeToNode(result.Evicted.Select(e => e.Id.ToString("N")).ToArray()),
                    };
                },
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static int EventRewardDaysOf(HostSettings hostSettings)
        => hostSettings.GremoryEventRewardDays is >= 1 and <= 365 ? hostSettings.GremoryEventRewardDays : GremoryCaseService.DefaultEventRewardExpiryDays;

    private async ValueTask<Guid> AccountIdAsync(GameConfiguration game, string login, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(login) || login.Trim().Length > 10)
        {
            throw new AdminOperationException(
                AdminOperationException.L("Supply one account login.", "Cần nhập tên đăng nhập tài khoản."),
                AdminOperationErrorKind.InvalidInput);
        }

        using var context = persistence.CreateNewPlayerContext(game);
        var account = await context.GetAccountByLoginNameAsync(login.Trim(), cancellationToken).ConfigureAwait(false)
            ?? throw new AdminOperationException(
                AdminOperationException.L("The account does not exist.", "Tài khoản không tồn tại."),
                AdminOperationErrorKind.InvalidInput);
        return account.GetId();
    }
}
