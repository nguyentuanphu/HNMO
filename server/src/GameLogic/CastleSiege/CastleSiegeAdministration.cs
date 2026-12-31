// <copyright file="CastleSiegeAdministration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.CastleSiege.NPC;
using HNMO.Persistence;

/// <summary>
/// Provides serialized administrative operations and read-only status snapshots for one Castle Siege plug-in.
/// </summary>
/// <remarks>
/// This is deliberately a game-logic service instead of exposing mutable runtime state to management clients.
/// It is intended for trusted in-process callers, such as the administration panel.
/// </remarks>
public sealed class CastleSiegeAdministration
{
    private readonly CastleSiegePlugIn _plugIn;

    /// <summary>
    /// Initializes a new instance of the <see cref="CastleSiegeAdministration"/> class.
    /// </summary>
    /// <param name="plugIn">The active Castle Siege plug-in.</param>
    public CastleSiegeAdministration(CastleSiegePlugIn plugIn)
    {
        this._plugIn = plugIn;
    }

    /// <summary>
    /// Gets a stable snapshot of the Castle Siege runtime state.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <returns>The snapshot, or <see langword="null"/> when the event has not initialized yet.</returns>
    public async ValueTask<CastleSiegeAdministrationSnapshot?> GetSnapshotAsync(IGameContext gameContext)
    {
        var context = this._plugIn.GetContext(gameContext);
        if (context is null)
        {
            return null;
        }

        CastleSiegeAdministrationSnapshot snapshot;
        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return null;
            }

