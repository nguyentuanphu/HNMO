// <copyright file="BloodCastle8GateHealthUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Updates the Blood Castle 8 Castle Gate maximum HP from 650,000 to 665,000 on Season 9 servers,
/// preserving any host-customized value and leaving Season 6.3 untouched.
/// </summary>
[PlugIn]
[Guid("8C9E5A12-3D4B-4F81-9E20-5A1B7C3D8202")]
public class BloodCastle8GateHealthUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    internal const short BloodCastle8MapNumber = 52;
    internal const short CastleGateMonsterNumber = 131;
    internal const int OldGateHealth = 650_000;
    internal const int NewGateHealth = 665_000;

    /// <summary>Initializes a new instance of the <see cref="BloodCastle8GateHealthUpdatePlugIn"/> class.</summary>
    public BloodCastle8GateHealthUpdatePlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="BloodCastle8GateHealthUpdatePlugIn"/> class with a test season selector.</summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal BloodCastle8GateHealthUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => "Blood Castle 8 gate HP (Season 9)";

    /// <inheritdoc />
    public override string Description => "Updates the Blood Castle 8 Castle Gate maximum HP from 650,000 to 665,000 in Season 9 when it still has the old default.";

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 28, 1, 31, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var bc8 = gameConfiguration.Maps.FirstOrDefault(m => m.Number == BloodCastle8MapNumber);
        if (bc8 is null)
        {
            return ValueTask.CompletedTask;
        }

        foreach (var spawn in bc8.MonsterSpawns)
        {
            if (spawn.MonsterDefinition?.Number == CastleGateMonsterNumber && spawn.MaximumHealthOverride == OldGateHealth)
            {
                spawn.MaximumHealthOverride = NewGateHealth;
            }
        }

        return ValueTask.CompletedTask;
    }
}
