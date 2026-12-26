// <copyright file="CommunityPages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic;
using HNMO.Integrity;

/// <summary>
/// The rankings, the hall of fame, the public ban list, the top races, the guilds and the Arena's ladders on the website. While the host
/// doesn't have them, the website gets no data and hides the parts. The windows inside the game are not concerned.
/// </summary>
internal static class CommunityPages
{
    /// <summary>What an interface answers instead of its data; the website hides the part then.</summary>
    public const string NotShownJson = "{\"v\":1,\"enabled\":false,\"shown\":false}";

    /// <summary>Gets a value indicating whether the website shows these parts.</summary>
    public static bool AreShown => HostFeatureSource.IsAllowed(HostFeatureKeys.CommunityPages);
}
