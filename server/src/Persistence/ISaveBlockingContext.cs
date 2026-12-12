// <copyright file="ISaveBlockingContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// A context whose saves can be turned off for good. Once <see cref="BlockSaves"/> was called, every save of the context
/// (<see cref="IContext.SaveChangesAsync"/>, <see cref="IPlayerContext.SaveChangesWithAssetOperationAsync"/> and any
/// other way the implementation writes its tracked changes) writes nothing and reports a failure or a refusal, whoever
/// calls it. A player's own context is blocked when an asset commit of the player lost its answer: the context may hold
/// goods which aren't in the database, and the player is disconnected without a save (K3, round 9/10 follow-up).
/// </summary>
public interface ISaveBlockingContext
{
    /// <summary>Gets a value indicating whether the saves of this context are turned off.</summary>
    bool SavesBlocked { get; }

    /// <summary>Turns the saves of this context off for good. A save already writing finishes; every later save writes nothing.</summary>
    void BlockSaves();
}
