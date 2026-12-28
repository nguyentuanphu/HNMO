// <copyright file="ILookupController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Persistence;

/// <summary>Provides lookup suggestions for <c>LookupField</c> and <c>MultiLookupField</c> (§2.1.4).</summary>
public interface ILookupController
{
    /// <summary>Returns matching suggestions for <paramref name="text"/>.</summary>
    /// <typeparam name="T">The item type.</typeparam>
    /// <param name="text">The search filter text.</param>
    /// <param name="persistenceContext">Optional persistence context.</param>
    /// <returns>The matching suggestions.</returns>
    Task<IEnumerable<T>> GetSuggestionsAsync<T>(string? text, IContext? persistenceContext)
        where T : class;
}
