// <copyright file="ExtraEventPrizesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ExtraEventPrizes;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Properties;
using HNMO.Persistence;

/// <summary>Awards optional host-configured extra prizes for Blood Castle, Devil Square, Chaos Castle, Kanturu, Crywolf, invasions, and Castle Siege.</summary>
[Guid("B2500002-4E12-4F55-9A11-000000000010")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ExtraEventPrizesPlugIn_Name), Description = nameof(PlugInResources.ExtraEventPrizesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ExtraEventPrizesPlugIn :
    IFeaturePlugIn,
    IMiniGameEndedPlugIn,
    ICastleSiegeStateChangedPlugIn,
    ISupportCustomConfiguration<ExtraEventPrizesConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private const string SectionKey = "extraEventPrizes";
    private static readonly ConditionalWeakTable<IGameContext, AwardLedger> ContextLedgers = [];

    /// <inheritdoc />
    public ExtraEventPrizesConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets an optional persistent state store for awarded grant references.</summary>
    internal IHnmoStateStore? StateStore { get; set; }

    /// <summary>Gets or sets the optional state file name used with <see cref="StateStore"/>.</summary>
    internal string? StateFileName { get; set; }

    /// <summary>Finds the active <see cref="ExtraEventPrizesPlugIn"/> on <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The enabled plug-in, or <c>null</c> if disabled.</returns>
    public static ExtraEventPrizesPlugIn? Find(IGameContext context)
    {
        var plugIn = new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<ExtraEventPrizesPlugIn>();
        return plugIn?.Configuration is { Enabled: true } ? plugIn : null;
    }

    /// <summary>Awards the configured extra prize for <paramref name="kind"/> to <paramref name="player"/> when enabled, non-empty, and not yet granted for <paramref name="grantReference"/>.</summary>
    /// <param name="player">The recipient player.</param>
    /// <param name="kind">The event category.</param>
    /// <param name="grantReference">Unique idempotent grant reference.</param>
    /// <returns><c>true</c> if a prize was awarded; <c>false</c> if disabled, empty, already granted, or rejected.</returns>
    public static async ValueTask<bool> TryAwardAsync(Player player, ExtraEventPrizeKind kind, string grantReference)
    {
        ArgumentNullException.ThrowIfNull(player);
        var plugIn = Find(player.GameContext);
        var prize = plugIn?.Configuration?.GetPrize(kind);
        if (plugIn is null || prize is null || string.IsNullOrWhiteSpace(grantReference))
        {
            return false;
        }

        var normalizedRef = grantReference.Trim();
        var ledger = ContextLedgers.GetValue(player.GameContext, _ => new AwardLedger());
        if (!ledger.TryReserve(normalizedRef, plugIn.StateStore, plugIn.StateFileName))
        {
            return false;
        }

        var awarded = false;
        try
        {
            awarded = await HnmoRewardHelper.TryGrantRewardsAsync(
                player,
                prize.Zen,
                prize.Coins,
                prize.CoinType,
                prize.Items,
                normalizedRef,
                $"Extra event prize: {kind}").ConfigureAwait(false);
        }
        finally
        {
            if (awarded)
            {
                ledger.Commit(normalizedRef, plugIn.StateStore, plugIn.StateFileName);
            }
            else
            {
                ledger.Release(normalizedRef);
            }
        }

        return awarded;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ExtraEventPrizesConfiguration();

    /// <inheritdoc />
    public async ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        ArgumentNullException.ThrowIfNull(miniGame);
        ArgumentNullException.ThrowIfNull(finishers);

        if (this.Configuration is not { Enabled: true })
        {
            return;
        }

        var (kind, recipients) = miniGame.Definition.Type switch
        {
            MiniGameType.BloodCastle when winner is not null => ((ExtraEventPrizeKind?)ExtraEventPrizeKind.BloodCastle, (IEnumerable<Player>)finishers),
            MiniGameType.DevilSquare => (ExtraEventPrizeKind.DevilSquare, finishers),
            MiniGameType.ChaosCastle when winner is not null => (ExtraEventPrizeKind.ChaosCastle, [winner]),
            MiniGameType.Kanturu when miniGame is KanturuGame { IsWon: true, IsOnlyTower: false } => (ExtraEventPrizeKind.Kanturu, finishers),
            _ => (null, []),
        };

        if (kind is not { } prizeKind || this.Configuration.GetPrize(prizeKind) is null)
        {
            return;
        }

        var instanceKey = GetInstanceKey(miniGame);
        foreach (var player in recipients.Distinct())
        {
            if (player.SelectedCharacter is not { } character)
            {
                continue;
            }

            var grantRef = $"extraprize:{prizeKind}:{instanceKey}:{character.Id:N}";
            await TryAwardAsync(player, prizeKind, grantRef).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask CastleSiegeStateChangedAsync(IGameContext gameContext, CastleSiegeContext context, CastleSiegeState previousState)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(context);

        if (previousState != CastleSiegeState.Start
            || context.State == CastleSiegeState.Start
            || context.OwnerGuildId is not { } ownerId
            || this.Configuration?.GetPrize(ExtraEventPrizeKind.CastleSiege) is null)
        {
            return;
        }

        var battleKey = context.Period.Start.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.GuildStatus is not { } guildStatus
                || player.SelectedCharacter is not { } character
                || !await context.IsOwnerAsync(guildStatus.GuildId).ConfigureAwait(false))
            {
                continue;
            }

            var grantRef = $"extraprize:CastleSiege:{battleKey}:{ownerId:N}:{character.Id:N}";
            await TryAwardAsync(player, ExtraEventPrizeKind.CastleSiege, grantRef).ConfigureAwait(false);
        }
    }

    private static string GetInstanceKey(MiniGameContext miniGame) => miniGame switch
    {
        ScoredMiniGame scored => scored.InstanceId.ToString("N"),
        HostedMiniGame hosted => hosted.RefundInstanceId.ToString("N"),
        _ => miniGame.Definition.GetId().ToString("N"),
    };

    private sealed class AwardLedger
    {
        private readonly Lock _gate = new();
        private readonly HashSet<string> _awarded = new(StringComparer.Ordinal);
        private readonly HashSet<string> _inFlight = new(StringComparer.Ordinal);
        private bool _loaded;

        public bool TryReserve(string grantRef, IHnmoStateStore? store, string? fileName)
        {
            lock (this._gate)
            {
                this.EnsureLoadedLocked(store, fileName);
                if (this._awarded.Contains(grantRef) || !this._inFlight.Add(grantRef))
                {
                    return false;
                }

                return true;
            }
        }

        public void Commit(string grantRef, IHnmoStateStore? store, string? fileName)
        {
            lock (this._gate)
            {
                this._inFlight.Remove(grantRef);
                this._awarded.Add(grantRef);
                if (store is not null)
                {
                    var snapshot = this._awarded.Order(StringComparer.Ordinal).ToList();
                    store.Update<List<string>>(fileName, SectionKey, _ => snapshot);
                }
            }
        }

        public void Release(string grantRef)
        {
            lock (this._gate)
            {
                this._inFlight.Remove(grantRef);
            }
        }

        private void EnsureLoadedLocked(IHnmoStateStore? store, string? fileName)
        {
            if (this._loaded || store is null)
            {
                return;
            }

            this._loaded = true;
            var saved = store.Read<List<string>>(fileName, SectionKey);
            if (saved is null)
            {
                return;
            }

            foreach (var item in saved.Where(s => !string.IsNullOrWhiteSpace(s)))
            {
                this._awarded.Add(item);
            }
        }
    }
}
