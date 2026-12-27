// <copyright file="RestoreClassicConnectServerUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Restores the classic Windows client connect server on port 44405 when a database was
/// initialized without it, and labels both connect servers clearly in the admin panel.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.RestoreClassicConnectServerUpdatePlugIn_Name), Description = nameof(PlugInResources.RestoreClassicConnectServerUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6C9D8A21-4E53-4B28-9A14-3F7E12C8B901")]
public class RestoreClassicConnectServerUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.RestoreClassicConnectServerUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.RestoreClassicConnectServerUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var connectServers = (await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).ToList();
        foreach (var existing in connectServers)
        {
            if (existing.ClientListenerPort == 44405
                && (string.IsNullOrWhiteSpace(existing.Description) || existing.Description.StartsWith("Connect Server (", StringComparison.Ordinal)))
            {
                existing.Description = "Classic Windows client (port 44405)";
            }
            else if (existing.ClientListenerPort == 44406
                && (string.IsNullOrWhiteSpace(existing.Description) || existing.Description.StartsWith("Connect Server (", StringComparison.Ordinal)))
            {
                existing.Description = "Web game (port 44406)";
            }
        }

        if (connectServers.Any(c => c.ClientListenerPort == 44405))
        {
            return;
        }

        var clients = (await context.GetAsync<GameClientDefinition>().ConfigureAwait(false)).ToList();
        var classicClient = clients.FirstOrDefault(c => c.Season == 6 && c.Episode == 3)
            ?? clients.OrderBy(c => c.Season).ThenBy(c => c.Episode).FirstOrDefault();
        if (classicClient is null)
        {
            return;
        }

        var usedIds = connectServers.Select(c => c.ServerId).ToHashSet();
        byte freeId = 0;
        while (usedIds.Contains(freeId) && freeId < byte.MaxValue)
        {
            freeId++;
        }

        var connectServer = context.CreateNew<ConnectServerDefinition>();
        connectServer.InitializeDefaults();

        // The usual id comes from the client's season and episode. A database whose connect server of that client
        // was moved to another port (e.g. after 44405 was removed) already holds that id; a second entity with
        // the same id makes the update fail at save, so the new one gets a fresh id then.
        var usualId = GuidHelper.CreateGuid<ConnectServerDefinition>(classicClient.Season, classicClient.Episode);
        connectServer.SetGuid(connectServers.Any(c => c.Id == usualId) ? Guid.NewGuid() : usualId);
        connectServer.ServerId = freeId;
        connectServer.Client = classicClient;
        connectServer.ClientListenerPort = 44405;
        connectServer.Description = "Classic Windows client (port 44405)";
    }
}
