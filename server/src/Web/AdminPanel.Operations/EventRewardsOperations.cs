// <copyright file="EventRewardsOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using PersistenceIdentifiable = HNMO.Persistence.IIdentifiable;

/// <summary>
/// Admin operations for inspecting and editing mini-game event rewards per event level (ROADMAP 14.7)
/// and listing known Chaos Machine recipes for <see cref="HNMO.GameLogic.PlugIns.GameplayRules.ChaosRatesPlugIn"/>.
/// </summary>
/// <param name="persistence">Persistence context provider.</param>
/// <param name="configurations">Game configuration data source.</param>
/// <param name="executor">Authorization and audit executor.</param>
public sealed class EventRewardsOperations(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> configurations,
    AdminOperationExecutor executor)
{
    /// <summary>Loads all known Chaos Machine recipes `(Number, Name)` from NPC craftings.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Recipe number/name pairs sorted by number.</returns>
    [NotExposedToAgents("Admin panel Chaos Machine rate picker only.")]
    public async ValueTask<IReadOnlyList<(short Number, string Name)>> LoadChaosRecipesAsync(CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var owner = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return owner.Monsters
            .SelectMany(m => m.ItemCraftings)
            .GroupBy(c => c.Number)
            .Select(g => (Number: g.Key, Name: g.First().Name.ValueInNeutralLanguage ?? $"Recipe #{g.Key}"))
            .OrderBy(r => r.Number)
            .ToList();
    }

    /// <summary>
    /// Events whose configuration does not consume <see cref="MiniGameDefinition.Rewards"/>;
    /// hosts configure optional extra prizes for them on the timetable instead.
    /// </summary>
    /// <param name="type">The mini-game type.</param>
    /// <returns><c>true</c> if excluded from the VaultChaosRewards per-level list; otherwise <c>false</c>.</returns>
    public static bool UsesExtraPrizeInsteadOfMiniGameRewards(MiniGameType type) =>
        type is MiniGameType.Doppelganger or MiniGameType.ImperialGuardian or MiniGameType.Kanturu;

    /// <summary>Loads mini-game definitions and their configured rewards sorted by type and level.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Definitions with their reward rows and available drop item groups.</returns>
    [NotExposedToAgents("Admin panel event rewards editor UI only.")]
    public async ValueTask<(IReadOnlyList<(Guid Id, MiniGameType Type, byte Level, string Name)> Definitions, IReadOnlyList<MiniGameRewardEntryDto> Rewards, IReadOnlyList<(Guid Id, string Label)> DropGroups)> LoadRewardsAsync(
        CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var owner = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var eligibleDefinitions = owner.MiniGameDefinitions
            .Where(d => !UsesExtraPrizeInsteadOfMiniGameRewards(d.Type))
            .OrderBy(d => d.Type)
            .ThenBy(d => d.GameLevel)
            .ToList();

        var defs = eligibleDefinitions
            .Select(d => (
                Id: (d as PersistenceIdentifiable)?.Id ?? Guid.Empty,
                d.Type,
                d.GameLevel,
                Name: d.Name.ValueInNeutralLanguage ?? $"{d.Type} #{d.GameLevel}"))
            .ToList();

        var rows = new List<MiniGameRewardEntryDto>();
        foreach (var def in eligibleDefinitions)
        {
            var defId = (def as PersistenceIdentifiable)?.Id ?? Guid.Empty;
            var defName = def.Name.ValueInNeutralLanguage ?? $"{def.Type} #{def.GameLevel}";

            // The database gives them in any order; a row must stay in its place after it was saved.
            foreach (var r in def.Rewards.OrderBy(r => r.Rank).ThenBy(r => r.RewardType).ThenBy(r => r.GetId()))
            {
                rows.Add(new MiniGameRewardEntryDto
                {
                    MiniGameDefinitionId = defId,
                    Type = def.Type,
                    GameLevel = def.GameLevel,
                    EventName = defName,
                    RewardId = (r as PersistenceIdentifiable)?.Id ?? Guid.Empty,
                    Rank = r.Rank,
                    RewardType = r.RewardType,
                    RewardAmount = r.RewardAmount,
                    RequiredSuccess = r.RequiredSuccess,
                    ItemRewardGroupId = (r.ItemReward as PersistenceIdentifiable)?.Id,
                    ItemRewardDescription = r.ItemReward?.Description.GetTranslation(CultureInfo.CurrentUICulture) ?? string.Empty,
                });
            }
        }

        var groups = owner.DropItemGroups
            .Where(g => g is PersistenceIdentifiable id && id.Id != Guid.Empty)
            .Select(g =>
            {
                var translated = g.Description.GetTranslation(CultureInfo.CurrentUICulture);
                return (
                    Id: ((PersistenceIdentifiable)g).Id,
                    Label: string.IsNullOrWhiteSpace(translated) ? ((PersistenceIdentifiable)g).Id.ToString("N") : translated);
            })
            .OrderBy(g => g.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return (defs, rows, groups);
    }

    /// <summary>Saves edited reward rows for a single <see cref="MiniGameDefinition"/> level and writes an audit entry.</summary>
    /// <param name="miniGameDefinitionId">Target mini-game definition ID.</param>
    /// <param name="updatedRows">Replacement reward rows for that mini-game level.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="knownRewardIds">Optional reward IDs loaded by the caller; when set, rewards added concurrently outside this set are preserved.</param>
    /// <returns>Number of saved rewards.</returns>
    [NotExposedToAgents("Admin panel event rewards editor UI only.")]
    public ValueTask<int> SaveRewardsForDefinitionAsync(
        Guid miniGameDefinitionId,
        IReadOnlyList<MiniGameRewardEntryDto> updatedRows,
        CancellationToken cancellationToken,
        IReadOnlyCollection<Guid>? knownRewardIds = null) =>
        executor.ExecuteAsync(
            AdminRoles.Administrator,
            "event_rewards_save",
            new { miniGameDefinitionId, count = updatedRows.Count },
            async _ =>
            {
                // A context of its own: the configuration context only reads, a change in it never reaches the database.
                using var context = persistence.CreateNewContext();
                var configurationId = (await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).GetId();
                var owner = await context.GetByIdAsync<GameConfiguration>(configurationId, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminOperationException(AdminOperationException.L("The active game configuration could not be loaded.", "Không thể tải cấu hình trò chơi hiện tại."));
                var def = owner.MiniGameDefinitions.FirstOrDefault(d => d is PersistenceIdentifiable id && id.Id == miniGameDefinitionId)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L($"MiniGameDefinition {miniGameDefinitionId} was not found.", $"Không tìm thấy cấu hình mini-game {miniGameDefinitionId}."),
                        AdminOperationErrorKind.InvalidInput);

                // A row which exists already is changed in place, so what the page doesn't show (for example the
                // gate or statue which has to be destroyed) stays as it is.
                var existing = def.Rewards.ToList();
                var kept = new HashSet<MiniGameReward>(ReferenceEqualityComparer.Instance);
                foreach (var dto in updatedRows)
                {
                    var reward = dto.RewardId == Guid.Empty
                        ? null
                        : existing.FirstOrDefault(r => r is PersistenceIdentifiable id && id.Id == dto.RewardId && !kept.Contains(r));
                    if (reward is null)
                    {
                        reward = context.CreateNew<MiniGameReward>();
                        def.Rewards.Add(reward);
                    }

                    kept.Add(reward);
                    reward.Rank = dto.Rank;
                    reward.RewardType = dto.RewardType;
                    reward.RewardAmount = dto.RewardAmount;
                    reward.RequiredSuccess = dto.RequiredSuccess;
                    reward.ItemReward = dto.ItemRewardGroupId is { } groupId && groupId != Guid.Empty
                        ? owner.DropItemGroups.FirstOrDefault(g => g is PersistenceIdentifiable gid && gid.Id == groupId)
                        : null;
                }

                foreach (var old in existing.Where(r => !kept.Contains(r)))
                {
                    if (knownRewardIds is not null
                        && (rId(old) is not { } oldId || !knownRewardIds.Contains(oldId)))
                    {
                        continue;
                    }

                    def.Rewards.Remove(old);
                    await context.DeleteAsync(old).ConfigureAwait(false);
                }

                static Guid? rId(MiniGameReward reward) => reward is PersistenceIdentifiable id ? id.Id : null;

                await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);

                await this.UpdateRunningGameAsync(configurationId, miniGameDefinitionId, def, cancellationToken).ConfigureAwait(false);

                // The panel reads its own copy again.
                await configurations.InvalidateAsync().ConfigureAwait(false);
                return def.Rewards.Count;
            },
            cancellationToken);

    /// <summary>
    /// Gives the configuration which the running game uses the saved rewards, so they count from the next round on.
    /// Its objects are changed in place or copied; an object of another context must never get into it.
    /// </summary>
    private async ValueTask UpdateRunningGameAsync(Guid configurationId, Guid miniGameDefinitionId, MiniGameDefinition saved, CancellationToken cancellationToken)
    {
        using var context = persistence.CreateNewConfigurationContext();
        var running = (await context.GetAsync<GameConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault(c => c.GetId() == configurationId);
        var definition = running?.MiniGameDefinitions.FirstOrDefault(d => d.GetId() == miniGameDefinitionId);
        if (running is null || definition is null || ReferenceEquals(definition, saved))
        {
            return;
        }

        var savedIds = saved.Rewards.Select(r => r.GetId()).ToHashSet();
        foreach (var removed in definition.Rewards.Where(r => !savedIds.Contains(r.GetId())).ToList())
        {
            definition.Rewards.Remove(removed);
        }

        foreach (var reward in saved.Rewards)
        {
            if (definition.Rewards.FirstOrDefault(r => r.GetId() == reward.GetId()) is { } existing)
            {
                existing.AssignValuesOf(reward, running);
            }
            else
            {
                definition.Rewards.Add(reward.Clone(running));
            }
        }
    }
}
