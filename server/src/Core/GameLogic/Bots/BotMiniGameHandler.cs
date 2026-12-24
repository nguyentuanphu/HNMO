// <copyright file="BotMiniGameHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>Lets bots take part in Blood Castle, Devil Square and Chaos Castle when these are open.</summary>
/// <remarks>
/// It does nothing as long as <see cref="Limits.IMiniGameRules.AreBotsAllowed"/> is off.
/// Unconfirmed: a bot takes the highest level which it can enter. For Chaos Castle there is no NPC, so it goes there from where it is.
/// </remarks>
public sealed class BotMiniGameHandler : IBotErrand
{
    private static readonly MiniGameType[] Types = [MiniGameType.BloodCastle, MiniGameType.DevilSquare, MiniGameType.ChaosCastle];
    private static readonly TalkNpcAction Talk = new();
    private static readonly CloseNpcDialogAction Close = new();
    private static readonly EnterMiniGameAction Enter = new();

    private Entry? _entry;

    /// <summary>Gets a value indicating whether there is something to enter without an NPC.</summary>
    public bool CanEnterAtOnce => this._entry?.Definition.Type == MiniGameType.ChaosCastle;

    /// <summary>Looks for a game which is open for a bot.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The task.</returns>
    public async ValueTask LookAsync(BotPlayer bot)
    {
        this._entry = null;
        if (!bot.GameContext.MiniGameRules.AreBotsAllowed || bot is not { CurrentMiniGame: null, SelectedCharacter: { CharacterClass: { } characterClass } character })
        {
            return;
        }

        foreach (var definition in bot.GameContext.Configuration.MiniGameDefinitions
                     .Where(x => Types.Contains(x.Type) && x.IsAvailable(bot.GameContext) && x.IsInLevelRange(bot))
                     .OrderByDescending(x => x.GameLevel)
                     .ThenBy(x => Array.IndexOf(Types, x.Type))
                     .ToList())
        {
            if ((definition.RequiresMasterClass && !characterClass.IsMasterClass)
                || (!definition.ArePlayerKillersAllowedToEnter && character.State >= HeroState.PlayerKillWarning)
                || Math.Max(0, definition.EntranceFee) > bot.Money)
            {
                continue;
            }

            var ticket = FindTicket(bot, definition);
            if ((ticket is not null || definition.TicketItem is null)
                && await EnterMiniGameAction.IsOpenAsync(bot.GameContext, definition, bot.GameContext.MiniGames.TryGetRunningMiniGame(definition, bot)).ConfigureAwait(false))
            {
                this._entry = new(definition, ticket?.ItemSlot ?? byte.MaxValue);
                return;
            }
        }
    }

    /// <summary>Enters the game which was found.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The task.</returns>
    public ValueTask EnterAsync(BotPlayer bot)
        => this._entry is { } entry ? Enter.TryEnterMiniGameAsync(bot, entry.Definition.Type, entry.Definition.GameLevel, entry.TicketSlot) : default;

    /// <inheritdoc />
    public bool IsNeeded(BotPlayer bot) => this._entry is not null && !this.CanEnterAtOnce;

    /// <inheritdoc />
    public int GetUse(BotPlayer bot, MonsterDefinition npc) => (this._entry?.Definition.Type, npc.NpcWindow) switch
    {
        (MiniGameType.BloodCastle, NpcWindow.BloodCastle) => 1,
        (MiniGameType.DevilSquare, NpcWindow.DevilSquare) => 1,
        _ => 0,
    };

    /// <inheritdoc />
    public async ValueTask PerformAsync(BotPlayer bot, NonPlayerCharacter npc)
    {
        await Talk.TalkToNpcAsync(bot, npc).ConfigureAwait(false);
        if (bot.OpenedNpc != npc)
        {
            return;
        }

        try
        {
            await this.EnterAsync(bot).ConfigureAwait(false);
        }
        finally
        {
            if (bot.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
            {
                await Close.CloseNpcDialogAsync(bot).ConfigureAwait(false);
            }
        }
    }

    private static Item? FindTicket(BotPlayer bot, MiniGameDefinition definition)
        => EnterMiniGameAction.FindTicket(bot, definition, byte.MaxValue)
            ?? bot.Inventory?.Items.Where(x => definition.FreeTicketItem is { } free && x.Definition == free)
                .Select(x => EnterMiniGameAction.FindTicket(bot, definition, x.ItemSlot))
                .FirstOrDefault(x => x is not null);

    private sealed record Entry(MiniGameDefinition Definition, byte TicketSlot);
}
