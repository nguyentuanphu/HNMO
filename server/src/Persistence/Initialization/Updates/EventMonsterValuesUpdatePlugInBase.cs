// <copyright file="EventMonsterValuesUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;

/// <summary>
/// Hero Mutant, Omega Wing, Axl Hero, Gigas Golem and the Cursed Goblin were saved with values which didn't say what they are, so
/// they had no health, damage or defence. The values get their meaning back.
/// </summary>
public abstract class EventMonsterValuesUpdatePlugInBase : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => "Values of five event monsters";

    /// <inheritdoc />
    public override string Description => "The Cursed Goblin and four monsters of Loren Deep have their health, damage and defence again.";

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 21, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Monsters.Any(m => m.Attributes.Any(a => a.AttributeDefinition is null)))
        {
            S6EventsMonstersAndItemsUpdatePlugIn.ApplyMonsters(context, gameConfiguration);

            // Test versions of 1.0.9 saved the ten golden monsters the same way.
            if (gameConfiguration.Monsters.Any(m => m.Number is >= 493 and <= 502 && m.Attributes.Any(a => a.AttributeDefinition is null)))
            {
                BossDropsUpdatePlugIn.AddGoldenMonsters(context, gameConfiguration);
            }
        }

        return ValueTask.CompletedTask;
    }
}
