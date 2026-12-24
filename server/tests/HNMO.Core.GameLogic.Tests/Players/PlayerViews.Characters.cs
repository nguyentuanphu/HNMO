// <copyright file="PlayerViews.Characters.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Character;

/// <summary>What the client is told about the characters of the account.</summary>
internal sealed partial class PlayerViews : IShowCharacterListPlugIn, IShowCreatedCharacterPlugIn, IShowCharacterCreationFailedPlugIn,
    IShowCharacterDeleteResponsePlugIn, ICharacterFocusedPlugIn, IStatIncreaseResultPlugIn, IUpdateMasterStatsPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCharacterListAsync() => this.Write($"list {string.Join(' ', this.Player.Account!.Characters.Select(x => x.Name))}");

    /// <inheritdoc />
    public ValueTask ShowCreatedCharacterAsync(Character character) => this.Write($"created {character.Name} {character.CharacterSlot}");

    /// <inheritdoc />
    public ValueTask ShowCharacterCreationFailedAsync() => this.Write("not created");

    /// <inheritdoc />
    public ValueTask ShowCharacterDeleteResponseAsync(CharacterDeleteResult result) => this.Write($"delete {result}");

    /// <inheritdoc />
    public ValueTask CharacterFocusedAsync(Character character) => this.Write($"focus {character.Name}");

    /// <inheritdoc />
    public ValueTask StatIncreaseResultAsync(AttributeDefinition statType, ushort addedPoints) => this.Write($"{statType.Designation} +{addedPoints}");

    /// <inheritdoc />
    public ValueTask SendMasterStatsAsync() => this.Write("master stats");
}
