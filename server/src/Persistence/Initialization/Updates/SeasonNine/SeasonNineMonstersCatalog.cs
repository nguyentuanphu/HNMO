// <copyright file="SeasonNineMonstersCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Linq.Expressions;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Catalog of Season 9 monsters and NPCs sourced from the Season 9 server suite.
/// </summary>
internal static class SeasonNineMonstersCatalog
{
    /// <summary>The number of the Death King, the monster of the Skeleton King Invasion.</summary>
    internal const short DeathKingNumber = 55;

    /// <summary>
    /// Gets all Season 9 monster and NPC definitions missing from the Season 6 catalog.
    /// </summary>
    internal static IReadOnlyList<SeasonNineMonsterSpec> All { get; } =
    [
        // The suite has only the level and the resistances of the Death King. It is the boss of an invasion, for a party: its
        // life, damage and defense were measured with test bots, so that three characters of level 88 to 100 with items up to +7
        // win in about 3 to 6 minutes, and a wizard survives the first hit. The rates are the ones of our other monsters of
        // level 88 (owner, 26 Dec 2026).
        new(DeathKingNumber, () => SeasonNineMonsterNames.DeathKing, NpcObjectKind.Monster, NpcWindow.Undefined, 2, 2, 6, 400, 1800, 20, 2, 1, false, 88, 160000, 250, 280, 160, 587, 195, 2, 2, 2, 2),
        new(580, () => SeasonNineMonsterNames.CaptainSlough, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(581, () => SeasonNineMonsterNames.Deruvish, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(582, () => SeasonNineMonsterNames.Adniel, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(583, () => SeasonNineMonsterNames.Jin583, NpcObjectKind.PassiveNpc, NpcWindow.Merchant, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(584, () => SeasonNineMonsterNames.SirLesnar, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(585, () => SeasonNineMonsterNames.Scarecrow, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 99999999, 10, 10, 100, 10, 10, 0, 0, 0, 0),
        new(586, () => SeasonNineMonsterNames.DevilFairy, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 88, 29000, 408, 443, 315, 587, 195, 0, 0, 0, 0),
        new(587, () => SeasonNineMonsterNames.ElementalBeast, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 91, 32000, 435, 465, 340, 550, 185, 0, 0, 0, 0),
        new(588, () => SeasonNineMonsterNames.ElementalKnight, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 93, 33000, 455, 510, 370, 590, 220, 0, 0, 0, 0),
        new(589, () => SeasonNineMonsterNames.UbaidDevilFairy, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 99, 35000, 520, 555, 395, 750, 235, 0, 0, 0, 0),
        new(590, () => SeasonNineMonsterNames.UbaidElementalBeast, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 101, 37500, 540, 575, 430, 830, 240, 0, 0, 0, 0),
        new(591, () => SeasonNineMonsterNames.UbaidElementalKnight, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 103, 38500, 570, 600, 455, 860, 255, 0, 0, 0, 0),
        new(592, () => SeasonNineMonsterNames.Undine, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 900, 1500, 3600, 2, 1, false, 113, 11100, 600, 635, 515, 950, 315, 0, 0, 0, 0),
        new(593, () => SeasonNineMonsterNames.Salamander, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 700, 1800, 3600, 2, 1, false, 113, 10000, 620, 655, 495, 1020, 315, 0, 0, 0, 0),
        new(594, () => SeasonNineMonsterNames.Sylphid, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 700, 1800, 3600, 2, 1, false, 113, 9500, 635, 675, 475, 1020, 315, 0, 0, 0, 0),
        new(595, () => SeasonNineMonsterNames.Gnome, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 10, 800, 1700, 3600, 2, 1, false, 113, 12000, 590, 635, 545, 960, 295, 0, 0, 0, 0),
        new(596, () => SeasonNineMonsterNames.Hellraiser, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 800, 1700, 3600, 2, 1, false, 113, 9000, 600, 630, 475, 1020, 305, 0, 0, 0, 0),
        new(597, () => SeasonNineMonsterNames.SummonedSatyros, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 85, 22000, 365, 395, 280, 700, 177, 22, 22, 22, 22),
        new(598, () => SeasonNineMonsterNames.FireTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 3000, 0, 0, 0, 0, 1, 0, 0, 0, 0),
        new(599, () => SeasonNineMonsterNames.WaterTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 3000, 0, 0, 0, 0, 1, 0, 0, 0, 0),
        new(600, () => SeasonNineMonsterNames.EarthTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 3000, 0, 0, 0, 0, 1, 0, 0, 0, 0),
        new(601, () => SeasonNineMonsterNames.WindTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 3000, 0, 0, 0, 0, 1, 0, 0, 0, 0),
        new(602, () => SeasonNineMonsterNames.DarknessTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 3000, 0, 0, 0, 0, 1, 0, 0, 0, 0),
        new(603, () => SeasonNineMonsterNames.ArcaBarrier, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(604, () => SeasonNineMonsterNames.Jin604, NpcObjectKind.PassiveNpc, NpcWindow.Merchant, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(605, () => SeasonNineMonsterNames.MiningAreaSmall, NpcObjectKind.Destructible, NpcWindow.Undefined, 0, 0, 0, 0, 0, 10, 1, 1, false, 95, 5, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(606, () => SeasonNineMonsterNames.MiningAreaMedium, NpcObjectKind.Destructible, NpcWindow.Undefined, 0, 0, 0, 0, 0, 20, 1, 1, false, 100, 5, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(607, () => SeasonNineMonsterNames.MiningAreaLarge, NpcObjectKind.Destructible, NpcWindow.Undefined, 0, 0, 0, 0, 0, 30, 1, 1, false, 105, 5, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(608, () => SeasonNineMonsterNames.DebenterDevilFairy, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 105, 57000, 590, 620, 480, 890, 270, 0, 0, 0, 0),
        new(609, () => SeasonNineMonsterNames.DebenterElementalBeast, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 107, 63000, 610, 640, 500, 920, 285, 0, 0, 0, 0),
        new(610, () => SeasonNineMonsterNames.DebenterElementalKnight, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 109, 70000, 630, 660, 520, 950, 300, 0, 0, 0, 0),
        new(611, () => SeasonNineMonsterNames.Sellihoden, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 900, 1500, 3600, 2, 1, false, 119, 12210, 630, 666, 540, 997, 346, 0, 0, 0, 0),
        new(612, () => SeasonNineMonsterNames.Ukanva, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 700, 1800, 3600, 2, 1, false, 119, 11000, 651, 687, 519, 1071, 346, 0, 0, 0, 0),
        new(613, () => SeasonNineMonsterNames.Silla, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 700, 1800, 3600, 2, 1, false, 119, 10450, 666, 708, 498, 1071, 346, 0, 0, 0, 0),
        new(614, () => SeasonNineMonsterNames.Normus, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 10, 800, 1700, 3600, 2, 1, false, 119, 13200, 619, 666, 572, 1008, 324, 0, 0, 0, 0),
        new(615, () => SeasonNineMonsterNames.Muff, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 800, 1700, 3600, 2, 1, false, 119, 10800, 630, 661, 498, 1071, 324, 0, 0, 0, 0),
        new(616, () => SeasonNineMonsterNames.BrownPandaTransformationRing616, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 10, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(617, () => SeasonNineMonsterNames.PinkPandaTransformationRing, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 10, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(618, () => SeasonNineMonsterNames.GmRomeu, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 7, 400, 2000, 10, 2, 1, false, 30, 3500, 70, 90, 30, 160, 20, 0, 0, 0, 0),
        new(619, () => SeasonNineMonsterNames.VmNox, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 7, 400, 2000, 10, 2, 1, false, 40, 8000, 132, 135, 75, 225, 60, 1, 1, 1, 1),
        new(620, () => SeasonNineMonsterNames.VmRedd, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 7, 400, 2000, 10, 2, 1, false, 54, 20000, 168, 165, 105, 270, 80, 2, 2, 2, 2),
        new(621, () => SeasonNineMonsterNames.EvmIza, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 7, 400, 2000, 10, 2, 1, false, 65, 32500, 185, 210, 145, 320, 110, 4, 4, 4, 4),
        new(622, () => SeasonNineMonsterNames.VmHail, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 7, 400, 2000, 10, 2, 1, false, 70, 50000, 215, 240, 170, 370, 120, 5, 5, 5, 5),
        new(623, () => SeasonNineMonsterNames.VmFast, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 7, 400, 2000, 10, 2, 1, false, 76, 75000, 255, 280, 215, 430, 140, 6, 6, 6, 6),
        new(624, () => SeasonNineMonsterNames.GmCeth, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 7, 400, 2000, 10, 2, 1, false, 111, 100000, 300, 345, 245, 480, 190, 7, 7, 7, 7),
        new(625, () => SeasonNineMonsterNames.RobotKnightTransformationRing, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 10, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(626, () => SeasonNineMonsterNames.MiniRobotTransformationRing, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 10, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(627, () => SeasonNineMonsterNames.CursedFireTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10000000, 0, 0, 600, 0, 600, 0, 0, 0, 0),
        new(628, () => SeasonNineMonsterNames.CursedWaterTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10000000, 0, 0, 600, 0, 600, 0, 0, 0, 0),
        new(629, () => SeasonNineMonsterNames.CursedEarthTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10000000, 0, 0, 600, 0, 600, 0, 0, 0, 0),
        new(630, () => SeasonNineMonsterNames.CursedWindTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10000000, 0, 0, 600, 0, 600, 0, 0, 0, 0),
        new(631, () => SeasonNineMonsterNames.CursedDarknessTower, NpcObjectKind.Statue, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10000000, 0, 0, 600, 0, 600, 0, 0, 0, 0),
        new(632, () => SeasonNineMonsterNames.CursedUndine, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 900, 1500, 0, 2, 1, false, 119, 100000, 1, 2000, 600, 1500, 1200, 0, 0, 0, 0),
        new(633, () => SeasonNineMonsterNames.CursedSalamander, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 700, 1800, 0, 2, 1, false, 119, 100000, 1, 2000, 600, 1500, 1200, 0, 0, 0, 0),
        new(634, () => SeasonNineMonsterNames.CursedSylphid, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 700, 1800, 0, 2, 1, false, 119, 100000, 1, 2000, 600, 1500, 1200, 0, 0, 0, 0),
        new(635, () => SeasonNineMonsterNames.CursedGnome, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 10, 800, 1700, 0, 2, 1, false, 119, 100000, 1, 2000, 600, 1500, 1200, 0, 0, 0, 0),
        new(636, () => SeasonNineMonsterNames.CursedHellraiser, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 800, 1700, 0, 2, 1, false, 119, 100000, 1, 2000, 600, 1500, 1200, 0, 0, 0, 0),
        new(637, () => SeasonNineMonsterNames.CursedSellihoden, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 900, 1500, 0, 2, 1, false, 129, 150000, 1, 2200, 700, 1800, 1500, 0, 0, 0, 0),
        new(638, () => SeasonNineMonsterNames.CursedUkanva, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 700, 1800, 0, 2, 1, false, 129, 150000, 1, 2200, 700, 1800, 1500, 0, 0, 0, 0),
        new(639, () => SeasonNineMonsterNames.CursedSilla, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 700, 1800, 0, 2, 1, false, 129, 150000, 1, 2200, 700, 1800, 1500, 0, 0, 0, 0),
        new(640, () => SeasonNineMonsterNames.CursedNormus, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 1, 10, 800, 1700, 0, 2, 1, false, 129, 150000, 1, 2200, 700, 1800, 1500, 0, 0, 0, 0),
        new(641, () => SeasonNineMonsterNames.CursedMuff, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 800, 1700, 0, 2, 1, false, 129, 150000, 1, 2200, 700, 1800, 1500, 0, 0, 0, 0),
        new(642, () => SeasonNineMonsterNames.GreatHeavenlyMageTransformationRing, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 10, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(643, () => SeasonNineMonsterNames.Mait, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(644, () => SeasonNineMonsterNames.ChaosCastle8Warrior, NpcObjectKind.Monster, NpcWindow.Undefined, 50, 1, 7, 400, 2000, 10, 2, 1, false, 111, 20000, 300, 345, 245, 480, 190, 7, 7, 7, 7),
        new(645, () => SeasonNineMonsterNames.ChaosCastle8Ranger, NpcObjectKind.Monster, NpcWindow.Undefined, 50, 6, 7, 400, 1600, 10, 2, 1, false, 114, 23000, 330, 380, 280, 520, 200, 7, 7, 7, 7),
        new(646, () => SeasonNineMonsterNames.BrownPandaTransformationRing646, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 10, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(647, () => SeasonNineMonsterNames.GreenSnake, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 0, 100, 0, 120, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(648, () => SeasonNineMonsterNames.YellowSnake, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 0, 100, 0, 120, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(649, () => SeasonNineMonsterNames.PurpleSnake, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 0, 100, 0, 120, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(650, () => SeasonNineMonsterNames.RedSnake, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 0, 100, 0, 120, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(651, () => SeasonNineMonsterNames.PrivateStoreBulletinBoard, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(652, () => SeasonNineMonsterNames.GoldenGoblin652, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 1, 7, 400, 1400, 3600, 2, 1, false, 100, 120000, 100, 200, 200, 500, 300, 0, 0, 0, 0),
        new(653, () => SeasonNineMonsterNames.GoldenTitan, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 3, 7, 400, 2000, 0, 2, 1, false, 110, 400000, 300, 400, 300, 2000, 500, 0, 0, 0, 0),
        new(654, () => SeasonNineMonsterNames.GoldenTantalos, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 400, 1400, 0, 2, 1, false, 115, 800000, 400, 500, 400, 3000, 600, 0, 0, 0, 0),
        new(655, () => SeasonNineMonsterNames.GoldenErohim, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 6, 8, 650, 1600, 0, 2, 1, false, 120, 1200000, 500, 600, 600, 3000, 800, 0, 0, 0, 0),
        new(656, () => SeasonNineMonsterNames.GoldenHellMaine, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 5, 10, 600, 2000, 0, 2, 1, false, 125, 3000000, 600, 700, 700, 3000, 1300, 0, 0, 0, 0),
        new(657, () => SeasonNineMonsterNames.GoldenKundun, NpcObjectKind.Monster, NpcWindow.Undefined, 5, 15, 10, 800, 2000, 0, 2, 1, false, 130, 5000000, 700, 800, 800, 3000, 1700, 0, 0, 0, 0),
        new(669, () => SeasonNineMonsterNames.Ellin, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(670, () => SeasonNineMonsterNames.UrukDevilFairy, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 115, 68000, 730, 760, 630, 1000, 300, 0, 0, 0, 0),
        new(671, () => SeasonNineMonsterNames.UrukElementalBeast, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 117, 75000, 770, 800, 650, 1000, 320, 0, 0, 0, 0),
        new(672, () => SeasonNineMonsterNames.UrukElementalKnight, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 119, 80000, 810, 840, 680, 1000, 310, 0, 0, 0, 0),
        new(673, () => SeasonNineMonsterNames.LordSilvester, NpcObjectKind.Monster, NpcWindow.Undefined, 1, 2, 7, 500, 1500, 86400, 2, 1, false, 180, 8000000, 5000, 6000, 1400, 6000, 4000, 0, 0, 0, 0),
        new(674, () => SeasonNineMonsterNames.MoonRabbit, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 1, 100, 0, 3600, 1, 1, false, 100, 10000, 0, 0, 10, 0, 10, 254, 254, 254, 254),
        new(675, () => SeasonNineMonsterNames.PouchOfBlessing, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 1, 100, 0, 3600, 1, 1, false, 100, 10000, 0, 0, 20, 0, 20, 254, 254, 254, 254),
        new(676, () => SeasonNineMonsterNames.FireFlameGhost, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 1, 100, 0, 3600, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(677, () => SeasonNineMonsterNames.GoldenGoblin677, NpcObjectKind.Monster, NpcWindow.Undefined, 1, 0, 1, 100, 0, 0, 1, 1, false, 100, 10000, 0, 0, 10, 0, 10, 254, 254, 254, 254),
        new(678, () => SeasonNineMonsterNames.LordDevilFairy, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 120, 2000000, 2900, 3500, 1000, 1300, 300, 0, 0, 0, 0),
        new(679, () => SeasonNineMonsterNames.LordElementalBeast, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 123, 1500000, 1800, 2200, 800, 1000, 650, 0, 0, 0, 0),
        new(680, () => SeasonNineMonsterNames.LordElementalKnight, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 2, 7, 500, 1500, 10, 2, 1, false, 127, 300000, 1200, 1700, 500, 1000, 310, 0, 0, 0, 0),
        new(681, () => SeasonNineMonsterNames.Evomon, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 2, 10, 800, 2000, 300, 2, 1, false, 1, 500, 30, 50, 20, 10, 300, 254, 254, 254, 254),
        new(682, () => SeasonNineMonsterNames.Monica, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(683, () => SeasonNineMonsterNames.Marce, NpcObjectKind.PassiveNpc, NpcWindow.Merchant, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(684, () => SeasonNineMonsterNames.Silvia, NpcObjectKind.PassiveNpc, NpcWindow.Merchant, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(685, () => SeasonNineMonsterNames.Izabel, NpcObjectKind.PassiveNpc, NpcWindow.Merchant, 0, 0, 5, 400, 1500, 10, 0, 0, false, 2, 50, 15, 30, 70, 10, 30, 0, 0, 0, 0),
        new(686, () => SeasonNineMonsterNames.SophiaRepair, NpcObjectKind.PassiveNpc, NpcWindow.Merchant, 0, 0, 5, 400, 1500, 10, 0, 0, false, 20, 1000, 15, 30, 70, 100, 30, 0, 0, 0, 0),
        new(687, () => SeasonNineMonsterNames.BoloRepair, NpcObjectKind.PassiveNpc, NpcWindow.Merchant, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(688, () => SeasonNineMonsterNames.Christine, NpcObjectKind.PassiveNpc, NpcWindow.Merchant, 0, 0, 0, 0, 0, 0, 0, 0, false, 2, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(689, () => SeasonNineMonsterNames.FlameTrap, NpcObjectKind.Trap, NpcWindow.Undefined, 0, 3, 4, 500, 1000, 3, 1, 0, true, 80, 1000, 5000, 6000, 1400, 6000, 4000, 0, 0, 0, 0),
        new(690, () => SeasonNineMonsterNames.SpecialEvomon, NpcObjectKind.Monster, NpcWindow.Undefined, 6, 7, 10, 800, 2000, 300, 2, 1, false, 1, 24000000, 2120, 5000, 1553, 6000, 4000, 254, 254, 254, 254),
        new(691, () => SeasonNineMonsterNames.NewYearHorseGreen, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 0, 100, 0, 120, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(692, () => SeasonNineMonsterNames.NewYearHorseYellow, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 0, 100, 0, 120, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(693, () => SeasonNineMonsterNames.NewYearHorseBrown, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 0, 100, 0, 120, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(694, () => SeasonNineMonsterNames.NewYearHorseBlue, NpcObjectKind.Monster, NpcWindow.Undefined, 3, 0, 0, 100, 0, 120, 1, 1, false, 100, 10000, 0, 0, 100, 0, 100, 254, 254, 254, 254),
        new(704, () => SeasonNineMonsterNames.EvolutionSucceeded, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 220, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(705, () => SeasonNineMonsterNames.EvolutionFailed, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 220, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(706, () => SeasonNineMonsterNames.DarknessTransformationRing, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 0, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(726, () => SeasonNineMonsterNames.GreenGoat, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 110, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(727, () => SeasonNineMonsterNames.WhiteGoat, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 110, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(728, () => SeasonNineMonsterNames.PurpleGoat, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 110, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
        new(729, () => SeasonNineMonsterNames.RedGoat, NpcObjectKind.PassiveNpc, NpcWindow.Undefined, 0, 0, 0, 0, 0, 0, 0, 0, false, 110, 10, 10, 10, 10, 10, 10, 0, 0, 0, 0),
    ];

    /// <summary>Describes a Season 9 monster or NPC definition.</summary>
    internal readonly record struct SeasonNineMonsterSpec(
        short Number,
        Expression<Func<string>> NameExpression,
        NpcObjectKind ObjectKind,
        NpcWindow NpcWindow,
        byte MoveRange,
        byte AttackRange,
        short ViewRange,
        int MoveDelayMs,
        int AttackDelayMs,
        int RegenDelaySec,
        byte Attribute,
        int NumberOfMaximumItemDrops,
        bool IsTrap,
        int Level,
        int MaximumHealth,
        int MinimumDamage,
        int MaximumDamage,
        int Defense,
        int AttackRate,
        int DefenseRate,
        int IceResistance,
        int PoisonResistance,
        int LightningResistance,
        int FireResistance);
}
