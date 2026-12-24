// <copyright file="CastleSiegeContext.Announcements.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <content>What all players are told about the timetable.</content>
public partial class CastleSiegeContext
{
    private static readonly int[] AnnouncedMinutes = [1, 2, 3, 4, 5, 30];
    private CastleSiegePeriod _announcedPeriod;
    private DateTime _nextAnnouncement;
    private TimeSpan _announcedRemainder;

    private TimeSpan Remainder => this.Period.End - this.LocalNow;

    private TimeSpan? AnnouncementInterval => this.State switch
    {
        CastleSiegeState.RegisterGuild or CastleSiegeState.RegisterMark or CastleSiegeState.Start => TimeSpan.FromMinutes(30),
        CastleSiegeState.Idle3 or CastleSiegeState.Notify => TimeSpan.FromMinutes(120),
        _ => null,
    };

    /// <summary>Tells the players about a new state.</summary>
    private async ValueTask AnnounceStateAsync()
    {
        this.BeginAnnouncements();
        this._announcedRemainder = TimeSpan.MaxValue;

        // After a break, nobody is told about a state which is already over.
        if (this.State is CastleSiegeState.RegisterGuild or CastleSiegeState.RegisterMark or CastleSiegeState.Notify && this.Remainder > TimeSpan.Zero)
        {
            await this.TellAllAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Tells the players about the present state, if it's time for it.</summary>
    private async ValueTask AnnounceAsync()
    {
        if (this._announcedPeriod != this.Period)
        {
            this.BeginAnnouncements();
        }

        var (previous, remainder, now) = (this._announcedRemainder, this.Remainder, this._gameContext.Clock.UtcNow);
        this._announcedRemainder = remainder;
        if (this.State == CastleSiegeState.Ready)
        {
            if (AnnouncedMinutes.Select(x => TimeSpan.FromMinutes(x)).Any(x => remainder <= x && previous > x))
            {
                await this.TellAllAsync().ConfigureAwait(false);
            }
        }
        else if (this.AnnouncementInterval is { } interval && now >= this._nextAnnouncement)
        {
            this._nextAnnouncement = now + interval;
            await this.TellAllAsync().ConfigureAwait(false);
        }
    }

    private void BeginAnnouncements()
        => (this._announcedPeriod, this._announcedRemainder, this._nextAnnouncement) = (this.Period, this.Remainder, this._gameContext.Clock.UtcNow + (this.AnnouncementInterval ?? TimeSpan.Zero));

    private async ValueTask TellAllAsync()
    {
        var minutes = Math.Max(0, (int)Math.Ceiling(this.Remainder.TotalMinutes));
        var text = this.State switch
        {
            CastleSiegeState.RegisterGuild => PlayerMessage.CastleSiegeGuildRegistrationOpen,
            CastleSiegeState.RegisterMark => PlayerMessage.CastleSiegeMarkRegistrationOpen,
            CastleSiegeState.Ready => string.Format(PlayerMessage.Culture, PlayerMessage.CastleSiegeBeginsSoon, minutes),
            CastleSiegeState.Start => string.Format(PlayerMessage.Culture, PlayerMessage.CastleSiegeIsRunning, minutes),
            _ => string.Format(PlayerMessage.Culture, PlayerMessage.CastleSiegeBeginsAt, this.GetBattleStart(this.LocalNow)),
        };
        foreach (var player in await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            player.Show<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.GoldenCenter));
        }
    }
}
