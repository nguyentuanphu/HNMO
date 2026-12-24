// <copyright file="CastleSiegeStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>Stores the castle and the registered guilds. Everything is stored at once, so that all servers know it.</summary>
/// <param name="gameContext">The running game.</param>
internal sealed class CastleSiegeStorage(IGameContext gameContext)
{
    /// <summary>Reads the castle.</summary>
    /// <returns>The castle; <c>null</c> if nothing was stored yet.</returns>
    public async ValueTask<CastleSiegeData?> LoadAsync()
    {
        using var context = this.Open<CastleSiegeData>();
        return (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault();
    }

    /// <summary>Changes the castle.</summary>
    /// <param name="change">The change.</param>
    /// <returns>The changed castle.</returns>
    public async ValueTask<CastleSiegeData> ChangeAsync(Func<IContext, CastleSiegeData, ValueTask> change)
    {
        using var context = this.Open<CastleSiegeData>();
        var result = (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault() ?? context.CreateNew<CastleSiegeData>();
        await change(context, result).ConfigureAwait(false);
        await SaveAsync(context).ConfigureAwait(false);
        return result;
    }

    /// <summary>Reads the registered guilds.</summary>
    /// <returns>The guilds, in the order of their registration.</returns>
    public async ValueTask<IReadOnlyList<CastleSiegeGuildRegistration>> LoadRegistrationsAsync()
    {
        using var context = this.Open<CastleSiegeGuildRegistration>();
        return await GetRegistrationsAsync(context).ConfigureAwait(false);
    }

    /// <summary>Changes the registered guilds.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="change">The change.</param>
    /// <returns>The result of the change.</returns>
    public async ValueTask<T> ChangeRegistrationsAsync<T>(Func<IContext, IReadOnlyList<CastleSiegeGuildRegistration>, ValueTask<T>> change)
    {
        using var context = this.Open<CastleSiegeGuildRegistration>();
        var result = await change(context, await GetRegistrationsAsync(context).ConfigureAwait(false)).ConfigureAwait(false);
        await SaveAsync(context).ConfigureAwait(false);
        return result;
    }

    /// <summary>Adds a reward for each of some characters.</summary>
    /// <param name="characters">The characters.</param>
    /// <param name="itemDefinitionId">What they get.</param>
    /// <returns>The task.</returns>
    public async ValueTask AddRewardsAsync(IEnumerable<Guid> characters, Guid itemDefinitionId)
    {
        using var context = this.Open<CastleSiegePendingReward>();
        foreach (var character in characters)
        {
            var reward = context.CreateNew<CastleSiegePendingReward>();
            (reward.CharacterId, reward.ItemDefinitionId) = (character, itemDefinitionId);
        }

        await SaveAsync(context).ConfigureAwait(false);
    }

    private static async ValueTask<IReadOnlyList<CastleSiegeGuildRegistration>> GetRegistrationsAsync(IContext context)
        => [.. (await context.GetAsync<CastleSiegeGuildRegistration>().ConfigureAwait(false)).OrderBy(x => x.RegistrationOrder)];

    private static async ValueTask SaveAsync(IContext context)
    {
        if (!await context.SaveChangesAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("The state of the castle siege couldn't be stored.");
        }
    }

    private IContext Open<T>() => gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(T), false, gameContext.Configuration);
}
