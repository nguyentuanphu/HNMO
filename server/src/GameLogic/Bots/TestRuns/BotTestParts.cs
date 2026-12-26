// <copyright file="BotTestParts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// The parts of the game which a test run tries. Hunting is always one of them, except in fights in pairs.
/// </summary>
[Flags]
public enum BotTestParts
{
    /// <summary>Only hunting.</summary>
    None = 0,

    /// <summary>The bots kill monsters and gain experience.</summary>
    Hunt = 1,

    /// <summary>They put on what they find and use their jewels on it.</summary>
    Gear = 2,

    /// <summary>They sell, repair and buy at a merchant.</summary>
    Shop = 4,

    /// <summary>They mix at the chaos machine.</summary>
    ChaosMachine = 8,

    /// <summary>They play in parties.</summary>
    Groups = 16,

    /// <summary>Two of them trade an item and zen.</summary>
    Trade = 32,

    /// <summary>They start quests and hand them in.</summary>
    Quests = 64,

    /// <summary>They enter Devil Square, Blood Castle and Chaos Castle.</summary>
    Events = 128,

    /// <summary>Every class fights every other one in pairs. A run of its own, without the other parts.</summary>
    Pairs = 256,

    /// <summary>Bots play events from their start to their end. A run of its own, without the other parts.</summary>
    EventRun = 512,

    /// <summary>The bots hunt until they have a chosen level. A run of its own, with what every bot does by itself.</summary>
    LevelRun = 1024,

    /// <summary>What every bot does by itself.</summary>
    ByThemselves = Hunt | Gear | Shop | ChaosMachine,

    /// <summary>Everything which bots do in one common run.</summary>
    All = ByThemselves | Groups | Trade | Quests | Events,
}
