// <copyright file="HnmoS9ServerFeaturesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Sends the Season 9 server features (Gremory Case F5 62/64/66, matching F5 68/69, store search F5 6B) to clients.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoS9ServerFeaturesViewPlugIn_Name), Description = nameof(PlugInResources.HnmoS9ServerFeaturesViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3B6E0F47-9A21-4D8C-B5E3-71C2A9D04F18")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public sealed class HnmoS9ServerFeaturesViewPlugIn : IHnmoS9ServerFeaturesViewPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>Initializes a new instance of the <see cref="HnmoS9ServerFeaturesViewPlugIn"/> class.</summary>
    /// <param name="player">The remote player.</param>
    public HnmoS9ServerFeaturesViewPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public ValueTask ShowGremoryCaseListAsync(string json) => this._player.Connection.SendHnmoGremoryCaseListAsync(json);

    /// <inheritdoc />
    public ValueTask ShowGremoryCaseClaimResultAsync(string json) => this._player.Connection.SendHnmoGremoryCaseClaimResultAsync(json);

    /// <inheritdoc />
    public ValueTask ShowGremoryCaseNoticeAsync(string json) => this._player.Connection.SendHnmoGremoryCaseNoticeAsync(json);

    /// <inheritdoc />
    public ValueTask ShowMatchingStateAsync(string json) => this._player.Connection.SendHnmoMatchingStateAsync(json);

    /// <inheritdoc />
    public ValueTask ShowMatchingNoticeAsync(string json) => this._player.Connection.SendHnmoMatchingNoticeAsync(json);

    /// <inheritdoc />
    public ValueTask ShowStoreSearchResultAsync(string json) => this._player.Connection.SendHnmoStoreSearchResultAsync(json);

    /// <inheritdoc />
    public ValueTask ShowMuRummyStateAsync(string json) => this._player.Connection.SendHnmoMuRummyStateAsync(json);
}