            var rewardItem = context.Configuration.RewardItemDefinition;
            snapshot = new CastleSiegeAdministrationSnapshot(
                context.CurrentState,
                context.StateStartTimeUtc,
                context.StateEndTimeUtc,
                context.SiegeData.IsOccupied,
                context.SiegeData.OwnerGuildId,
                null,
                context.SiegeData.TaxChaos,
                context.SiegeData.TaxStore,
                context.SiegeData.TaxHunt,
                context.Tribute,
                context.RegisteredGuilds.Values
                    .OrderBy(registration => registration.RegistrationOrder)
                    .Select(registration => new CastleSiegeRegistrationSnapshot(
                        registration.GuildId,
                        registration.GuildName,
                        registration.Marks,
                        registration.RegistrationOrder))
                    .ToList(),
                CreateNpcSnapshots(context),
                rewardItem is null ? null : (byte)rewardItem.Group,
                rewardItem?.Number,
                context.Configuration.GuildScoreCastleSiege,
                context.Configuration.GuildScoreCastleSiegeMembers,
                context.Configuration.ParticipantRewardMinSeconds,
                context.Configuration.LordsMixEnabled,
                context.Configuration.LordsMixLimit,
                context.Configuration.LordsMixLimitPeriod);
        }
        finally
        {
            context.ExecutionLock.Release();
        }

        return await ResolveGuildNamesAsync(context, snapshot).ConfigureAwait(false);
    }

    /// <summary>
    /// Requests a state transition on the next Castle Siege timer tick.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <param name="state">The state to enter.</param>
    /// <returns>The operation result.</returns>
    public CastleSiegeAdministrationResult ForceState(IGameContext gameContext, CastleSiegeState state)
    {
        if (!Enum.IsDefined(state))
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.InvalidState);
        }

        if (this._plugIn.GetContext(gameContext) is not { } context)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        context.RequestState(state);
        return CastleSiegeAdministrationResult.Succeeded;
    }

    /// <summary>
    /// Assigns the castle to the guild with the specified name.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <param name="guildName">The guild name.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> SetOwnerAsync(IGameContext gameContext, string guildName)
    {
        if (string.IsNullOrWhiteSpace(guildName))
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.GuildNameRequired);
        }

        if (gameContext is not IGameServerContext gameServerContext)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.GameServerContextRequired);
        }

        // Resolve the name before taking the event lock. This works for offline guilds and avoids holding the
        // state-machine lock while the guild server performs its persistence lookup.
        var canonicalGuildName = guildName.Trim();
        var guildId = await gameServerContext.GuildServer
            .GetPersistentGuildIdByNameAsync(canonicalGuildName)
            .ConfigureAwait(false);
        if (guildId is null)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.GuildNotFound);
        }

        canonicalGuildName = await gameServerContext.GuildServer
            .GetPersistentGuildNameAsync(guildId.Value)
            .ConfigureAwait(false);
        if (canonicalGuildName is null)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.GuildNotFound);
        }

        var context = this._plugIn.GetContext(gameContext);
        if (context is null)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        var ownershipChanged = false;
        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            if (context.CurrentState == CastleSiegeState.Start)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.OwnerChangeDuringBattle);
            }

            ownershipChanged = CastleSiegeCrownMechanics.ApplyOwner(context, guildId.Value);
            if (ownershipChanged)
            {
                await context.SaveOwnerAsync().ConfigureAwait(false);
                await CastleSiegeGuildSelector.UpdateAfterOwnerChangeAsync(context).ConfigureAwait(false);
            }
        }
        finally
        {
            context.ExecutionLock.Release();
        }

        if (ownershipChanged)
        {
            await CastleSiegeEconomyNotifier.BroadcastTaxRatesAsync(context).ConfigureAwait(false);
            await CastleSiegeCrownMechanics.BroadcastOwnershipChangeAsync(context, canonicalGuildName).ConfigureAwait(false);
        }

        return CastleSiegeAdministrationResult.Succeeded;
    }

    /// <summary>
    /// Clears all registrations and selected guilds, then schedules the first idle state.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> ResetCycleAsync(IGameContext gameContext)
    {
        var context = this._plugIn.GetContext(gameContext);
        if (context is null)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            if (context.CurrentState is CastleSiegeState.Ready or CastleSiegeState.Start or CastleSiegeState.End)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.ResetDuringActiveSiege);
            }

            // These persistence operations and the despawn intentionally stay under the event lock so the periodic
            // state machine cannot observe or persist a partially reset cycle.
            await context.ClearRegistrationsAsync().ConfigureAwait(false);
            context.FinalGuildList.Clear();
            await context.SaveFinalGuildListAsync().ConfigureAwait(false);
            context.ClearPlayerJoinSides();
            context.ParticipantTracking.Clear();
            context.MiddleOwnerGuildId = null;
            context.CrownUser = null;
            context.PreviousCrownUser = null;
            Array.Clear(context.SwitchUsers);
            context.CrownAccumulatedTime = TimeSpan.Zero;
            context.IsCrownAvailable = false;
            context.LastCrownUpdateUtc = DateTime.MinValue;
            context.LastBroadcastSwitchInfos.Clear();
            context.LastBroadcastCrownAvailability = null;
            context.NextParticipantUpdateUtc = DateTime.MaxValue;
            await context.NpcController.DespawnAllAsync().ConfigureAwait(false);

            // The request is processed by the periodic task, which owns schedule calculation and state-enter notifications.
            context.RequestState(CastleSiegeState.Idle1);
            return CastleSiegeAdministrationResult.Succeeded;
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    /// <summary>
    /// Updates all Castle Siege tax settings.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <param name="chaosTax">The Chaos Machine tax percentage.</param>
    /// <param name="storeTax">The personal-store tax percentage.</param>
    /// <param name="huntTax">The Land of Trials entrance fee.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> SetTaxesAsync(
        IGameContext gameContext,
        byte chaosTax,
        byte storeTax,
        int huntTax)
    {
        if (chaosTax > CastleSiegeTaxProvider.MaximumPercentageTax
            || storeTax > CastleSiegeTaxProvider.MaximumPercentageTax
            || huntTax < 0
            || huntTax > CastleSiegeTaxProvider.MaximumHuntTax)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.TaxOutOfRange);
        }

        var context = this._plugIn.GetContext(gameContext);
        if (context is null)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            if (context.CurrentState == CastleSiegeState.Start)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.TaxChangeDuringBattle);
            }

            context.SiegeData.TaxChaos = chaosTax;
            context.SiegeData.TaxStore = storeTax;
            context.SiegeData.TaxHunt = huntTax;
            await context.SaveOwnerAsync().ConfigureAwait(false);
        }
        finally
        {
            context.ExecutionLock.Release();
        }

        await CastleSiegeEconomyNotifier.BroadcastTaxRatesAsync(context).ConfigureAwait(false);
        return CastleSiegeAdministrationResult.Succeeded;
    }

    /// <summary>
    /// Clears the accumulated Castle Siege tribute.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> ClearTributeAsync(IGameContext gameContext)
    {
        var context = this._plugIn.GetContext(gameContext);
        if (context is null)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            if (context.CurrentState == CastleSiegeState.Start)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.TributeClearDuringBattle);
            }

            context.CollectTaxes();
            context.SiegeData.TributeMoney = 0;
            await context.SaveOwnerAsync().ConfigureAwait(false);
            return CastleSiegeAdministrationResult.Succeeded;
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    /// <summary>
    /// Removes one guild registration.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <param name="guildId">The persistent identifier of the registered guild.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> RemoveRegistrationAsync(IGameContext gameContext, Guid guildId)
    {
        var context = this._plugIn.GetContext(gameContext);
        if (context is null)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            if (context.CurrentState is not (CastleSiegeState.RegisterGuild or CastleSiegeState.RegisterMark))
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.RegistrationChangeOutsideRegistration);
            }

            if (!context.RegisteredGuilds.TryGetValue(guildId, out var registration))
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.RegistrationMissing);
            }

            await context.RemoveRegistrationAsync(registration).ConfigureAwait(false);
            return CastleSiegeAdministrationResult.Succeeded;
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    /// <summary>
    /// Updates the Castle Siege reward item, guild scores, and minimum participation time.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <param name="rewardItemGroup">The reward item group, or <see langword="null"/> for no item reward.</param>
    /// <param name="rewardItemNumber">The reward item number, or <see langword="null"/> for no item reward.</param>
    /// <param name="guildScoreCastleSiege">The guild score awarded to the winning guild.</param>
    /// <param name="guildScoreCastleSiegeMembers">The guild score awarded to winning alliance member guilds.</param>
    /// <param name="participantRewardMinSeconds">The minimum participation time in seconds for the item reward.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> SetRewardsAsync(
        IGameContext gameContext,
        byte? rewardItemGroup,
        short? rewardItemNumber,
        int guildScoreCastleSiege,
        int guildScoreCastleSiegeMembers,
        int participantRewardMinSeconds)
    {
        if (guildScoreCastleSiege < 0
            || guildScoreCastleSiegeMembers < 0
            || participantRewardMinSeconds < 0)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.RewardOutOfRange);
        }

        if (rewardItemGroup.HasValue != rewardItemNumber.HasValue)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.RewardItemNotFound);
        }

        var context = this._plugIn.GetContext(gameContext);
        if (context is null)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            ItemDefinition? rewardDefinition = null;
            if (rewardItemGroup is { } group && rewardItemNumber is { } number)
            {
                rewardDefinition = context.GameContext.Configuration.Items
                    .FirstOrDefault(item => item.Group == group && item.Number == number);
                if (rewardDefinition is not { IsActive: true })
                {
                    return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.RewardItemNotFound);
                }
            }

            using var persistence = context.GameContext.PersistenceContextProvider.CreateNewTypedContext(
                typeof(CastleSiegeConfiguration),
                false,
                context.GameContext.Configuration);
            var persistentConfig = context.Configuration is IIdentifiable identifiableConfig
                ? await persistence.GetByIdAsync<CastleSiegeConfiguration>(identifiableConfig.Id).ConfigureAwait(false)
                : (await persistence.GetAsync<CastleSiegeConfiguration>().ConfigureAwait(false)).FirstOrDefault();
            if (persistentConfig is null)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            ItemDefinition? persistentItem = null;
            if (rewardDefinition is not null)
            {
                persistentItem = rewardDefinition is IIdentifiable identifiableItem
                    ? await persistence.GetByIdAsync<ItemDefinition>(identifiableItem.Id).ConfigureAwait(false)
                    : (await persistence.GetAsync<ItemDefinition>().ConfigureAwait(false))
                        .FirstOrDefault(item => item.Group == rewardDefinition.Group && item.Number == rewardDefinition.Number);
                if (persistentItem is null)
                {
                    return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.RewardItemNotFound);
                }
            }

            var previousItem = persistentConfig.RewardItemDefinition;
            var previousWinnerScore = persistentConfig.GuildScoreCastleSiege;
            var previousMembersScore = persistentConfig.GuildScoreCastleSiegeMembers;
            var previousMinSeconds = persistentConfig.ParticipantRewardMinSeconds;

            persistentConfig.RewardItemDefinition = persistentItem;
            persistentConfig.GuildScoreCastleSiege = guildScoreCastleSiege;
            persistentConfig.GuildScoreCastleSiegeMembers = guildScoreCastleSiegeMembers;
            persistentConfig.ParticipantRewardMinSeconds = participantRewardMinSeconds;
            if (!await persistence.SaveChangesAsync().ConfigureAwait(false))
            {
                persistentConfig.RewardItemDefinition = previousItem;
                persistentConfig.GuildScoreCastleSiege = previousWinnerScore;
                persistentConfig.GuildScoreCastleSiegeMembers = previousMembersScore;
                persistentConfig.ParticipantRewardMinSeconds = previousMinSeconds;
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.SaveFailed);
            }

            context.Configuration.RewardItemDefinition = rewardDefinition;
            context.Configuration.GuildScoreCastleSiege = guildScoreCastleSiege;
            context.Configuration.GuildScoreCastleSiegeMembers = guildScoreCastleSiegeMembers;
            context.Configuration.ParticipantRewardMinSeconds = participantRewardMinSeconds;
            return CastleSiegeAdministrationResult.Succeeded;
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    /// <summary>
    /// Switches the Lord's Mix on or off and sets its limit.
    /// </summary>
    /// <param name="gameContext">The game context which hosts the Castle Siege event.</param>
    /// <param name="isEnabled">Whether the guild master of the castle owner guild can use the mix.</param>
    /// <param name="limit">The successful mixes per period; 0 is no limit.</param>
    /// <param name="period">The period of the limit.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> SetLordsMixAsync(IGameContext gameContext, bool isEnabled, int limit, LordsMixLimitPeriod period)
    {
        if (limit < 0 || !Enum.IsDefined(period))
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.LordsMixOutOfRange);
        }

        if (this._plugIn.GetContext(gameContext) is not { } context)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!context.IsInitialized)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            using var persistence = context.GameContext.PersistenceContextProvider.CreateNewTypedContext(
                typeof(CastleSiegeConfiguration),
                false,
                context.GameContext.Configuration);
            var saved = context.Configuration is IIdentifiable identifiable
                ? await persistence.GetByIdAsync<CastleSiegeConfiguration>(identifiable.Id).ConfigureAwait(false)
                : (await persistence.GetAsync<CastleSiegeConfiguration>().ConfigureAwait(false)).FirstOrDefault();
            if (saved is null)
            {
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
            }

            var previous = (saved.LordsMixEnabled, saved.LordsMixLimit, saved.LordsMixLimitPeriod);
            (saved.LordsMixEnabled, saved.LordsMixLimit, saved.LordsMixLimitPeriod) = (isEnabled, limit, period);
            if (!await persistence.SaveChangesAsync().ConfigureAwait(false))
            {
                (saved.LordsMixEnabled, saved.LordsMixLimit, saved.LordsMixLimitPeriod) = previous;
                return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.SaveFailed);
            }

            var running = context.Configuration;
            (running.LordsMixEnabled, running.LordsMixLimit, running.LordsMixLimitPeriod) = (isEnabled, limit, period);
            return CastleSiegeAdministrationResult.Succeeded;
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    private static IReadOnlyList<CastleSiegeNpcAdministrationSnapshot> CreateNpcSnapshots(CastleSiegeContext context)
    {
        var runtimes = context.NpcController.GetRuntimeSnapshot()
            .GroupBy(runtime => (runtime.Definition.MonsterDefinition?.Number, runtime.Definition.InstanceId))
            .ToDictionary(group => group.Key, group => group.First());
        return context.Configuration.NpcDefinitions
            .OrderBy(definition => definition.MonsterDefinition?.Number)
            .ThenBy(definition => definition.InstanceId)
            .Select(definition => CreateNpcSnapshot(context, definition, runtimes.GetValueOrDefault((definition.MonsterDefinition?.Number, definition.InstanceId))))
            .ToList();
    }

    private static CastleSiegeNpcAdministrationSnapshot CreateNpcSnapshot(
        CastleSiegeContext context,
        CastleSiegeNpcDefinition definition,
        CastleSiegeNpcRuntime? runtime)
    {
        var state = runtime?.PersistedState;
        var attackable = runtime?.SpawnedInstance as CastleSiegeAttackableNpc;
        return new CastleSiegeNpcAdministrationSnapshot(
            definition.MonsterDefinition?.Number ?? 0,
            definition.InstanceId,
            state?.DefenseLevel ?? 0,
            state?.RegenLevel ?? 0,
            state?.LifeLevel ?? 0,
            attackable?.Health ?? state?.CurrentHp ?? 0,
            attackable?.MaximumHealth ?? (runtime is null ? 0 : context.NpcController.GetMaximumHealth(runtime)),
            runtime?.IsAlive ?? false,
            definition.IsPersistedToDatabase);
    }

    private static async ValueTask<CastleSiegeAdministrationSnapshot> ResolveGuildNamesAsync(
        CastleSiegeContext context,
        CastleSiegeAdministrationSnapshot snapshot)
    {
        if (context.GameContext is not IGameServerContext gameServerContext)
        {
            return snapshot;
        }

        var guildIds = snapshot.Registrations
            .Select(registration => registration.GuildId)
            .ToHashSet();
        if (snapshot.OwnerGuildId is { } resolvedOwnerGuildId)
        {
            guildIds.Add(resolvedOwnerGuildId);
        }

        var guildNames = await gameServerContext.GuildServer
            .GetPersistentGuildNamesAsync(guildIds)
            .ConfigureAwait(false);
        return snapshot with
        {
            OwnerGuildName = snapshot.OwnerGuildId is { } ownerGuildId
                ? guildNames.GetValueOrDefault(ownerGuildId)
                : null,
            Registrations = snapshot.Registrations
                .Select(registration => guildNames.TryGetValue(registration.GuildId, out var guildName)
                    ? registration with { GuildName = guildName, IsGuildDeleted = false }
                    : registration with { IsGuildDeleted = true })
                .ToList(),
        };
    }
}
