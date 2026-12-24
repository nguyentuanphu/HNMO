// <copyright file="GameServer.Administration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic.Administration;
using HNMO.Interfaces;

/// <content>What administrators can do on the server.</content>
public sealed partial class GameServer : IGameServerAdministration
{
    private readonly GameServerAdministration _administration;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<LivePlayerInfo>> GetPlayerSnapshotAsync(CancellationToken cancellationToken) => this._administration.GetPlayerSnapshotAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask<LivePlayerPage> GetPlayersAsync(ushort? mapNumber, uint? guildId, int offset, int limit, CancellationToken cancellationToken)
        => this._administration.GetPlayersAsync(mapNumber, guildId, offset, limit, cancellationToken);

    /// <inheritdoc />
    public ValueTask<LivePlayerInfo?> GetPlayerAsync(string characterName, CancellationToken cancellationToken) => this._administration.GetPlayerAsync(characterName, cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> TeleportAsync(string characterName, Guid characterId, ushort mapNumber, byte x, byte y, CancellationToken cancellationToken)
        => this._administration.TeleportAsync(characterName, characterId, mapNumber, x, y, cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> GiveItemAsync(string characterName, Guid characterId, ItemSpecification item, CancellationToken cancellationToken)
        => this._administration.GiveItemAsync(characterName, characterId, item, cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> SetLevelAsync(string characterName, Guid characterId, int level, bool master, CancellationToken cancellationToken)
        => this._administration.SetLevelAsync(characterName, characterId, level, master, cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> ApplyBuffAsync(string characterName, Guid characterId, short effectNumber, int durationSeconds, CancellationToken cancellationToken)
        => this._administration.ApplyBuffAsync(characterName, characterId, effectNumber, durationSeconds, cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> ClearBuffsAsync(string characterName, Guid characterId, CancellationToken cancellationToken)
        => this._administration.ClearBuffsAsync(characterName, characterId, cancellationToken);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<LiveEventInfo>> GetEventsAsync(CancellationToken cancellationToken) => this._administration.GetEventsAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask<GameServerAdminResult> StartEventAsync(string eventType, bool restart, LiveEventInfo expectedEvent, CancellationToken cancellationToken)
        => this._administration.StartEventAsync(eventType, restart, expectedEvent, cancellationToken);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AdminPluginOperationInfo>> GetAdminOperationsAsync(CancellationToken cancellationToken) => this._administration.GetAdminOperationsAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask<JsonObject> ReadAdminOperationAsync(Guid plugInId, string name, string arguments, CancellationToken cancellationToken)
        => this._administration.ReadAdminOperationAsync(plugInId, name, arguments, cancellationToken);

    /// <inheritdoc />
    public ValueTask<JsonObject> PreviewAdminOperationAsync(Guid plugInId, string name, string arguments, CancellationToken cancellationToken)
        => this._administration.PreviewAdminOperationAsync(plugInId, name, arguments, cancellationToken);

    /// <inheritdoc />
    public ValueTask<JsonObject> ExecuteAdminOperationAsync(Guid plugInId, string name, string arguments, JsonObject expectedPreview, CancellationToken cancellationToken)
        => this._administration.ExecuteAdminOperationAsync(plugInId, name, arguments, expectedPreview, cancellationToken);
}
