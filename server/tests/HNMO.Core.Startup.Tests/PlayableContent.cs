// <copyright file="PlayableContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Tests;

/// <summary>The small game of the tests, with what a game server needs to start.</summary>
internal sealed class PlayableContent : IGameContent
{
    private readonly TestContent _content = new();

    /// <inheritdoc />
    public byte[] GetClientSerial(string hash) => this._content.GetClientSerial(hash);

    /// <inheritdoc />
    public ValueTask AddToAsync(IContext context, GameConfiguration configuration, bool useClassicPvp) => this._content.AddToAsync(context, configuration, useClassicPvp);

    /// <inheritdoc />
    public void SetVersions(GameConfiguration configuration) => this._content.SetVersions(configuration);

    /// <inheritdoc />
    public void AddItemProfiles(IContext context, GameConfiguration configuration)
    {
        var profile = context.CreateNew<ItemStatProfile>();
        profile.Name = ItemStatProfile.DefaultName;
        configuration.ItemStatProfiles.Add(profile);
        var price = context.CreateNew<ItemPriceDefinition>();
        configuration.ItemPriceDefinitions.Add(price);
    }

    /// <inheritdoc />
    public void ConnectSafezones(GameConfiguration configuration) => this._content.ConnectSafezones(configuration);

    /// <inheritdoc />
    public ValueTask AddTestAccountsAsync(IContext context, GameConfiguration configuration) => this._content.AddTestAccountsAsync(context, configuration);
}
