// <copyright file="CastleSiegeAdministration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;

/// <summary>What the administration can see and change about the castle siege of a running game.</summary>
/// <remarks>All changes wait until the siege has finished what it does each second.</remarks>
public sealed class CastleSiegeAdministration
{
    /// <summary>Gets the state of the siege and the castle.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The state; <c>null</c> if the siege isn't ready, or if there is none.</returns>
    public async ValueTask<CastleSiegeAdministrationSnapshot?> GetSnapshotAsync(IGameContext gameContext)
        => CastleSiegePlugIn.GetContext(gameContext) is { } siege ? await siege.CreateSnapshotAsync().ConfigureAwait(false) : null;

    /// <summary>Goes to a state within a second. It lasts as long as planned, and then the others follow until the end of the week.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="state">The state.</param>
    /// <returns>The result.</returns>
    public CastleSiegeAdministrationResult ForceState(IGameContext gameContext, CastleSiegeState state)
    {
        if (!Enum.IsDefined(state))
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.InvalidState);
        }

        if (CastleSiegePlugIn.GetContext(gameContext) is not { } siege)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.NotInitialized);
        }

        siege.ForceState(state);
        return CastleSiegeAdministrationResult.Succeeded;
    }

    /// <summary>Gives the castle to a guild. Nobody of it has to be online.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The result.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> SetOwnerAsync(IGameContext gameContext, string? guildName)
    {
        var name = guildName?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.GuildNameRequired);
        }

        if (gameContext is not IGameServerContext { GuildServer: { } guilds })
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.GameServerContextRequired);
        }

        if (await guilds.GetPersistentGuildIdByNameAsync(name).ConfigureAwait(false) is not { } guildId)
        {
            return CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.GuildNotFound);
        }

        return await ChangeAsync(gameContext, x => x.SetOwnerAsync(guildId, name)).ConfigureAwait(false);
    }

    /// <summary>Forgets all guilds which take part, and begins the week with its first state.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The result.</returns>
    public ValueTask<CastleSiegeAdministrationResult> ResetCycleAsync(IGameContext gameContext) => ChangeAsync(gameContext, x => x.ResetAsync());

    /// <summary>Changes the taxes.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="chaosTax">The tax at the chaos machine, in percent.</param>
    /// <param name="storeTax">The tax of merchants, in percent.</param>
    /// <param name="huntTax">The price for the hunting zone.</param>
    /// <returns>The result.</returns>
    public async ValueTask<CastleSiegeAdministrationResult> SetTaxesAsync(IGameContext gameContext, int chaosTax, int storeTax, int huntTax)
        => chaosTax is < 0 or > CastleSiegeRules.MaximumTaxPercent || storeTax is < 0 or > CastleSiegeRules.MaximumTaxPercent || huntTax is < 0 or > CastleSiegeRules.MaximumHuntZonePrice
            ? CastleSiegeAdministrationResult.Failed(CastleSiegeAdministrationError.TaxOutOfRange)
            : await ChangeAsync(gameContext, x => x.SetTaxesAsync((byte)chaosTax, (byte)storeTax, huntTax)).ConfigureAwait(false);

    /// <summary>Takes everything out of the treasury. Nobody gets it.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The result.</returns>
    public ValueTask<CastleSiegeAdministrationResult> ClearTributeAsync(IGameContext gameContext) => ChangeAsync(gameContext, x => x.ClearTributeAsync());

    /// <summary>Removes the registration of a guild together with its marks.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="guildId">The guild.</param>
    /// <returns>The result.</returns>
    public ValueTask<CastleSiegeAdministrationResult> RemoveRegistrationAsync(IGameContext gameContext, Guid guildId) => ChangeAsync(gameContext, x => x.RemoveRegistrationAsync(guildId));

    private static async ValueTask<CastleSiegeAdministrationResult> ChangeAsync(IGameContext gameContext, Func<CastleSiegeContext, ValueTask<CastleSiegeAdministrationError>> change)
        => new(CastleSiegePlugIn.GetContext(gameContext) is { } siege ? await change(siege).ConfigureAwait(false) : CastleSiegeAdministrationError.NotInitialized);
}
