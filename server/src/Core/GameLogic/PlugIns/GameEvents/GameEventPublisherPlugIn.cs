// <copyright file="GameEventPublisherPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameEvents;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Tells other programs what happens in the game, for example so that it can be shown on a website.</summary>
/// <remarks>
/// Unconfirmed: names are told in English; a mini game and a state of the siege are told by the name of their value; only the numbers in the
/// settings are bosses; a level which is skipped isn't told; the target of a message is the name of the guild of who has written it.
/// </remarks>
[Guid("B951E351-B258-49E7-9783-9C4B8ADC7B19")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GameEventPublisherPlugIn_Name), Description = nameof(PlugInResources.GameEventPublisherPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GameEventPublisherPlugIn : IMiniGameEntranceOpenedPlugIn, IMiniGameStartedPlugIn, IMiniGameEndedPlugIn, IInvasionStartedPlugIn, IInvasionEndedPlugIn,
    ICastleSiegeStateChangedPlugIn, IMonsterItemDroppedPlugIn, IAttackableGotKilledPlugIn, ICharacterLevelUpPlugIn, ICharacterMasterLevelUpPlugIn, IChatMessageSentPlugIn,
    ISupportCustomConfiguration<GameEventPublisherConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public GameEventPublisherConfiguration? Configuration { get; set; }

    private GameEventPublisherConfiguration Settings => this.Configuration ??= new();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new GameEventPublisherConfiguration();

    /// <inheritdoc />
    public ValueTask MiniGameEntranceOpenedAsync(MiniGameContext miniGame)
    {
        if (!this.Settings.PublishMiniGameEvents || miniGame is not HostedMiniGame { GameContext: var game } hosted)
        {
            return default;
        }

        var definition = miniGame.Definition;
        return PublishAsync(game, (id, now) => new MiniGameEntranceOpenedEvent(id, now, definition.Type.ToString(), definition.MinimumCharacterLevel, definition.MaximumCharacterLevel, hosted.EnterEndsAtUtc - now));
    }

    /// <inheritdoc />
    public ValueTask MiniGameStartedAsync(MiniGameContext miniGame, IReadOnlyCollection<Player> players)
        => this.Settings.PublishMiniGameEvents && miniGame is HostedMiniGame { GameContext: var game }
            ? PublishAsync(game, (id, now) => new MiniGameStartedEvent(id, now, miniGame.Definition.Type.ToString(), players.Count))
            : default;

    /// <inheritdoc />
    public ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
        => this.Settings.PublishMiniGameEvents && miniGame is HostedMiniGame { GameContext: var game }
            ? PublishAsync(game, (id, now) => new MiniGameEndedEvent(id, now, miniGame.Definition.Type.ToString(), winner?.Name))
            : default;

    /// <inheritdoc />
    public ValueTask InvasionStartedAsync(IGameContext gameContext, IPeriodicTaskPlugIn invasion, IReadOnlyCollection<GameMapDefinition> maps)
    {
        if (!this.Settings.PublishInvasionEvents)
        {
            return default;
        }

        var names = string.Join(", ", maps.Select(x => x.Name.ToString()).Where(x => !string.IsNullOrEmpty(x)));
        return PublishAsync(gameContext, (id, now) => new InvasionStartedEvent(id, now, GetName(invasion), names.Length > 0 ? names : null));
    }

    /// <inheritdoc />
    public ValueTask InvasionEndedAsync(IGameContext gameContext, IPeriodicTaskPlugIn invasion)
        => this.Settings.PublishInvasionEvents ? PublishAsync(gameContext, (id, now) => new InvasionEndedEvent(id, now, GetName(invasion))) : default;

    /// <inheritdoc />
    public async ValueTask CastleSiegeStateChangedAsync(IGameContext gameContext, CastleSiegeContext context, CastleSiegeState previousState)
    {
        if (!this.Settings.PublishCastleSiegeEvents || gameContext is not IGameServerContext server)
        {
            return;
        }

        var state = context.State;
        var owner = context.OwnerGuildId is { } id ? await server.GuildServer.GetPersistentGuildNameAsync(id).ConfigureAwait(false) : null;
        await PublishAsync(gameContext, (serverId, now) => new CastleSiegeStateChangedEvent(serverId, now, state.ToString(), owner)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask MonsterItemDroppedAsync(AttackableNpcBase monster, Player player, DroppedItem droppedItem)
    {
        var item = droppedItem.Item;
        var isRare = (this.Settings.PublishExcellentItemDrops && item.ItemOptions.Any(x => x.ItemOption.GetKind() == ItemOptionKind.Excellent))
            || (this.Settings.PublishAncientItemDrops && item.ItemSetGroups.Any(x => x.ItemSetGroup.IsAncient()));
        return isRare && !player.GameContext.DiscordSettings.PostsDrops
            ? PublishAsync(player.GameContext, (id, now) => new MonsterItemDroppedEvent(id, now, GetName(item.Definition?.Name), GetName(monster.Definition.Designation), GetName(monster.CurrentMap.Definition.Name), player.Name))
            : default;
    }

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
        => this.Settings.PublishBossKills
            && killed is NonPlayerCharacter monster
            && this.Settings.BossMonsterNumbers.Contains(monster.Definition.Number)
            && (killer as Player ?? killer.Owner as Player) is { } player
                ? PublishAsync(player.GameContext, (id, now) => new BossKilledEvent(id, now, player.Name, GetName(monster.Definition.Designation), GetName(monster.CurrentMap.Definition.Name)))
                : default;

    /// <inheritdoc />
    public ValueTask CharacterLeveledUpAsync(Player player) => this.PublishLevelAsync(player, Stats.Level, false);

    /// <inheritdoc />
    public ValueTask CharacterMasterLeveledUpAsync(Player player) => this.PublishLevelAsync(player, Stats.MasterLevel, true);

    /// <inheritdoc />
    public async ValueTask ChatMessageSentAsync(Player sender, string message, ChatMessageType messageType, Player? receiver)
    {
        if (messageType == ChatMessageType.GlobalNotification)
        {
            if (this.Settings.PublishGlobalNotices)
            {
                await PublishAsync(sender.GameContext, (id, now) => new GlobalNoticeEvent(id, now, message, MessageType.GoldenCenter)).ConfigureAwait(false);
            }

            return;
        }

        GameChatChannel? channel = messageType switch
        {
            ChatMessageType.Guild => GameChatChannel.Guild,
            ChatMessageType.Alliance => GameChatChannel.Alliance,
            ChatMessageType.World => GameChatChannel.World,
            _ => null,
        };
        if (channel is not { } target || !this.Settings.PublishChatMessages || sender.GameContext is not IGameServerContext server)
        {
            return;
        }

        var (guildId, text) = target == GameChatChannel.World ? (0, message) : (sender.GuildStatus?.GuildId ?? 0, message.TrimStart('@'));
        await PublishAsync(server, (id, now) => new ChatMessageEvent(id, now, target, sender.Name, text, guildId.ToString(CultureInfo.InvariantCulture))).ConfigureAwait(false);
    }

    private static string GetName(IPeriodicTaskPlugIn task) => task.GetType().GetCustomAttribute<DisplayAttribute>()?.GetName() ?? task.GetType().Name;

    private static string GetName(LocalizedString? name) => name?.ValueInNeutralLanguage ?? string.Empty;

    private static ValueTask PublishAsync(IGameContext gameContext, Func<byte, DateTime, GameEvent> create)
        => gameContext is IGameServerContext server ? server.EventPublisher.GameEventAsync(create(server.Id, gameContext.Clock.UtcNow)) : default;

    private ValueTask PublishLevelAsync(Player player, AttributeDefinition stat, bool isMaster)
    {
        var level = (int)(player.Attributes?[stat] ?? 0);
        var milestones = isMaster ? this.Settings.MasterLevelMilestones : this.Settings.LevelMilestones;
        return this.Settings.PublishLevelMilestones && player.Account?.IsBot is not true && milestones.Contains(level)
            ? PublishAsync(player.GameContext, (id, now) => new CharacterLevelMilestoneEvent(id, now, player.Name, GetName(player.SelectedCharacter?.CharacterClass?.Name), level, isMaster))
            : default;
    }
}
