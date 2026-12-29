// <copyright file="HnmoS9ServerFeaturesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends Gremory Case, matching, store search, and Mu Rummy updates to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoS9ServerFeaturesViewPlugIn_Name), Description = nameof(PlugInResources.HnmoS9ServerFeaturesViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-000000000008")]
public class HnmoS9ServerFeaturesViewPlugIn(RemotePlayer player) : IHnmoS9ServerFeaturesViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGremoryCaseListAsync(string json) => player.Connection.SendHnmoGremoryCaseListAsync(json);

    /// <inheritdoc />
    public ValueTask ShowGremoryCaseClaimResultAsync(string json) => player.Connection.SendHnmoGremoryCaseClaimResultAsync(json);

    /// <inheritdoc />
    public ValueTask ShowGremoryCaseNoticeAsync(string json) => player.Connection.SendHnmoGremoryCaseNoticeAsync(json);

    /// <inheritdoc />
    public ValueTask ShowMatchingStateAsync(string json) => player.Connection.SendHnmoMatchingStateAsync(json);

    /// <inheritdoc />
    public ValueTask ShowMatchingNoticeAsync(string json) => player.Connection.SendHnmoMatchingNoticeAsync(json);

    /// <inheritdoc />
    public ValueTask ShowStoreSearchResultAsync(string json) => player.Connection.SendHnmoStoreSearchResultAsync(json);

    /// <inheritdoc />
    public ValueTask ShowMuRummyStateAsync(string json) => player.Connection.SendHnmoMuRummyStateAsync(json);
}