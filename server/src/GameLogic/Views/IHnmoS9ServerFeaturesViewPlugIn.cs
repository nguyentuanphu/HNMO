// <copyright file="IHnmoS9ServerFeaturesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// Shows the Season 9 server features to a client: the Gremory Case (F5 62, 64, 66), Party / Guild Matching (F5 68, 69)
/// and the Personal Store Search (F5 6B). Every payload is plain-ASCII JSON.
/// </summary>
public interface IHnmoS9ServerFeaturesViewPlugIn : IViewPlugIn
{
    /// <summary>Sends the Gremory Case list (F5 62).</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>A task.</returns>
    ValueTask ShowGremoryCaseListAsync(string json);

    /// <summary>Sends the result of a Gremory Case claim (F5 64).</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>A task.</returns>
    ValueTask ShowGremoryCaseClaimResultAsync(string json);

    /// <summary>Tells the player that a reward landed in the Gremory Case (F5 66).</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>A task.</returns>
    ValueTask ShowGremoryCaseNoticeAsync(string json);

    /// <summary>Sends the matching state (F5 68).</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>A task.</returns>
    ValueTask ShowMatchingStateAsync(string json);

    /// <summary>Tells the player about a change of a matching listing or application (F5 69).</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>A task.</returns>
    ValueTask ShowMatchingNoticeAsync(string json);

    /// <summary>Sends the result of a personal store search (F5 6B).</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>A task.</returns>
    ValueTask ShowStoreSearchResultAsync(string json);

    /// <summary>Sends the MU Rummy state (F5 6D).</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>A task.</returns>
    ValueTask ShowMuRummyStateAsync(string json);
}
