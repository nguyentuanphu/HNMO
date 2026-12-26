// <copyright file="GiftBoxNoticePlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GiftBox;

using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Tells players about gifts in their gift box: how many are waiting when they enter the game,
/// and each new one while they are playing.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GiftBoxNoticePlugIn_Name), Description = nameof(PlugInResources.GiftBoxNoticePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6B0E1D0C-3C5B-4F0F-9D55-0B1C6E2C29A7")]
public sealed class GiftBoxNoticePlugIn : IPlayerStateChangedPlugIn, IPeriodicTaskPlugIn
{
    private const int CheckedLetters = 20;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    private readonly ConditionalWeakTable<IGameContext, SendState> _states = new();
    private readonly IHnmoPlayerStateRowBackend? _backend;
    private readonly TimeProvider _clock;

    /// <summary>Initializes a new instance of the <see cref="GiftBoxNoticePlugIn"/> class.</summary>
    public GiftBoxNoticePlugIn()
        : this(null, TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GiftBoxNoticePlugIn"/> class with explicit test dependencies.</summary>
    /// <param name="backend">Player-state row backend.</param>
    /// <param name="clock">Authoritative clock.</param>
    internal GiftBoxNoticePlugIn(IHnmoPlayerStateRowBackend? backend, TimeProvider clock)
    {
        this._backend = backend;
        this._clock = clock;
    }

    /// <summary>
    /// Gets or sets the time between entering the game and the message, so that the client shows it.
    /// </summary>
    internal TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(4);

    private IHnmoPlayerStateRowBackend Rows => this._backend
        ?? HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName));

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState != PlayerState.CharacterSelection
            || currentState != PlayerState.EnteredWorld
            || !IsReceiver(player))
        {
            return ValueTask.CompletedTask;
        }

        _ = DetachedTask.Run(async () =>
        {
            try
            {
                await Task.Delay(this.Delay).ConfigureAwait(false);
                await this.TellWaitingGiftsAsync(player).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogWarning(ex, "Couldn't tell a player about the waiting gifts.");
            }
        });
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var state = this._states.GetOrCreateValue(gameContext);
        var now = this._clock.GetUtcNow().UtcDateTime;
        if (now < state.NextCheckUtc)
        {
            return;
        }

        state.NextCheckUtc = now + CheckInterval;
        var dispatch = new GiftBoxDispatch(this.Rows);
        dispatch.NoteCoins(CashShopFeaturePlugIn.GivesNewCoins, now);
        var sends = dispatch.ReadLatestSendIds(CheckedLetters);
        if (state.KnownSends is not { } known)
        {
            // Older gifts are part of the message at entering the game.
            state.KnownSends = [.. sends];
            return;
        }

        state.KnownSends = [.. sends];
        foreach (var sendId in sends.Where(id => !known.Contains(id)))
        {
            var receivers = dispatch.ReadFrozenAudience(sendId)?.ToHashSet() ?? [];
            await gameContext.ForEachPlayerAsync(player => this.TellNewGiftAsync(player, dispatch, sendId, receivers, now)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // The check runs by itself every half a minute.
    }

    /// <summary>
    /// Tells the player how many gifts are waiting.
    /// </summary>
    /// <param name="player">The player.</param>
    internal async ValueTask TellWaitingGiftsAsync(Player player)
    {
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld || !IsReceiver(player))
        {
            return;
        }

        var account = player.Account!;
        var now = this._clock.GetUtcNow().UtcDateTime;
        var letters = new GiftBoxDispatch(this.Rows).ReadPage(account.GetId(), 0, CheckedLetters)
            .Where(letter => !letter.IsExpired(now) && IsForCharacter(player, letter))
            .ToList();
        if (letters.Count == 0)
        {
            return;
        }

        // An own context: the one of the player is used by the game at the same time.
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var waiting = 0;
        foreach (var letter in letters)
        {
            if (await GiftBoxStateWriter.ReadProofAsync(context, account, letter.Id).ConfigureAwait(false) is null)
            {
                waiting++;
            }
        }

        if (waiting > 0)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GiftBoxGiftsWaiting), waiting).ConfigureAwait(false);
        }
    }

    private static bool IsReceiver(Player player) => !player.IsTemplatePlayer
        && player.Account is { IsBot: false } account && account.GetId() != Guid.Empty;

    private static bool IsForCharacter(Player player, GiftBoxLetter letter) => letter.TargetCharacterId is not { } target
        || player.SelectedCharacter?.GetId() == target;

    private async Task TellNewGiftAsync(Player player, GiftBoxDispatch dispatch, Guid sendId, HashSet<Guid> receivers, DateTime now)
    {
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld
            || player.Account is not { } account
            || !IsReceiver(player)
            || !receivers.Contains(account.GetId())
            || dispatch.ReadLetter(account.GetId(), sendId) is not { } letter
            || letter.IsExpired(now)
            || !IsForCharacter(player, letter))
        {
            return;
        }

        var title = player.Culture.TwoLetterISOLanguageName == "vi" ? letter.TitleVi : letter.TitleEn;
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GiftBoxNewGift), title).ConfigureAwait(false);
    }

    private sealed class SendState
    {
        public DateTime NextCheckUtc { get; set; }

        public HashSet<Guid>? KnownSends { get; set; }
    }
}
