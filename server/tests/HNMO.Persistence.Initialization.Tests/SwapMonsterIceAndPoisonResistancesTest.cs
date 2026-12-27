// <copyright file="SwapMonsterIceAndPoisonResistancesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Persistence.Initialization.Updates;

/// <summary>
/// Verifies that <see cref="SwapMonsterIceAndPoisonResistancesUpdatePlugIn"/> restores swapped ice and poison
/// resistances on existing databases while preserving host-customized values.
/// </summary>
[TestFixture]
internal class SwapMonsterIceAndPoisonResistancesTest : MonsterValuesUpdateTestBase<SwapMonsterIceAndPoisonResistancesUpdatePlugIn>
{
}
