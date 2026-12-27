// <copyright file="GiftBoxNoticePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Notifies players ~4s after entering and every 30s afterward when uncollected gift box letters arrive.</summary>
[Guid("6b0e1d0c-3c5b-4f0f-9d55-0b1c6e2c29a7")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GiftBoxNoticePlugIn_Name), Description = nameof(PlugInResources.GiftBoxNoticePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GiftBoxNoticePlugIn : IPlayerStateChangedPlugIn, IPeriodicTaskPlugIn
{
    private const string SectionKey = "giftBox";
    private readonly ConditionalWeakTable<Player, SessionNoticeState> _sessions = [];
    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextPollUtc = [];

    /// <summary>Gets or sets the persistent state file key.</summary>
    public string? FileName { get; set; } = "hnmo-state.json";

    /// <summary>Gets or sets the persistent state store.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld)
        {
            var state = this._sessions.GetOrCreateValue(player);
            state.EnteredAtUtc = player.GameContext.Clock.UtcNow;
            state.InitialNotified = false;
        }
        else if (currentState == PlayerState.Disconnected || currentState == PlayerState.CharacterSelection)
        {
            this._sessions.Remove(player);
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var now = gameContext.Clock.UtcNow;
        var poll = this._nextPollUtc.GetValue(gameContext, _ => new(now.AddSeconds(30)));
        var duePeriodicPoll = now >= poll.Value;
        if (duePeriodicPoll)
        {
            poll.Value = now.AddSeconds(30);
        }

        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.Account is not { IsBot: false, IsTemplate: false, LoginName.Length: > 0 } account
                || player.SelectedCharacter is null
                || player.PlayerState.CurrentState != PlayerState.EnteredWorld
                || player.IsTemplatePlayer)
            {
                continue;
            }

            if (!this._sessions.TryGetValue(player, out var session))
            {
                session = this._sessions.GetOrCreateValue(player);
                session.EnteredAtUtc = now;
            }

            var initialDue = !session.InitialNotified && (now - session.EnteredAtUtc).TotalSeconds >= 4.0;
            if (!session.InitialNotified && !initialDue)
            {
                continue;
            }

            if (!initialDue && !duePeriodicPoll)
            {
                continue;
            }

            var letters = this.GetAccountLetters(account.LoginName, now);
            var uncollected = letters.Where(l => !l.Collected && !l.Expired).ToList();

            if (initialDue)
            {
                session.InitialNotified = true;
                if (uncollected.Count > 0)
                {
                    foreach (var l in uncollected)
                    {
                        session.SeenLetterIds.Add(l.Id);
                    }

                    await this.NotifyPlayerAsync(player, letters, uncollected.Count).ConfigureAwait(false);
                }

                continue;
            }

            var newlyArrived = uncollected.Where(l => session.SeenLetterIds.Add(l.Id)).ToList();
            if (newlyArrived.Count > 0)
            {
                await this.NotifyPlayerAsync(player, letters, uncollected.Count).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <summary>Adds a gift letter for testing or gift-box delivery.</summary>
    /// <param name="letter">The letter entry.</param>
    public void AddLetter(GiftBoxLetterRecord letter)
    {
        this.StateStore.Update<GiftBoxStoreState>(this.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.Letters.Add(letter);
            return next;
        });
    }

    private List<GiftBoxLetterViewRecord> GetAccountLetters(string accountName, DateTime now)
    {
        var store = this.StateStore.Read<GiftBoxStoreState>(this.FileName, SectionKey) ?? new();
        return store.Letters
            .Where(l => string.Equals(l.AccountKey, accountName, StringComparison.OrdinalIgnoreCase))
            .Select(l => new GiftBoxLetterViewRecord(
                l.Id,
                l.Title,
                l.Message,
                l.SentAtUtc,
                l.ExpiresAtUtc,
                l.Collected,
                l.ExpiresAtUtc is { } exp && exp < now,
                l.CollectedBy,
                l.Coins,
                l.Zen,
                l.CoinType,
                l.Pieces))
            .ToList();
    }

    private async ValueTask NotifyPlayerAsync(Player player, IReadOnlyList<GiftBoxLetterViewRecord> letters, int waitingCount)
    {
        player.ShowMessage(() => player.GetText(
            $"You have {waitingCount} gift letter(s) waiting in your Gift Box.",
            $"Bạn có {waitingCount} thư quà đang chờ trong Hộp Quà."));

        var json = JsonSerializer.Serialize(new
        {
            accountKey = player.Account?.LoginName ?? string.Empty,
            offset = 0,
            hasMore = false,
            letters = letters.Select(l => new
            {
                id = l.Id,
                title = l.Title,
                sentAtUtc = l.SentAtUtc.ToString("O", CultureInfo.InvariantCulture),
                expiresAtUtc = l.ExpiresAtUtc?.ToString("O", CultureInfo.InvariantCulture),
                collected = l.Collected,
                expired = l.Expired,
                pieces = l.Pieces,
                coins = l.Coins,
                zen = l.Zen,
                coinType = l.CoinType,
            }),
            detail = (object?)null,
            characters = player.Account?.Characters.Select(c => new { id = c.Id.ToString("D"), name = c.Name }) ?? [],
            status = (string?)null,
        });

        await player.InvokeViewPlugInAsync<IHnmoGiftBoxViewPlugIn>(x => x.ShowGiftBoxAsync(0, json)).ConfigureAwait(false);
    }

    /// <summary>Stored gift letter record.</summary>
    public sealed class GiftBoxLetterRecord
    {
        /// <summary>Gets or sets the unique letter identifier.</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("D");

        /// <summary>Gets or sets the recipient account login key.</summary>
        public string AccountKey { get; set; } = string.Empty;

        /// <summary>Gets or sets the letter title.</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>Gets or sets the letter body text.</summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC timestamp when the letter was sent.</summary>
        public DateTime SentAtUtc { get; set; }

        /// <summary>Gets or sets the optional UTC expiration timestamp.</summary>
        public DateTime? ExpiresAtUtc { get; set; }

        /// <summary>Gets or sets a value indicating whether the letter has been collected.</summary>
        public bool Collected { get; set; }

        /// <summary>Gets or sets the character name that collected the letter.</summary>
        public string? CollectedBy { get; set; }

        /// <summary>Gets or sets the reward piece count.</summary>
        public int Pieces { get; set; }

        /// <summary>Gets or sets the reward coin amount.</summary>
        public int Coins { get; set; }

        /// <summary>Gets or sets the reward Zen amount.</summary>
        public int Zen { get; set; }

        /// <summary>Gets or sets the coin type name.</summary>
        public string CoinType { get; set; } = "GoblinPoints";
    }

    private sealed class SessionNoticeState
    {
        public DateTime EnteredAtUtc { get; set; }

        public bool InitialNotified { get; set; }

        public HashSet<string> SeenLetterIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class GiftBoxStoreState
    {
        public List<GiftBoxLetterRecord> Letters { get; set; } = [];
    }

    private sealed record GiftBoxLetterViewRecord(
        string Id,
        string Title,
        string Message,
        DateTime SentAtUtc,
        DateTime? ExpiresAtUtc,
        bool Collected,
        bool Expired,
        string? CollectedBy,
        int Coins,
        int Zen,
        string CoinType,
        int Pieces);
}
