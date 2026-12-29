// <copyright file="ExtraEventPrizesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ExtraEventPrizes;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Awards optional host-configured extra prizes for Blood Castle, Devil Square, Chaos Castle, Kanturu, Crywolf, invasions, and Castle Siege.</summary>
[Guid("B2500002-4E12-4F55-9A11-000000000010")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ExtraEventPrizesPlugIn_Name), Description = nameof(PlugInResources.ExtraEventPrizesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ExtraEventPrizesPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ExtraEventPrizesConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public ExtraEventPrizesConfiguration? Configuration { get; set; }

    /// <summary>Finds the active <see cref="ExtraEventPrizesPlugIn"/> on <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The enabled plug-in, or <c>null</c> if disabled.</returns>
    public static ExtraEventPrizesPlugIn? Find(IGameContext context)
    {
        var plugIn = new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<ExtraEventPrizesPlugIn>();
        return plugIn?.Configuration is { Enabled: true } ? plugIn : null;
    }

    /// <summary>Awards the configured extra prize for <paramref name="kind"/> to <paramref name="player"/> when enabled and non-empty.</summary>
    /// <param name="player">The recipient player.</param>
    /// <param name="kind">The event category.</param>
    /// <param name="grantReference">Unique idempotent grant reference for coin grants.</param>
    /// <returns><c>true</c> if a prize was awarded; <c>false</c> if disabled, empty, or rejected.</returns>
    public static async ValueTask<bool> TryAwardAsync(Player player, ExtraEventPrizeKind kind, string grantReference)
    {
        ArgumentNullException.ThrowIfNull(player);
        var prize = Find(player.GameContext)?.Configuration?.GetPrize(kind);
        if (prize is null)
        {
            return false;
        }

        return await HnmoRewardHelper.TryGrantRewardsAsync(
            player,
            prize.Zen,
            prize.Coins,
            prize.CoinType,
            prize.Items,
            grantReference,
            $"Extra event prize: {kind}").ConfigureAwait(false);
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ExtraEventPrizesConfiguration();
}
