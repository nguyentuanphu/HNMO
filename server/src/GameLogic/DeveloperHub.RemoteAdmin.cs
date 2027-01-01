// <copyright file="DeveloperHub.RemoteAdmin.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

/// <summary>
/// The remote control of the host through the hub: this server asks with the sign-in it got when it was linked.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>Gets a value indicating whether the linked account may control this server through the hub.</summary>
    /// <remarks>The host's own switch comes on top of it. Without a link or with a withdrawn licence it's closed.</remarks>
    public static bool IsRemoteControlPossible =>
        MachineId.Length > 0
        && IsSecureOrLoopbackHubUrl(Url)
        && !IsWithdrawn(LicenceFile)
        && !string.IsNullOrWhiteSpace(ReadState().HostAccountToken)
        && IsHostLinkedToHub().IsLinked;

    /// <summary>Sends a message of the remote control to the hub.</summary>
    /// <param name="step">The step: <c>poll</c> or <c>ack</c>.</param>
    /// <param name="message">The message; the computer, the folder and the season are added.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The status (0: no answer) and the answer.</returns>
    public static async Task<(int Status, JsonNode? Answer)> SendRemoteControlAsync(string step, JsonObject message, HttpClient? client = null)
    {
        var token = ReadState().HostAccountToken;
        if (string.IsNullOrWhiteSpace(token) || !IsSecureOrLoopbackHubUrl(Url))
        {
            return (0, null);
        }

        AddFolder(message);
        message["realm"] = HNMO.Interfaces.HnmoSeasonInstance.Current;
        var (_, status, answer, _, _, _) = await PostWithStatusAndDateAsync($"api/remote-admin/{step}", message, client, accountToken: token, totalsOnly: true).ConfigureAwait(false);
        return (status, answer);
    }
}
