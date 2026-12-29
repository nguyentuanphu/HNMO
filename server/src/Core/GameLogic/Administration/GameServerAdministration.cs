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
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Looks after the players and events of a running game.</summary>
/// <param name="context">The running game.</param>
public sealed class GameServerAdministration(IGameContext context) : IGameServerAdministration
{
    /// <summary>The most players of one page.</summary>
    public const int MaximumPageSize = 100;

    /// <summary>The most bytes of the arguments or the result of an operation.</summary>
    public const int MaximumOperationBytes = 16 * 1024;

    /// <summary>The most levels of the arguments of an operation.</summary>
    public const int MaximumOperationDepth = 16;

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
        return new([.. found.Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 0, MaximumPageSize))], found.Count);
    }

    /// <inheritdoc />
    public async ValueTask<LivePlayerInfo?> GetPlayerAsync(string characterName, CancellationToken cancellationToken)
        => await this.FindAsync(characterName, cancellationToken).ConfigureAwait(false) is { } player ? Describe(player) : null;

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
        => !string.IsNullOrWhiteSpace(eventType) && Enum.GetNames<MiniGameType>().Contains(eventType)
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
    /// <exception cref="ArgumentException">There is no such operation, it changes something, or the arguments aren't a small JSON object.</exception>
    /// <exception cref="InvalidOperationException">The result is too long.</exception>
    public async ValueTask<JsonObject> ReadAdminOperationAsync(Guid plugInId, string name, string arguments, CancellationToken cancellationToken)
        => Check(await this.GetOperation(plugInId, name, true).ExecuteAsync(context, Parse(arguments), null, cancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    /// <exception cref="ArgumentException">There is no such operation, it only reads, or the arguments aren't a small JSON object.</exception>
    /// <exception cref="InvalidOperationException">The result is too long.</exception>
    public async ValueTask<JsonObject> PreviewAdminOperationAsync(Guid plugInId, string name, string arguments, CancellationToken cancellationToken)
        => Check(await this.GetOperation(plugInId, name, false).PreviewAsync(context, Parse(arguments), cancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    /// <exception cref="ArgumentException">There is no such operation, it only reads, the arguments aren't a small JSON object, or the preview isn't the same any more.</exception>
    /// <exception cref="InvalidOperationException">The result is too long. The operation has run nevertheless.</exception>
    public async ValueTask<JsonObject> ExecuteAdminOperationAsync(Guid plugInId, string name, string arguments, JsonObject expectedPreview, CancellationToken cancellationToken)
        => Check(await this.GetOperation(plugInId, name, false).ExecuteAsync(context, Parse(arguments), expectedPreview, cancellationToken).ConfigureAwait(false));

    private static JsonObject Parse(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            throw new ArgumentException("The arguments have to be a JSON object.", nameof(arguments));
        }

        if (Encoding.UTF8.GetByteCount(arguments) > MaximumOperationBytes)
        {
            throw new ArgumentException("The arguments are longer than 16 KiB. Shorten them.", nameof(arguments));
        }

        try
        {
            return JsonNode.Parse(arguments, documentOptions: new() { MaxDepth = MaximumOperationDepth }) as JsonObject ?? throw new ArgumentException("The arguments have to be a JSON object.", nameof(arguments));
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The arguments aren't valid JSON, or have more than 16 levels.", nameof(arguments), exception);
        }
    }

    private static JsonObject Check(JsonObject result)
        => Encoding.UTF8.GetByteCount(result.ToJsonString()) <= MaximumOperationBytes ? result : throw new InvalidOperationException("The result is longer than 16 KiB. Ask for less.");

    /// <returns>What is known about the player; <c>null</c> if it's nobody with a client, or if no character is in the game.</returns>
    private static LivePlayerInfo? Describe(Player player)
        => player is not OfflinePlayer and { IsLeaving: false, SelectedCharacter: { } character, Account: { } account, Attributes: { } attributes }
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
                character.CharacterStatus >= CharacterStatus.GameMaster || account.State is not (AccountState.Normal or AccountState.Banned or AccountState.TemporarilyBanned))
            : null;

    private static bool IsPlaying(Player player, string characterName)
        => player is { IsLeaving: false, SelectedCharacter: { } character } && string.Equals(character.Name, characterName, StringComparison.OrdinalIgnoreCase);

    private async ValueTask<Player?> FindAsync(string characterName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return null;
        }

        var players = await context.GetPlayersAsync().ConfigureAwait(false);
        return players.FirstOrDefault(x => x is not OfflinePlayer && IsPlaying(x, characterName));
    }

    /// <remarks>
    /// The identifier has to fit too, so that nothing happens to another character which got the same name meanwhile. That's checked when
    /// it's the turn of the player, who can have changed the character until then.
    /// </remarks>
    private async ValueTask<GameServerAdminResult> RunAsync(string characterName, Guid characterId, Func<Player, ValueTask<GameServerAdminResult>> action, CancellationToken cancellationToken)
    {
        if (await this.FindAsync(characterName, cancellationToken).ConfigureAwait(false) is not { } player)
        {
            return GameMasterActions.NotInGame;
        }

        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return IsPlaying(player, characterName) && player.SelectedCharacter?.GetId() == characterId
                ? await action(player).ConfigureAwait(false)
                : GameMasterActions.NotInGame;
        }).ConfigureAwait(false);
    }

    private IAdminOperationPlugIn GetOperation(Guid plugInId, string name, bool isReading)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("The operation name is required.", nameof(name));
        }

        if (context.PlugInManager.GetStrategy<string, IAdminOperationPlugIn>(name) is not { } plugIn || plugIn.Operation.PlugInId != plugInId)
        {
            throw new ArgumentException($"There is no operation {name}. Look at the list of operations again.", nameof(name));
        }

        return plugIn.Operation.ReadOnly == isReading ? plugIn
            : throw new ArgumentException(isReading ? $"The operation {name} changes something. Ask for a preview first." : $"The operation {name} only reads. Run it without a preview.", nameof(name));
    }
}
