// <copyright file="CharacterController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Character query endpoints (§2.6).</summary>
[ApiController]
[Route("api/characters")]
[Authorize(Policy = AdminPolicies.Operator)]
public sealed class CharacterController(CharacterController.ICharacterStore? store = null) : ControllerBase
{
    /// <summary>Abstraction for character lookup.</summary>
    public interface ICharacterStore
    {
        /// <summary>Finds a character by <paramref name="name"/>.</summary>
        /// <param name="name">The character name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The character, or <c>null</c>.</returns>
        Task<Character?> FindByNameAsync(string name, CancellationToken cancellationToken);
    }

    /// <summary>Gets basic details for <paramref name="name"/>.</summary>
    /// <param name="name">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The character summary or 404.</returns>
    [HttpGet("{name}")]
    public async Task<IActionResult> GetAsync(string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return this.BadRequest();
        }

        if (store is null)
        {
            return this.NotFound();
        }

        var character = await store.FindByNameAsync(name, cancellationToken).ConfigureAwait(false);
        return character is null
            ? this.NotFound()
            : this.Ok(new { character.Id, character.Name, character.LevelUpPoints, character.MasterLevelUpPoints });
    }
}
