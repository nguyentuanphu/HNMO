// <copyright file="Player.Server.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Tells the server that the player came into the game, and that it left.</summary>
public partial class Player
{
    /// <summary>How much the server knows about a character.</summary>
    private enum ServerKnowledge
    {
        /// <summary>It knows nothing.</summary>
        None,

        /// <summary>It's just told that the character came.</summary>
        IsTold,

        /// <summary>It knows that the character is there.</summary>
        Knows,
    }

    /// <remarks>If the player leaves meanwhile, it's told after that, so that nobody stays online who isn't there.</remarks>
    private async ValueTask TellServerAboutEntryAsync(Loaded loaded)
    {
        if (this.GameContext is not GameContext context)
        {
            return;
        }

        lock (this._lock)
        {
            if (loaded.IsLeaving)
            {
                return;
            }

            loaded.Server = ServerKnowledge.IsTold;
        }

        uint? guildOfLeaving;
        try
        {
            await context.OnPlayerEnteredGameAsync(this, loaded.Character).ConfigureAwait(false);
        }
        finally
        {
            lock (this._lock)
            {
                loaded.Server = ServerKnowledge.Knows;
                guildOfLeaving = loaded.GuildOfLeaving;
            }
        }

        if (guildOfLeaving is { } guildId)
        {
            await context.OnPlayerLeftGameAsync(this, loaded.Character, guildId).ConfigureAwait(false);
        }
    }

    private ValueTask TellServerAboutLeavingAsync(Loaded loaded, uint guildId)
    {
        lock (this._lock)
        {
            if (loaded.Server != ServerKnowledge.Knows)
            {
                loaded.GuildOfLeaving = guildId;
                return default;
            }
        }

        return this.GameContext is GameContext context ? context.OnPlayerLeftGameAsync(this, loaded.Character, guildId) : default;
    }
}
