// <copyright file="GameServerAdministration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Looks after the players and events of a running game.</summary>
/// <param name="context">The running game.</param>
public sealed class GameServerAdministration(IGameContext context) : IGameServerAdministration
{
    /// <summary>The most players of one page.</summary>
    public const int MaximumPageSize = 100;

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<LivePlayerInfo>> GetPlayerSnapshotAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var players = await context.GetPlayersAsync().ConfigureAwait(false);
        return [.. players.Select(Describe).OfType<LivePlayerInfo>().OrderBy(x => x.Character, StringComparer.OrdinalIgnoreCase)];
    }

    /// <inheritdoc />
    public async ValueTask<LivePlayerPage> GetPlayersAsync(ushort? mapNumber, uint? guildId, int offset, int limit, CancellationToken cancellationToken)
    {
        var all = await this.GetPlayerSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var found = all.Where(x => (mapNumber is null || x.Map == mapNumber) && (guildId is null || x.GuildId == guildId)).ToList();
        return new([.. found.Skip(offset).Take(Math.Min(limit, MaximumPageSize))], found.Count);
    }

    /// <inheritdoc />
    public async ValueTask<LivePlayerInfo?> GetPlayerAsync(string characterName, CancellationToken cancellationToken)
        => await this.FindAsync(characterName, null, cancellationToken).ConfigureAwait(false) is { } player ? Describe(player) : null;

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> TeleportAsync(string characterName, Guid characterId, ushort mapNumber, byte x, byte y, CancellationToken cancellationToken)
        => this.RunAsync(characterName, characterId, player => GameMasterActions.TeleportAsync(player, mapNumber, x, y), cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> GiveItemAsync(string characterName, Guid characterId, ItemSpecification item, CancellationToken cancellationToken)
        => this.RunAsync(characterName, characterId, player => GameMasterActions.GiveItemAsync(player, item), cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> SetLevelAsync(string characterName, Guid characterId, int level, bool master, CancellationToken cancellationToken)
        => this.RunAsync(characterName, characterId, player => GameMasterActions.SetLevelAsync(player, level, master), cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> ApplyBuffAsync(string characterName, Guid characterId, short effectNumber, int durationSeconds, CancellationToken cancellationToken)
        => this.RunAsync(characterName, characterId, player => GameMasterActions.ApplyBuffAsync(player, effectNumber, durationSeconds), cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> ClearBuffsAsync(string characterName, Guid characterId, CancellationToken cancellationToken)
        => this.RunAsync(characterName, characterId, GameMasterActions.ClearBuffsAsync, cancellationToken);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<LiveEventInfo>> GetEventsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new(GameMasterEventActions.GetEvents(context));
    }

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> StartEventAsync(string eventType, bool restart, LiveEventInfo expectedEvent, CancellationToken cancellationToken)
        => Enum.GetNames<MiniGameType>().Contains(eventType)
            ? GameMasterEventActions.StartAsync(context, Enum.Parse<MiniGameType>(eventType), restart, cancellationToken, expectedEvent)
            : new(GameMasterActions.Fail("The event doesn't exist."));

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AdminPluginOperationInfo>> GetAdminOperationsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new([.. (context.PlugInManager.GetStrategyProvider<string, IAdminOperationPlugIn>()?.AvailableStrategies ?? [])
            .Select(x => x.Operation)
            .OrderBy(x => x.Name, StringComparer.Ordinal)]);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">There is no such operation, or it changes something.</exception>
    /// <exception cref="ArgumentException">The arguments aren't a JSON object.</exception>
    public ValueTask<JsonObject> ReadAdminOperationAsync(Guid plugInId, string name, string arguments, CancellationToken cancellationToken)
    {
        var plugIn = this.GetOperation(plugInId, name);
        return plugIn.Operation.ReadOnly
            ? plugIn.ExecuteAsync(context, Parse(arguments), null, cancellationToken)
            : throw new InvalidOperationException($"The operation {name} changes something, so it needs a preview.");
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">There is no such operation.</exception>
    /// <exception cref="ArgumentException">The arguments aren't a JSON object.</exception>
    public ValueTask<JsonObject> PreviewAdminOperationAsync(Guid plugInId, string name, string arguments, CancellationToken cancellationToken)
        => this.GetOperation(plugInId, name).PreviewAsync(context, Parse(arguments), cancellationToken);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">There is no such operation.</exception>
    /// <exception cref="ArgumentException">The arguments aren't a JSON object.</exception>
    public ValueTask<JsonObject> ExecuteAdminOperationAsync(Guid plugInId, string name, string arguments, JsonObject expectedPreview, CancellationToken cancellationToken)
        => this.GetOperation(plugInId, name).ExecuteAsync(context, Parse(arguments), expectedPreview, cancellationToken);

    private static JsonObject Parse(string arguments)
    {
        try
        {
            return JsonNode.Parse(arguments) as JsonObject ?? throw new ArgumentException("The arguments have to be a JSON object.", nameof(arguments));
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The arguments aren't valid JSON.", nameof(arguments), exception);
        }
    }

    /// <returns>What is known about the player; <c>null</c> if no character is in the game.</returns>
    private static LivePlayerInfo? Describe(Player player)
        => player is { IsLeaving: false, SelectedCharacter: { } character, Account: { } account, Attributes: { } attributes }
            ? new(
                character.GetId(),
                account.LoginName,
                character.Name,
                (ushort?)player.CurrentMap?.Definition.Number,
                player.Position.X,
                player.Position.Y,
                (int)attributes[Stats.Level],
                (int)attributes[Stats.MasterLevel],
                player.GuildStatus?.GuildId,
                character.CharacterStatus >= CharacterStatus.GameMaster || account.State is AccountState.GameMaster or AccountState.GameMasterInvisible)
            : null;

    private async ValueTask<Player?> FindAsync(string characterName, Guid? characterId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var players = await context.GetPlayersAsync().ConfigureAwait(false);
        return players.FirstOrDefault(x => !x.IsLeaving
            && x.SelectedCharacter is { } character
            && string.Equals(character.Name, characterName, StringComparison.OrdinalIgnoreCase)
            && (characterId is null || character.GetId() == characterId));
    }

    /// <remarks>The identifier has to fit too, so that nothing happens to another character which got the same name meanwhile.</remarks>
    private async ValueTask<GameServerAdminResult> RunAsync(string characterName, Guid characterId, Func<Player, ValueTask<GameServerAdminResult>> action, CancellationToken cancellationToken)
        => await this.FindAsync(characterName, characterId, cancellationToken).ConfigureAwait(false) is { } player
            ? await action(player).ConfigureAwait(false)
            : GameMasterActions.Fail("The character isn't in the game.");

    private IAdminOperationPlugIn GetOperation(Guid plugInId, string name)
        => context.PlugInManager.GetStrategy<string, IAdminOperationPlugIn>(name) is { } plugIn && plugIn.Operation.PlugInId == plugInId
            ? plugIn
            : throw new InvalidOperationException($"There is no operation {name}.");
}
