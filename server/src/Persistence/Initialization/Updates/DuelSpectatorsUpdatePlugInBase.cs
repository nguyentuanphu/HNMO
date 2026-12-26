// <copyright file="DuelSpectatorsUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;

/// <summary>
/// The number of spectators of a duel was never set, so every duel channel was full for a spectator. It gets its default.
/// </summary>
public abstract class DuelSpectatorsUpdatePlugInBase : UpdatePlugInBase
{
    /// <summary>The number of spectators of a duel in new data.</summary>
    internal const int DefaultMaximumSpectators = 10;

    /// <inheritdoc />
    public override string Name => "Spectators of a duel";

    /// <inheritdoc />
    public override string Description => "Up to 10 players can watch a duel; before, every duel channel was full.";

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 23, 40, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.DuelConfiguration is { MaximumSpectatorsPerDuelRoom: 0 } duel)
        {
            duel.MaximumSpectatorsPerDuelRoom = DefaultMaximumSpectators;
        }

        return ValueTask.CompletedTask;
    }
}
