// <copyright file="ChatServerDefinitionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.ChatServer;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using ChatServerEndpoint = HNMO.ChatServer.ChatServerEndpoint;

/// <summary>Extensions for the <see cref="ChatServerDefinition"/>.</summary>
public static class ChatServerDefinitionExtensions
{
    /// <summary>Makes the settings of a chat server out of the stored ones. The ports stay as they are stored.</summary>
    /// <param name="definition">The stored settings.</param>
    /// <returns>The settings.</returns>
    public static ChatServerSettings ConvertToSettings(this ChatServerDefinition definition) => new()
    {
        Id = definition.GetId(),
        ServerId = definition.ServerId + SpecialServerIds.ChatServer,
        Description = definition.Description,
        MaximumConnections = ChatServerSettings.NormalizeMaximumConnections(definition.MaximumConnections),
        ClientTimeout = definition.ClientTimeout,
        ClientCleanUpInterval = definition.ClientCleanUpInterval,
        RoomCleanUpInterval = definition.RoomCleanUpInterval,
        Endpoints = [.. definition.Endpoints.Select(Convert)],
    };

    private static ChatServerEndpoint Convert(HNMO.DataModel.Configuration.ChatServerEndpoint endpoint)
        => new(endpoint.NetworkPort, endpoint.Client is { } client ? new(client.Season, client.Episode, client.Language) : default);
}
