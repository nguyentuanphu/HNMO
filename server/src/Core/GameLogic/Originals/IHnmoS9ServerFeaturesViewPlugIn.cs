// <copyright file="IHnmoS9ServerFeaturesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// A view which HNMO has added to the game. This is a stand-in until the original file is moved here.
/// </summary>
public interface IHnmoS9ServerFeaturesViewPlugIn : IViewPlugIn
{
    /// <summary>Shows: gremory case list.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGremoryCaseListAsync(string json);

    /// <summary>Shows: gremory case claim result.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGremoryCaseClaimResultAsync(string json);

    /// <summary>Shows: gremory case notice.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGremoryCaseNoticeAsync(string json);

    /// <summary>Shows: matching state.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMatchingStateAsync(string json);

    /// <summary>Shows: matching notice.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMatchingNoticeAsync(string json);

    /// <summary>Shows: store search result.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStoreSearchResultAsync(string json);

    /// <summary>Shows: mu rummy state.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMuRummyStateAsync(string json);
}
