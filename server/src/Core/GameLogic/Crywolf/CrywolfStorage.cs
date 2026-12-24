// <copyright file="CrywolfStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>Stores how it stands around Crywolf, so that all servers know it.</summary>
/// <param name="gameContext">The running game.</param>
internal sealed class CrywolfStorage(IGameContext gameContext)
{
    /// <summary>Reads the data.</summary>
    /// <returns>The data; new ones if there was no fight yet.</returns>
    public async ValueTask<CrywolfData> LoadAsync()
    {
        using var context = this.Open();
        return await FindAsync(context).ConfigureAwait(false) ?? new CrywolfData();
    }

    /// <summary>Changes the data.</summary>
    /// <param name="change">The change.</param>
    /// <returns>The changed data.</returns>
    public async ValueTask<CrywolfData> ChangeAsync(Action<CrywolfData> change)
    {
        using var context = this.Open();
        var result = await FindAsync(context).ConfigureAwait(false) ?? context.CreateNew<CrywolfData>();
        change(result);
        if (!await context.SaveChangesAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("The state of Crywolf couldn't be stored.");
        }

        return result;
    }

    private static async ValueTask<CrywolfData?> FindAsync(IContext context) => (await context.GetAsync<CrywolfData>().ConfigureAwait(false)).FirstOrDefault();

    private IContext Open() => gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(CrywolfData), false, gameContext.Configuration);
}
