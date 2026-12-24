// <copyright file="UnlockCharacterAtLevelBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.UnlockCharacterClass;

/// <summary>Lets an account create characters of a class, as soon as one of its characters has a level.</summary>
/// <param name="classNumber">The number of the class.</param>
/// <param name="minimumLevel">The level.</param>
/// <remarks>The accounts of bots get nothing.</remarks>
public abstract class UnlockCharacterAtLevelBase(byte classNumber, int minimumLevel) : ICharacterLevelUpPlugIn
{
    /// <inheritdoc />
    public ValueTask CharacterLeveledUpAsync(Player player)
        => player is { Account: { IsBot: false } account, Attributes: { } attributes }
            && attributes[Attributes.Stats.Level] >= minimumLevel
            && player.GameContext.Configuration.CharacterClasses.FirstOrDefault(x => x.Number == classNumber) is { } characterClass
            ? player.ChangeStoredDataAsync(
                () =>
                {
                    if (!account.UnlockedCharacterClasses.Contains(characterClass))
                    {
                        account.UnlockedCharacterClasses.Add(characterClass);
                    }
                },
                () => default)
            : default;
}
