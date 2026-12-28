// <copyright file="SwapMonsterIceAndPoisonResistancesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;

/// <summary>
/// Verifies that <see cref="SwapMonsterIceAndPoisonResistancesUpdatePlugIn"/> restores swapped ice and poison
/// resistances on existing databases while preserving host-customized values.
/// </summary>
[TestFixture]
internal class SwapMonsterIceAndPoisonResistancesTest : MonsterValuesUpdateTestBase<SwapMonsterIceAndPoisonResistancesUpdatePlugIn>
{
    /// <summary>
    /// Verifies that if a host customized a monster's ice or poison resistance, that value is preserved
    /// while any remaining swapped value is still restored.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostCustomizedResistanceIsPreservedAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var gameConfiguration = await CreateConfigurationAsync(contextProvider).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();

        // Poison Bull (#8): old swapped Ice=6, Poison=2; target Ice=2, Poison=6.
        // Simulate host customizing Ice=15 while Poison remains at swapped value 2.
        var poisonBull = Monster(gameConfiguration, 8);
        MonsterValueChange.Set(poisonBull, MonsterValue.IceResistance, 15f, context, gameConfiguration);
        MonsterValueChange.Set(poisonBull, MonsterValue.PoisonResistance, 2f, context, gameConfiguration);

        // Ice Queen (#25): simulate host customizing both Ice=25 and Poison=30.
        var iceQueen = Monster(gameConfiguration, 25);
        MonsterValueChange.Set(iceQueen, MonsterValue.IceResistance, 25f, context, gameConfiguration);
        MonsterValueChange.Set(iceQueen, MonsterValue.PoisonResistance, 30f, context, gameConfiguration);

        var update = new SwapMonsterIceAndPoisonResistancesUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(MonsterValueChange.Get(poisonBull, MonsterValue.IceResistance), Is.EqualTo(15f));
        Assert.That(MonsterValueChange.Get(poisonBull, MonsterValue.PoisonResistance), Is.EqualTo(6f));
        Assert.That(MonsterValueChange.Get(iceQueen, MonsterValue.IceResistance), Is.EqualTo(25f));
        Assert.That(MonsterValueChange.Get(iceQueen, MonsterValue.PoisonResistance), Is.EqualTo(30f));
    }
}
