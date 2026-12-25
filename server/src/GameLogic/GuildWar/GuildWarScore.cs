// <copyright file="GuildWarScore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GuildWar;

using System.ComponentModel;
using System.Runtime.CompilerServices;

/// <summary>
/// The score of a guild war.
/// </summary>
/// <seealso cref="System.ComponentModel.INotifyPropertyChanged" />
public class GuildWarScore : INotifyPropertyChanged
{
    private readonly object _syncRoot = new();

    private uint _firstGuildScore;

    private uint _secondGuildScore;

    private bool _isCancelled;

    /// <summary>
    /// Occurs when a property value changes.
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Gets the name of the first guild.
    /// </summary>
    public string FirstGuildName { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name of the second guild.
    /// </summary>
    public string SecondGuildName { get; init; } = string.Empty;

    /// <summary>
    /// Gets the score of the first guild.
    /// </summary>
    public byte FirstGuildScore => (byte)Math.Min(byte.MaxValue, this._firstGuildScore);

    /// <summary>
    /// Gets the score of the second guild.
    /// </summary>
    public byte SecondGuildScore => (byte)Math.Min(byte.MaxValue, this._secondGuildScore);

    /// <summary>
    /// Gets a value indicating whether the guild war has ended.
    /// </summary>
    public bool HasEnded => this._isCancelled || this._firstGuildScore >= this.MaximumScore || this._secondGuildScore >= this.MaximumScore;

    /// <summary>
    /// Gets the maximum score.
    /// </summary>
    public byte MaximumScore { get; init; }

    /// <summary>
    /// Gets the winners of the guild war. It's <c>null</c> when the war ended without winners, see <see cref="Cancel"/>.
    /// </summary>
    public GuildWarTeam? Winners { get; private set; }

    /// <summary>
    /// Increases the score of the first guild.
    /// </summary>
    /// <param name="value">The value.</param>
    public void IncreaseFirstGuildScore(byte value = 1)
    {
        this.IncreaseScore(GuildWarTeam.First, value);
    }

    /// <summary>
    /// Increases the score of the second guild.
    /// </summary>
    /// <param name="value">The value.</param>
    public void IncreaseSecondGuildScore(byte value = 1)
    {
        this.IncreaseScore(GuildWarTeam.Second, value);
    }

    /// <summary>
    /// Ends the war without winners, e.g. because nobody of both guilds is left on the battle field.
    /// </summary>
    public void Cancel()
    {
        lock (this._syncRoot)
        {
            if (this.HasEnded)
            {
                return;
            }

            this._isCancelled = true;
        }

        this.RaiseEnded();
    }

    private void IncreaseScore(GuildWarTeam team, byte value)
    {
        bool hasEnded;

        // Two kills can come at the same time: only one of them may end the war and set its winners.
        lock (this._syncRoot)
        {
            if (this.HasEnded)
            {
                return;
            }

            if (team == GuildWarTeam.First)
            {
                this._firstGuildScore += value;
            }
            else
            {
                this._secondGuildScore += value;
            }

            hasEnded = this.HasEnded;
            if (hasEnded)
            {
                this.Winners = team;
            }
        }

        this.RaisePropertyChanged(team == GuildWarTeam.First ? nameof(this.FirstGuildScore) : nameof(this.SecondGuildScore));
        if (hasEnded)
        {
            this.RaiseEnded();
        }
    }

    private void RaiseEnded()
    {
        this.RaisePropertyChanged(nameof(this.HasEnded));
        this.PropertyChanged = null;
    }

    private void RaisePropertyChanged([CallerMemberName] string propertyName = "")
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}