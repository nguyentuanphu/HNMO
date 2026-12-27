// <copyright file="FixClassicChatServerClientUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Network.PlugIns;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Updates existing Classic 0.97d chat server endpoints to reference the open-source client definition
/// (106.3 English) so packet decryption uses <c>DefaultKeys.Xor32Key</c> instead of the pre-Season 6 fallback key.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.FixClassicChatServerClientUpdatePlugIn_Name), Description = nameof(PlugInResources.FixClassicChatServerClientUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("FC84E6E1-1EC3-4926-A2EF-F91DFDBE44F3")]
public class FixClassicChatServerClientUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.FixClassicChatServerClientUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.FixClassicChatServerClientUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var clients = (await context.GetAsync<GameClientDefinition>().ConfigureAwait(false)).ToList();
        var openSourceClient = clients.FirstOrDefault(c => c.Season == 106 && c.Episode == 3 && c.Language == ClientLanguage.English);
        if (openSourceClient is null)
        {
            return;
        }

        var chatServerEndpoints = (await context.GetAsync<ChatServerEndpoint>().ConfigureAwait(false)).ToList();
        foreach (var endpoint in chatServerEndpoints)
        {
            if (endpoint.Client is { Season: 106, Episode: 3, Language: ClientLanguage.English })
            {
                continue;
            }

            endpoint.Client = openSourceClient;
        }
    }
}
