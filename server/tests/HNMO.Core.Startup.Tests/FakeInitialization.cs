// <copyright file="FakeInitialization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;

/// <summary>Writes only servers.</summary>
/// <param name="database">The database.</param>
/// <param name="key">The key of the version.</param>
internal sealed class FakeInitialization(FakeDatabase database, string key) : IDataInitializationPlugIn, ISocialTestAccounts
{
    /// <summary>Gets or sets the ports of the connect servers.</summary>
    public int[] ConnectPorts { get; set; } = [44405, 44406];

    /// <inheritdoc />
    public bool CreateSocialTestAccounts { get; set; }

    /// <summary>Gets or sets the ports of the game servers.</summary>
    public int[] GamePorts { get; set; } = [45901, 45902];

    /// <summary>Gets or sets the port of the chat server.</summary>
    public int ChatPort { get; set; } = 45980;

    /// <inheritdoc />
    public string Key => key;

    /// <inheritdoc />
    public string Caption => key;

    /// <inheritdoc />
    public async Task CreateInitialDataAsync(byte numberOfGameServers, bool createTestAccounts)
    {
        database.Calls.Add($"{key} servers={numberOfGameServers} accounts={createTestAccounts}");
        using var context = database.CreateNewContext();
        context.CreateNew<GameConfiguration>();
        context.CreateNew<ConfigurationUpdateState>().InitializationKey = key;
        foreach (var port in this.ConnectPorts)
        {
            context.CreateNew<ConnectServerDefinition>().ClientListenerPort = port;
        }

        foreach (var port in this.GamePorts)
        {
            var endpoint = context.CreateNew<GameServerEndpoint>();
            endpoint.NetworkPort = port;
            context.CreateNew<GameServerDefinition>().Endpoints.Add(endpoint);
        }

        var chat = context.CreateNew<ChatServerEndpoint>();
        chat.NetworkPort = this.ChatPort;
        context.CreateNew<ChatServerDefinition>().Endpoints.Add(chat);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}
