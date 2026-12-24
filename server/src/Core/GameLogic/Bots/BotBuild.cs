// <copyright file="BotBuild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>What a bot becomes. It only depends on its name and its class, so it's always the same.</summary>
/// <param name="Line">The number of the first class of its line.</param>
/// <param name="Variant">Which of the two ways of that line it takes.</param>
public sealed record BotBuild(byte Line, int Variant)
{
    private const byte Wizard = 0;
    private const byte Knight = 4;
    private const byte Elf = 8;
    private const byte Gladiator = 12;
    private const byte Lord = 16;
    private const byte Summoner = 20;
    private const byte Fighter = 24;

    /// <summary>Gets a value indicating whether it's an elf.</summary>
    public bool IsElf => this.Line == Elf;

    /// <summary>Gets a value indicating whether it's an elf who helps others.</summary>
    public bool IsSupportElf => this is { Line: Elf, Variant: 1 };

    /// <summary>Gets the parts of the points which each stat gets, with the most important one first.</summary>
    /// <remarks>Unconfirmed: a class of another line gets nothing.</remarks>
    public IReadOnlyList<(AttributeDefinition Stat, int Weight)> Weights => (this.Line, this.Variant) switch
    {
        (Knight, 0) => [(Stats.BaseStrength, 62), (Stats.BaseAgility, 26), (Stats.BaseVitality, 8), (Stats.BaseEnergy, 4)],
        (Knight, _) => [(Stats.BaseStrength, 50), (Stats.BaseVitality, 28), (Stats.BaseAgility, 18), (Stats.BaseEnergy, 4)],
        (Wizard, _) => [(Stats.BaseEnergy, 66), (Stats.BaseVitality, 22), (Stats.BaseAgility, 8), (Stats.BaseStrength, 4)],
        (Elf, 0) => [(Stats.BaseAgility, 62), (Stats.BaseVitality, 23), (Stats.BaseEnergy, 10), (Stats.BaseStrength, 5)],
        (Elf, _) => [(Stats.BaseEnergy, 65), (Stats.BaseVitality, 22), (Stats.BaseAgility, 8), (Stats.BaseStrength, 5)],
        (Gladiator, 0) => [(Stats.BaseStrength, 57), (Stats.BaseAgility, 22), (Stats.BaseVitality, 15), (Stats.BaseEnergy, 6)],
        (Gladiator, _) => [(Stats.BaseEnergy, 58), (Stats.BaseVitality, 26), (Stats.BaseAgility, 11), (Stats.BaseStrength, 5)],
        (Lord, _) => [(Stats.BaseStrength, 38), (Stats.BaseLeadership, 30), (Stats.BaseVitality, 22), (Stats.BaseAgility, 8), (Stats.BaseEnergy, 2)],
        (Summoner, _) => [(Stats.BaseEnergy, 64), (Stats.BaseVitality, 24), (Stats.BaseAgility, 8), (Stats.BaseStrength, 4)],
        (Fighter, _) => [(Stats.BaseStrength, 45), (Stats.BaseVitality, 35), (Stats.BaseEnergy, 20)],
        _ => [],
    };

    /// <summary>Determines whether a class is one of the elves.</summary>
    /// <param name="classNumber">The number of the class.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsElfClass(byte classNumber) => (classNumber & ~3) == Elf;

    /// <summary>Gets what a character becomes.</summary>
    /// <param name="name">The name.</param>
    /// <param name="classNumber">The number of its class.</param>
    /// <returns>The build.</returns>
    public static BotBuild Get(string name, byte classNumber) => new((byte)(classNumber & ~3), GetSum(name) % 2);

    /// <summary>Gets how much vitality a character has at most on a server with resets.</summary>
    /// <param name="name">The name.</param>
    /// <returns>A value from 100 to 500.</returns>
    public static int GetVitalityTarget(string name) => 100 + (int)((GetSum(name) * 7919L) % 401);

    private static int GetSum(string name) => name.Sum(x => x);
}
