// <copyright file="IHnmoVipViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// A view which HNMO has added to the game. This is a stand-in until the original file is moved here.
/// </summary>
public interface IHnmoVipViewPlugIn : IViewPlugIn
{
    /// <summary>Shows: vip.</summary>
    /// <param name="requestId">The number of the request, which the client has given.</param>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowVipAsync(uint requestId, string json);
}
