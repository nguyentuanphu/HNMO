// <copyright file="GameConfigurationInitializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Version097d;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Initializes the <see cref="GameConfiguration"/> for Classic MU Version 0.97d,
/// composing the full data foundation with classic 0.97d PvP rules (no SD shield),
/// level 350 cap, zero Master Level cap, and classic Chaos Machine combinations.
/// </summary>
public class GameConfigurationInitializer : VersionSeasonSix.GameConfigurationInitializer
{
    private static readonly IReadOnlySet<short> ClassicChaosMixNumbers = new HashSet<short>
    {
        1,  // Chaos Weapon
        2,  // Devil Square Ticket
        3,  // +10 item upgrade
        4,  // +11 item upgrade
        5,  // Dinorant
        6,  // Fruit
        7,  // 2nd Wings
        8,  // Blood Castle Ticket
        11, // 1st Wings
    };

    /// <summary>
    /// Initializes a new instance of the <see cref="GameConfigurationInitializer"/> class.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    public GameConfigurationInitializer(IContext context, GameConfiguration gameConfiguration)
        : base(context, gameConfiguration)
    {
    }

    /// <inheritdoc />
    protected override bool UseClassicPvp => true;

    /// <inheritdoc />
    private protected override VersionSeasonSix.Items.EventTicketItems CreateEventTicketItems() => new(this.Context, this.GameConfiguration)
    {
        HighestBloodCastle = ClassicRules.HighestBloodCastle,
        HighestDevilSquare = ClassicRules.HighestDevilSquare,
    };

    /// <inheritdoc />
    public override void Initialize()
    {
        base.Initialize();

        this.GameConfiguration.MaximumLevel = ClassicRules.MaximumLevel;
        this.GameConfiguration.MaximumMasterLevel = ClassicRules.MaximumMasterLevel;
        this.GameConfiguration.MasterExperienceRate = 0;
        this.GameConfiguration.MinimumMonsterLevelForMasterExperience = byte.MaxValue;

        if (this.GameConfiguration.Monsters.FirstOrDefault(m => m.NpcWindow == NpcWindow.ChaosMachine) is { } chaosGoblin)
        {
            var unsupported = chaosGoblin.ItemCraftings.Where(c => !ClassicChaosMixNumbers.Contains(c.Number)).ToList();
            foreach (var crafting in unsupported)
            {
                chaosGoblin.ItemCraftings.Remove(crafting);
            }
        }
    }
}
